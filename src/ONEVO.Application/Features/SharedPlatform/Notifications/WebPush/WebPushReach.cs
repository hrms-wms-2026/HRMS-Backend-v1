using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.WebPush;

public interface IWebPushReach
{
    /// <summary>False when this server has no VAPID keys: the channel then does not exist.</summary>
    bool IsEnabled { get; }

    /// <summary>Whether a popup would reach the user with the web app closed: they want popups and have a subscribed browser.</summary>
    Task<bool> CanReachAsync(Guid tenantId, Guid userId, CancellationToken ct = default);
}

public sealed class WebPushReach(
    IWebPushSender sender, IUserNotificationPreferenceRepository preferences, IWebPushSubscriptionRepository subscriptions) : IWebPushReach
{
    public bool IsEnabled => sender.PublicKey is not null;

    public async Task<bool> CanReachAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
        => IsEnabled
            && (await preferences.GetAsync(tenantId, userId, ct))?.DesktopEnabled != false
            && await subscriptions.ExistsForUserAsync(tenantId, userId, ct);
}
