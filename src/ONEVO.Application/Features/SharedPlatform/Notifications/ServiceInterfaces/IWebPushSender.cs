using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;

public enum WebPushOutcome
{
    Accepted,
    /// <summary>The browser unsubscribed or its subscription expired: forget it.</summary>
    Gone,
    /// <summary>Rate limited, or the push service is down: try again later.</summary>
    Retry,
    Rejected
}

/// <summary>Sends one encrypted message to one browser through its vendor's push service.</summary>
public interface IWebPushSender
{
    /// <summary>The server's public VAPID key, which a browser needs to subscribe; null when Web Push is not set up.</summary>
    string? PublicKey { get; }

    Task<WebPushOutcome> SendAsync(WebPushSubscription subscription, string payloadJson, TimeSpan timeToLive, CancellationToken ct);
}
