using MediatR;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Conversations.DTOs;
using ONEVO.Application.Features.Conversations.RepositoryInterfaces;
using ONEVO.Application.Features.Conversations.Services;
using ONEVO.Application.Features.Storage.File.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Domain.Features.Conversations.Entities;

namespace ONEVO.Application.Features.Conversations.Commands.PostConversationMessage;

public sealed class PostConversationMessageCommandHandler
    : IRequestHandler<PostConversationMessageCommand, Result<ConversationMessageResponse>>
{
    public const int MaxAttachments = 5;
    public const long MaxAttachmentBytes = 25L * 1024 * 1024;
    public const string TooManyAttachments = "You can attach at most 5 files to a message.";
    public const string AttachmentTooLarge = "Each attachment can be at most 25 MB.";
    public const string AttachmentNotYours = "Attach files you uploaded for this message.";
    public const string JustificationSubjectOnly = "Only the employee this item is about can post a justification.";
    public const string UnknownTag = "This message label is not allowed.";

    private readonly ICurrentUser _currentUser;
    private readonly ICallerIdentityResolver _identity;
    private readonly IConversationAccess _access;
    private readonly IConversationRepository _conversations;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ConversationNotifier _notifier;
    private readonly ConversationResponseBuilder _responses;
    private readonly IInboxRealtimePublisher _realtime;
    private readonly ILogger<PostConversationMessageCommandHandler> _logger;
    private readonly IFileStorageService? _files;
    private readonly IEnumerable<IConversationActivityListener>? _listeners;
    private readonly IReadOnlyList<IConversationReplyHook> _replyHooks;

    public PostConversationMessageCommandHandler(
        ICurrentUser currentUser, ICallerIdentityResolver identity, IConversationAccess access,
        IConversationRepository conversations, IUnitOfWork unitOfWork, ConversationNotifier notifier,
        ConversationResponseBuilder responses, IInboxRealtimePublisher realtime,
        ILogger<PostConversationMessageCommandHandler> logger, IFileStorageService? files = null,
        IEnumerable<IConversationActivityListener>? listeners = null,
        IEnumerable<IConversationReplyHook>? replyHooks = null)
    {
        _replyHooks = replyHooks?.ToList() ?? [];
        _currentUser = currentUser;
        _identity = identity;
        _access = access;
        _conversations = conversations;
        _unitOfWork = unitOfWork;
        _notifier = notifier;
        _responses = responses;
        _realtime = realtime;
        _logger = logger;
        _files = files;
        _listeners = listeners;
    }

    public async Task<Result<ConversationMessageResponse>> Handle(PostConversationMessageCommand command, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<ConversationMessageResponse>.Forbidden("Authentication required.");
        var tenantId = _currentUser.TenantId;
        var caller = await _identity.ResolveCallerEmployeeIdAsync(tenantId, _currentUser.UserId, ct);
        if (caller is null)
            return Result<ConversationMessageResponse>.Forbidden(ConversationRules.NoEmployeeMessage);

        var context = await _access.LoadAsync(tenantId, command.ConversationId, caller.Value, ct);
        if (context is null)
            return Result<ConversationMessageResponse>.NotFound(ConversationRules.NotFoundMessage);

        var tag = string.IsNullOrWhiteSpace(command.Tag) ? null : command.Tag.Trim();
        if (tag is not null && tag != ConversationMessageTags.Justification)
            return Result<ConversationMessageResponse>.UnprocessableEntity(UnknownTag);
        if (tag == ConversationMessageTags.Justification && context.SubjectInfo.SubjectEmployeeId != caller.Value)
            return Result<ConversationMessageResponse>.Forbidden(JustificationSubjectOnly);

        var fileIds = (command.AttachmentFileIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        if (fileIds.Count > MaxAttachments)
            return Result<ConversationMessageResponse>.UnprocessableEntity(TooManyAttachments);

        var (body, error) = ConversationRules.ValidateBody(command.BodyHtml, allowEmpty: fileIds.Count > 0);
        if (error is not null)
            return Result<ConversationMessageResponse>.Failure(error);

        var mentionIds = (command.MentionEmployeeIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        if (mentionIds.Any(id => !context.ParticipantIds.Contains(id)))
            return Result<ConversationMessageResponse>.UnprocessableEntity("You can only mention people in this conversation.");

        ConversationMessage? replyTarget = null;
        if (command.ReplyToMessageId is { } replyTo)
        {
            var target = (await _conversations.ListMessagesByIdAsync(tenantId, context.Conversation.Id, [replyTo], ct)).FirstOrDefault();
            replyTarget = target;
            if (target is null)
                return Result<ConversationMessageResponse>.UnprocessableEntity(ConversationRules.ReplyTargetMissing);
            if (target.Kind == ConversationMessageKinds.System)
                return Result<ConversationMessageResponse>.UnprocessableEntity(ConversationRules.ReplyTargetNotAllowed);
        }

        var now = DateTimeOffset.UtcNow;
        var message = new ConversationMessage
        {
            Id = Guid.NewGuid(), TenantId = tenantId, ConversationId = context.Conversation.Id, AuthorEmployeeId = caller,
            Kind = ConversationMessageKinds.Text, BodyHtml = body!, Tag = tag, ReplyToMessageId = command.ReplyToMessageId,
            CreatedById = _currentUser.UserId, CreatedAt = now
        };

        var attachments = new List<ConversationMessageAttachment>();
        foreach (var fileId in fileIds)
        {
            // Untrusted client ids: only a live file the caller uploaded, within the size limit.
            var record = _files is null ? null : await _files.GetRecordAsync(tenantId, fileId, ct);
            if (record is not { IsSuccess: true } || record.Value!.DeletedAt is not null || record.Value.UploadedByUserId != _currentUser.UserId)
                return Result<ConversationMessageResponse>.UnprocessableEntity(AttachmentNotYours);
            if (record.Value.FileSizeBytes > MaxAttachmentBytes)
                return Result<ConversationMessageResponse>.UnprocessableEntity(AttachmentTooLarge);
            attachments.Add(new ConversationMessageAttachment
            {
                Id = Guid.NewGuid(), TenantId = tenantId, MessageId = message.Id, FileRecordId = fileId,
                FileName = record.Value.OriginalFileName, ContentType = record.Value.ContentType, SizeBytes = record.Value.FileSizeBytes,
                CreatedById = _currentUser.UserId, CreatedAt = now
            });
        }

        var mentions = mentionIds.Select(id => new ConversationMessageMention
        {
            Id = Guid.NewGuid(), TenantId = tenantId, MessageId = message.Id, EmployeeId = id,
            CreatedById = _currentUser.UserId, CreatedAt = now
        }).ToList();
        var author = (await _identity.ResolveIdentitiesByEmployeeIdAsync(tenantId, [caller.Value], ct)).GetValueOrDefault(caller.Value);

        await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            await _conversations.AddMessageAsync(message, mentions, innerCt);
            await _conversations.AddAttachmentsAsync(attachments, innerCt);
            context.Conversation.LastMessageAt = now;
            _conversations.Update(context.Conversation);
            if (context.RowOf(caller.Value) is { } ownRow)
            {
                ownRow.LastReadAt = now;
                _conversations.UpdateParticipant(ownRow);
            }
            var actorName = author?.Name ?? "A teammate";
            await _notifier.NotifyAsync(
                tenantId, ConversationNotifier.MentionedTemplate, mentionIds.Where(id => id != caller.Value),
                actorName, context.SubjectInfo.Title, context.Subject, innerCt);
            await _notifier.NotifyMessageAsync(
                message, context.ParticipantIds, actorName, context.SubjectInfo.Title, context.Subject, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);
            return true;
        }, ct);

        // A new message has no reactions yet; it carries its quote when it is a reply.
        var response = ConversationResponseBuilder.Message(message, mentionIds, author, attachments,
            replyTo: await _responses.ReplyPreviewAsync(tenantId, message, ct));
        await ConversationRules.PublishSafelyAsync(
            () => _realtime.MessageCreatedAsync(tenantId, context.ParticipantIds, context.Conversation.Id, response, ct),
            _logger, "messageCreated");
        await ConversationRules.NotifyActivityAsync(_listeners, tenantId, context.Subject, caller.Value,
            ConversationActivities.MessagePosted, _logger, ct);
        await RunReplyHooksAsync(tenantId, context.Subject, caller.Value, ct);
        // A reply to a case card in a people chat is a reply on that case (a reviewer answering it acknowledges it).
        if (replyTarget is { Kind: ConversationMessageKinds.Case } && CaseOf(replyTarget) is { } repliedCase && repliedCase != context.Subject)
            await RunReplyHooksAsync(tenantId, repliedCase, caller.Value, ct);
        return Result<ConversationMessageResponse>.Success(response);
    }

    /// <summary>The item a case card carries ({"source","kind","id"} in its event JSON).</summary>
    private static ItemRef? CaseOf(ConversationMessage card)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(card.SystemEventJson ?? "{}");
            var root = doc.RootElement;
            return root.TryGetProperty("source", out var source) && root.TryGetProperty("kind", out var kind)
                && root.TryGetProperty("id", out var id) && id.TryGetGuid(out var guid)
                ? new ItemRef(source.GetString() ?? string.Empty, kind.GetString() ?? string.Empty, guid)
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The message is already saved: a hook that fails is logged and never fails the post.</summary>
    private async Task RunReplyHooksAsync(Guid tenantId, ItemRef subject, Guid author, CancellationToken ct)
    {
        foreach (var hook in _replyHooks)
        {
            try
            {
                if (await hook.OnReplyAsync(tenantId, subject, author, ct) is { Count: > 0 } affected)
                    await ConversationRules.PublishSafelyAsync(
                        () => _realtime.InboxChangedAsync(tenantId, affected, subject, ct), _logger, "inboxChanged");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Reply hook {Hook} failed for {Source}/{Kind} {ItemId}",
                    hook.GetType().Name, subject.Source, subject.Kind, subject.Id);
            }
        }
    }
}
