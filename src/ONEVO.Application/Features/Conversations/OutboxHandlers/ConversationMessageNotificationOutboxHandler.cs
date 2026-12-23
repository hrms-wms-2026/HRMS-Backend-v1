using System.Text.Json;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Conversations.RepositoryInterfaces;
using ONEVO.Application.Features.Conversations.Services;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Domain.Lookups;

namespace ONEVO.Application.Features.Conversations.OutboxHandlers;

/// <summary>Outbox payload for one posted chat message. The text is reloaded, never carried here.</summary>
public sealed record ConversationMessageNotificationPayload(
    Guid TenantId, Guid ConversationId, Guid MessageId, ItemRef Subject, string ItemTitle, string ActorName,
    IReadOnlyList<Guid> RecipientEmployeeIds);

/// <summary>
/// Alerts people about a chat message outside the open web app (tray). Runs after the message is committed, so a slow
/// or failed alert never holds up the chat. Nobody is alerted who muted the chat or has already read the message, and
/// each person gets at most one alert per chat per <see cref="AlertWindow"/> (DEC-194 q2).
/// </summary>
public sealed class ConversationMessageNotificationOutboxHandler : IOutboxMessageHandler
{
    public static readonly TimeSpan AlertWindow = TimeSpan.FromSeconds(60);
    private const string AttachmentOnlyPreview = "Sent a file";

    private readonly IConversationRepository _conversations;
    private readonly IEmployeeRepository _employees;
    private readonly INotificationDeliveryRepository _deliveries;
    private readonly INotificationOrchestrator _notifications;
    private readonly IDateTimeProvider _clock;
    private readonly IWebAppConnectionPresence? _webApp;
    private readonly IUserNotificationPreferenceRepository? _preferences;

    public ConversationMessageNotificationOutboxHandler(
        IConversationRepository conversations, IEmployeeRepository employees, INotificationDeliveryRepository deliveries,
        INotificationOrchestrator notifications, IDateTimeProvider clock, IWebAppConnectionPresence? webApp = null,
        IUserNotificationPreferenceRepository? preferences = null)
    {
        _preferences = preferences;
        _webApp = webApp;
        _conversations = conversations;
        _employees = employees;
        _deliveries = deliveries;
        _notifications = notifications;
        _clock = clock;
    }

    public string Type => OutboxMessageTypes.ConversationMessageNotification;

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<ConversationMessageNotificationPayload>(payloadJson)
            ?? throw new InvalidOperationException("conversation_message_notification payload is empty.");

        var message = (await _conversations.ListMessagesByIdAsync(payload.TenantId, payload.ConversationId, [payload.MessageId], ct))
            .FirstOrDefault();
        if (message is null || message.IsRetracted)
            return;

        var muted = await _conversations.ListMutedEmployeeIdsAsync(payload.TenantId, payload.ConversationId, ct);
        var alreadyRead = (await _conversations.ListParticipantsAsync(payload.TenantId, payload.ConversationId, ct))
            .Where(p => p.LastReadAt >= message.CreatedAt)
            .Select(p => p.EmployeeId)
            .ToHashSet();
        var recipientIds = payload.RecipientEmployeeIds.Where(id => !muted.Contains(id) && !alreadyRead.Contains(id)).ToList();
        if (recipientIds.Count == 0)
            return;

        var userIds = (await _employees.ListByIdsAsync(payload.TenantId, recipientIds, ct)).Values
            .Where(e => e.EmploymentStatusId == EmploymentStatusIds.Active)
            .Select(e => e.UserId)
            .ToList();
        var recent = await _deliveries.ListRecentRecipientsAsync(
            payload.TenantId, NotificationEventCatalog.ConversationMessageReceivedEventKey, payload.Subject.Id, userIds,
            _clock.UtcNow - AlertWindow, ct);

        var preview = ConversationRules.Excerpt(message.BodyHtml);
        var variables = new Dictionary<string, string>
        {
            ["actorName"] = payload.ActorName,
            ["itemTitle"] = payload.ItemTitle,
            ["preview"] = string.IsNullOrWhiteSpace(preview) ? AttachmentOnlyPreview : preview
        };
        foreach (var userId in userIds)
        {
            if (await AlreadyAlertedAsync(userId))
                continue;
            await _notifications.EnqueueAsync(new NotificationDispatchRequest(
                message.Id, NotificationEventCatalog.ConversationMessageReceivedEventKey, payload.TenantId, userId, variables,
                ConversationNotifier.RelatedEntityType(payload.Subject), payload.Subject.Id), ct);
        }

        // While a tab is open or popups are off, Skipped rows count too, or a busy chat would add one per message. Once
        // the tab is closed they do not: the tab alerted then, and the next message must reach the tray at once.
        async Task<bool> AlreadyAlertedAsync(Guid userId)
            => recent.TryGetValue(userId, out var sent)
                && (sent
                    || _webApp?.IsConnected(payload.TenantId, userId) == true
                    || (_preferences is not null && await _preferences.GetAsync(payload.TenantId, userId, ct) is { DesktopEnabled: false }));
    }
}
