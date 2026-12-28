using System.Text.Json;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;

/// <summary>
/// Pushes <c>notificationsChanged</c> to the recipient's open web app once the bell row has committed, so the badge
/// (and later the popup) updates at once instead of on the bell's fallback poll. Best effort: a failed push never
/// fails the message - the poll still catches up. A row that no longer exists is skipped.
/// </summary>
public sealed class NotificationWebRealtimeOutboxHandler : IOutboxMessageHandler
{
    private readonly INotificationRepository _notifications;
    private readonly IInboxRealtimePublisher _realtime;
    private readonly ILogger<NotificationWebRealtimeOutboxHandler> _logger;

    public NotificationWebRealtimeOutboxHandler(
        INotificationRepository notifications,
        IInboxRealtimePublisher realtime,
        ILogger<NotificationWebRealtimeOutboxHandler> logger)
    {
        _notifications = notifications;
        _realtime = realtime;
        _logger = logger;
    }

    public string Type => OutboxMessageTypes.NotificationWebRealtime;

    public async Task HandleAsync(string payloadJson, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<NotificationWebRealtimePayload>(payloadJson);
        if (payload is null)
            return;

        var notification = await _notifications.GetTrackedByIdForRecipientAsync(payload.TenantId, payload.NotificationId, payload.UserId, ct);
        if (notification is null)
            return;

        try
        {
            await _realtime.NotificationCreatedAsync(payload.TenantId, payload.UserId, NotificationRealtimeDto.From(notification), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Live notification push {NotificationId} failed; the bell poll will catch up.", payload.NotificationId);
        }
    }
}
