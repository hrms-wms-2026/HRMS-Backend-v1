using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Registry;

namespace ONEVO.Application.Features.Dashboard.Layout.Services;

public static class DashboardManifestDtoFactory
{
    public static DashboardManifestDto Create(DashboardManifestBuild manifest)
    {
        var dashboard = manifest.Dashboard;
        var widgets = manifest.Widgets.Select(resolved =>
        {
            var definition = DashboardWidgetRegistry.Get(resolved.Widget.WidgetKey);
            var dataSource = definition is null
                ? "unsupported"
                : definition.ShownOnWeb && definition.HasProvider ? "server" : "client";
            return new ManifestWidgetDto(
                resolved.Widget.Id,
                resolved.Widget.WidgetKey,
                definition?.Title ?? resolved.Widget.WidgetKey,
                resolved.Layout,
                resolved.Size,
                dataSource);
        }).ToList();

        return new DashboardManifestDto(
            dashboard.Id,
            dashboard.DashboardKey,
            DashboardKeys.Title(dashboard.DashboardKey),
            manifest.LayoutVersion,
            manifest.ManifestVersion,
            manifest.Grid,
            widgets,
            manifest.HasAllowedGatedWidgets,
            manifest.CapabilitiesUnavailable);
    }
}
