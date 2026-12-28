using ONEVO.Application.Features.Dashboard.Layout.Registry;

namespace ONEVO.Application.Features.Dashboard.Layout.DTOs;

public sealed record ManifestWidgetDto(
    Guid InstanceId,
    string WidgetKey,
    string Title,
    GridRect Layout,
    WidgetSizeDto Size,
    string DataSource);

public sealed record DashboardManifestDto(
    Guid Id,
    string Key,
    string Title,
    long LayoutVersion,
    string ManifestVersion,
    GridSpecDto Grid,
    IReadOnlyList<ManifestWidgetDto> Widgets,
    bool HasAllowedGatedWidgets,
    bool CapabilitiesUnavailable);
