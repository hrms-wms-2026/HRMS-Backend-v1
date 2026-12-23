using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;

/// <summary>A variable a template for this event may reference as <c>{{Key}}</c>.</summary>
public sealed record NotificationVariableDefinition(string Key, string Type = "string", bool Required = false);

/// <summary>
/// A notification event registered in code. Templates bind to one event; tenants route events to
/// channels. Admins cannot invent events - the trigger, variables, recipients and actions live here.
/// </summary>
/// <param name="OrchestratorOwned">True once this event's producer goes through INotificationOrchestrator
/// (per-event cutover). While false the legacy dispatcher remains the single owner of in-app delivery.</param>
/// <param name="Group">Settings row this event is shown in. Events in one group share one row and are saved together,
/// so a group's events must agree on supported, required and built-in channels (NotificationEventCatalogTests).</param>
/// <param name="GroupLabel">The row's label in Settings &gt; Notification Settings.</param>
/// <param name="Hidden">Not shown in tenant settings and always delivered with the catalog defaults: technical faults
/// and events nothing sends.</param>
/// <param name="SendsOwnEmail">The producer always emails the recipient itself (leave decisions, calendar invites), so
/// email is on for this event whatever the settings say; the orchestrator never sends a second one.</param>
/// <param name="PopupLifetime">How long a tray or Web Push alert may wait to be shown; null = the 24-hour default.</param>
/// <param name="WebAppAlertsItself">An open web app alerts about this event from its own live data, without an in-app
/// notification.</param>
public sealed record NotificationEventDefinition(
    string Key,
    string Module,
    string DisplayName,
    NotificationChannels SupportedChannels,
    NotificationChannels DefaultChannels,
    NotificationChannels RequiredChannels,
    IReadOnlyList<NotificationVariableDefinition> AllowedVariables,
    IReadOnlyList<string> AllowedRecipientRules,
    IReadOnlyList<string> AllowedActionKeys,
    bool OrchestratorOwned = false,
    string Group = "",
    string GroupLabel = "",
    bool Hidden = false,
    bool SendsOwnEmail = false,
    TimeSpan? PopupLifetime = null,
    bool WebAppAlertsItself = false)
{
    public bool Supports(NotificationChannels channels) => (channels & ~SupportedChannels) == NotificationChannels.None;
}

/// <summary>An email sent outside tenant routing, listed read-only in Notification Settings.</summary>
public sealed record AlwaysSentEmail(string Key, string Name, string Description);

public static class NotificationRecipientRules
{
    /// <summary>Exactly the recipients the producer resolves today (assignee, approver, requester...).</summary>
    public const string Default = "default";
}

public static class NotificationActionKeys
{
    /// <summary>Open the related record through the existing inbox navigation.</summary>
    public const string OpenRelated = "open_related";
    public const string None = "none";

    public static readonly IReadOnlyList<string> All = [OpenRelated, None];
}
