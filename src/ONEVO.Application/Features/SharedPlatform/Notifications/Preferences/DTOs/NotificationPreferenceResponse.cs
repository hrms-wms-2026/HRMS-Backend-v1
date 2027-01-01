using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.DTOs;

public sealed record NotificationPreferenceResponse(string SoundKey, bool SoundEnabled, bool DesktopEnabled)
{
    /// <summary>A user who never saved a choice gets the entity's defaults.</summary>
    public static NotificationPreferenceResponse From(UserNotificationPreference? preference)
    {
        preference ??= new UserNotificationPreference();
        return new(preference.SoundKey, preference.SoundEnabled, preference.DesktopEnabled);
    }
}
