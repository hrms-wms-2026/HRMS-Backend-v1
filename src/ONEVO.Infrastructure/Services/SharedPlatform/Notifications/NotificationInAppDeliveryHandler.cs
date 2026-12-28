using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Notifications;

/// <summary>Writes the existing inbox row (<see cref="Notification"/>) from the captured content.</summary>
public sealed class NotificationInAppDeliveryHandler : INotificationChannelDeliveryHandler
{
    private readonly INotificationRepository _notifications;
    private readonly IOutboxWriter _outbox;
    private readonly IDateTimeProvider _clock;

    public NotificationInAppDeliveryHandler(INotificationRepository notifications, IOutboxWriter outbox, IDateTimeProvider clock)
    {
        _notifications = notifications;
        _outbox = outbox;
        _clock = clock;
    }

    public NotificationChannels Channel => NotificationChannels.InApp;

    public async Task DeliverAsync(NotificationDelivery delivery, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        if (delivery.NotificationId is null)
        {
            var notification = new Notification
            {
                Id = SequentialGuid.NewId(), TenantId = delivery.TenantId, RecipientUserId = delivery.RecipientUserId,
                TemplateCode = delivery.EventKey, Title = delivery.Title, Body = delivery.Body,
                RelatedEntityType = delivery.RelatedEntityType, RelatedEntityId = delivery.RelatedEntityId,
                IsRead = false, CreatedAt = now
            };
            await _notifications.AddAsync(notification, ct);
            // The outbox processor saves this together with the row, so the push still follows the commit.
            await _outbox.EnqueueNotificationRealtimeAsync(notification, ct);
            delivery.NotificationId = notification.Id;
        }

        delivery.Status = NotificationDeliveryStatus.AvailableInInbox;
        delivery.AttemptCount++;
        delivery.UpdatedAt = now;
        delivery.CompletedAt = now;
    }
}
