using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

/// <summary>One browser that may show a user's popups while the web app is closed. A browser has one subscription per
/// tenant address, so it belongs to whoever signed in there last.</summary>
public class WebPushSubscription : ITenantOwnedEntity
{
    public const int MaxEndpointLength = 1024;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Address at the browser vendor's push service. Anyone who has it and the keys can target this browser: never log it.</summary>
    public string Endpoint { get; set; } = string.Empty;
    /// <summary>The browser's public key and shared secret (base64url), used to encrypt what is sent to it.</summary>
    public string P256dh { get; set; } = string.Empty;
    public string Auth { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Last time the browser confirmed it still wants popups (on every start of the web app).</summary>
    public DateTimeOffset ConfirmedAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
}
