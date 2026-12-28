using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;

/// <summary>Outbox payload for one bell notification's live signal. Content is reloaded from the row, never carried here.</summary>
public sealed record NotificationWebRealtimePayload(Guid TenantId, Guid UserId, Guid NotificationId);

/// <summary>What the browser receives as <c>notificationsChanged</c> when a bell notification is created.</summary>
public sealed record NotificationRealtimeDto(
    Guid Id,
    string Title,
    string Body,
    string EventKey,
    string? RelatedEntityType,
    Guid? RelatedEntityId,
    DateTimeOffset CreatedAt)
{
    public static NotificationRealtimeDto From(Notification notification) => new(
        notification.Id, notification.Title, notification.Body, notification.TemplateCode,
        notification.RelatedEntityType, notification.RelatedEntityId, notification.CreatedAt);
}

public static class NotificationRealtimeOutboxExtensions
{
    /// <summary>
    /// Queues the live <c>notificationsChanged</c> push for a bell row that was just added. The outbox only adds to the
    /// DbContext: call it in the same unit of work as the row, before SaveChangesAsync, so the push goes out only
    /// after the row is committed (and never for a rolled-back one).
    /// </summary>
    public static Task EnqueueNotificationRealtimeAsync(this IOutboxWriter outbox, Notification notification, CancellationToken ct = default)
        => outbox.EnqueueAsync(
            OutboxMessageTypes.NotificationWebRealtime,
            new NotificationWebRealtimePayload(notification.TenantId, notification.RecipientUserId, notification.Id),
            notification.TenantId, ct);
}
