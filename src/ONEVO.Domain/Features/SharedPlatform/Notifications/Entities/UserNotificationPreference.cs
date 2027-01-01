using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

/// <summary>How one user wants to be alerted, on every device (web app and tray). No row means the defaults below.</summary>
public class UserNotificationPreference : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>One of <see cref="NotificationSounds.All"/>.</summary>
    public string SoundKey { get; set; } = NotificationSounds.Default;
    public bool SoundEnabled { get; set; } = true;
    /// <summary>Desktop popups: from the browser, from Web Push and from the tray app. Off means none of them.</summary>
    public bool DesktopEnabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>The sounds a user can choose. The web app and the tray app bundle one file per key, so a new key needs both.</summary>
public static class NotificationSounds
{
    public const string Default = "default";

    public static readonly IReadOnlyList<string> All = [Default, "chime", "pop", "bell", "soft"];
}
