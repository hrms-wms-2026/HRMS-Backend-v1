namespace ONEVO.Application.Features.Dashboard.Layout.Access;

/// <summary>
/// Resolves which dashboard widgets the current user may see, from My Team capabilities.
/// Scoped: the capabilities query runs at most once per request, and never for a dashboard without gated widgets.
/// </summary>
public interface IDashboardWidgetAccess
{
    Task<IReadOnlySet<string>> GetAllowedKeysAsync(string dashboardKey, CancellationToken ct);

    /// <summary>True when this dashboard has gated widgets and the capabilities query failed (failed Result or
    /// exception); they are then hidden. Always false for My Work, which gates nothing.</summary>
    Task<bool> CapabilitiesUnavailableAsync(string dashboardKey, CancellationToken ct);
}
