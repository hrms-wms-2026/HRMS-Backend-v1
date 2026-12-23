using System.Text.Json;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Notifications;

/// <summary>What the web app's service worker (push-sw.js) reads. It is encrypted for the one browser it goes to.</summary>
public sealed record WebPushPayload(
    string Title, string Body, string Tag, bool Silent, string EventKey, Guid? NotificationId, string? RelatedEntityType, Guid? RelatedEntityId);

/// <summary>Shows a popup in every subscribed browser of someone who has neither the web app open nor a tray online.</summary>
public sealed class NotificationWebPushDeliveryHandler(
    IWebPushSubscriptionRepository subscriptions, IUserNotificationPreferenceRepository preferences, IUserRepository users,
    IWebPushSender sender, IDateTimeProvider clock) : INotificationChannelDeliveryHandler
{
    /// <summary>Matches the outbox processor's attempt cap.</summary>
    public const int MaxAttempts = 8;

    // A push message holds about 4 KB; the popup shows a few lines.
    private const int MaxTitleLength = 120;
    private const int MaxBodyLength = 300;

    public NotificationChannels Channel => NotificationChannels.WebPush;

    public async Task DeliverAsync(NotificationDelivery delivery, CancellationToken ct)
    {
        var now = clock.UtcNow;
        if (delivery.ExpiresAt is not { } expiresAt || expiresAt <= now)
        {
            Complete(delivery, NotificationDeliveryStatus.Expired, "not_sent_before_expiry", now);
            return;
        }
        if (await users.GetByIdAsync(delivery.RecipientUserId, ct) is not { IsActive: true })
        {
            Complete(delivery, NotificationDeliveryStatus.Skipped, "recipient_not_active", now);
            return;
        }

        var browsers = await subscriptions.ListTrackedAsync(delivery.TenantId, delivery.RecipientUserId, ct);
        var soundEnabled = (await preferences.GetAsync(delivery.TenantId, delivery.RecipientUserId, ct))?.SoundEnabled ?? true;
        var payload = JsonSerializer.Serialize(new WebPushPayload(
            Truncate(delivery.Title, MaxTitleLength), Truncate(delivery.Body, MaxBodyLength), Tag(delivery), !soundEnabled,
            delivery.EventKey, delivery.NotificationId, delivery.RelatedEntityType, delivery.RelatedEntityId), JsonSerializerOptions.Web);

        delivery.AttemptCount++;
        var outcomes = new HashSet<WebPushOutcome>();
        foreach (var browser in browsers)
        {
            var outcome = await sender.SendAsync(browser, payload, expiresAt - now, ct);
            outcomes.Add(outcome);
            if (outcome == WebPushOutcome.Accepted)
                browser.LastSuccessAt = now;
            else if (outcome == WebPushOutcome.Gone)
                subscriptions.Remove(browser);
        }

        // One browser that got it is enough: a retry would pop up there a second time.
        if (outcomes.Contains(WebPushOutcome.Accepted))
            Complete(delivery, NotificationDeliveryStatus.ProviderAccepted, null, now);
        else if (outcomes.Contains(WebPushOutcome.Retry) && delivery.AttemptCount < MaxAttempts)
        {
            delivery.StatusReason = "push_service_unavailable";
            delivery.UpdatedAt = now;
            throw new NotificationDeliveryRetryException($"Web push delivery {delivery.Id} failed; will retry.");
        }
        else if (outcomes.Contains(WebPushOutcome.Retry) || outcomes.Contains(WebPushOutcome.Rejected))
            Complete(delivery, NotificationDeliveryStatus.Failed, "push_service_refused", now);
        else
            Complete(delivery, NotificationDeliveryStatus.Skipped, NotificationOrchestrator.NoSubscribedBrowserReason, now);
    }

    /// <summary>One popup per chat: a newer message replaces the older one. Everything else stacks.</summary>
    private static string Tag(NotificationDelivery delivery)
        => delivery.EventKey == NotificationEventCatalog.ConversationMessageReceivedEventKey && delivery.RelatedEntityId is { } chat
            ? chat.ToString()
            : delivery.EventId.ToString();

    private static void Complete(NotificationDelivery delivery, string status, string? reason, DateTimeOffset now)
        => (delivery.Status, delivery.StatusReason, delivery.UpdatedAt, delivery.CompletedAt) = (status, reason, now, now);

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
