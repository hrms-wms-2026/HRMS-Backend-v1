using ONEVO.Application.Features.Conversations.DTOs;
using ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;

namespace ONEVO.Application.Features.Conversations.Contracts;

/// <summary>Pushes inbox/conversation events to the given employees' connected clients (never to a
/// conversation-wide channel, so only current participants receive a conversation's events). Callers
/// publish only after the database commit; a realtime failure never fails a request.</summary>
public interface IInboxRealtimePublisher
{
    Task MessageCreatedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, ConversationMessageResponse message,
        CancellationToken ct = default);

    Task ParticipantAddedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, ConversationParticipantResponse participant,
        CancellationToken ct = default);

    Task InboxChangedAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds, ItemRef item, CancellationToken ct = default);

    /// <summary>A message was edited; <paramref name="message"/> is its new state.</summary>
    Task MessageUpdatedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, ConversationMessageResponse message,
        CancellationToken ct = default);

    Task MessageDeletedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>A participant advanced their read marker. Senders use this to stop offering edit/delete-for-everyone.</summary>
    Task ParticipantReadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, Guid employeeId,
        DateTimeOffset readAt, CancellationToken ct = default);

    /// <summary>A message was hidden only for one employee (and their other connected clients).</summary>
    Task MessageHiddenAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, Guid messageId, CancellationToken ct = default);

    /// <summary>Someone was removed or left. Sent to the remaining members and to that person (their panel closes).</summary>
    Task ParticipantRemovedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientEmployeeIds, Guid conversationId, Guid employeeId, CancellationToken ct = default);

    /// <summary>A bell notification was created for one user (addressed by user, not employee).</summary>
    Task NotificationCreatedAsync(Guid tenantId, Guid userId, NotificationRealtimeDto notification, CancellationToken ct = default);
}
