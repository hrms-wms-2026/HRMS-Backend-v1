namespace ONEVO.Application.Features.SharedPlatform.Notifications.Settings.DTOs;

public sealed record NotificationTemplateOptionResponse(Guid Id, string Name, bool IsProductDefault);

public sealed record NotificationSettingResponse(
    string EventKey,
    string Module,
    string DisplayName,
    IReadOnlyList<string> SupportedChannels,
    IReadOnlyList<string> RequiredChannels,
    IReadOnlyList<string> DefaultChannels,
    IReadOnlyList<string> EnabledChannels,
    Guid? TemplateId,
    string RecipientRule,
    IReadOnlyList<string> RecipientRules,
    IReadOnlyList<NotificationTemplateOptionResponse> Templates,
    bool IsOverridden,
    int? Revision,
    /// <summary>False while the event is still delivered by its legacy path, which ignores tenant routing.</summary>
    bool Configurable,
    /// <summary>Settings row this event belongs to; events of one group are shown and saved together.</summary>
    string Group,
    string GroupLabel,
    /// <summary>The producer always emails this event itself, whatever the channels say.</summary>
    bool EmailAlwaysSent);

/// <summary>An email sent whatever the notification settings say (account, security and calendar mail).</summary>
public sealed record AlwaysSentEmailResponse(string Key, string Name, string Description);

public sealed record UpdateNotificationSettingRequest(
    IReadOnlyList<string> EnabledChannels,
    Guid? TemplateId,
    string? RecipientRule,
    int? Revision);
