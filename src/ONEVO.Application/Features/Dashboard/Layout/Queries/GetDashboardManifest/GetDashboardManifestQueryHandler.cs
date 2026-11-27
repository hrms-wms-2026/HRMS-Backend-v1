using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Registry;
using ONEVO.Application.Features.Dashboard.Layout.Services;

namespace ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifest;

public sealed class GetDashboardManifestQueryHandler(DashboardManifestBuilder manifestBuilder)
    : IRequestHandler<GetDashboardManifestQuery, Result<DashboardManifestDto>>
{
    public async Task<Result<DashboardManifestDto>> Handle(
        GetDashboardManifestQuery query,
        CancellationToken ct)
    {
        var built = await manifestBuilder.BuildAsync(query.DashboardId, query.Breakpoint, ct);
        if (!built.IsSuccess)
        {
            return Result<DashboardManifestDto>.Failure(
                built.Error ?? "Dashboard request failed.",
                built.StatusCode ?? 400,
                built.ErrorCode);
        }

        var manifest = built.Value!;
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

        return Result<DashboardManifestDto>.Success(new DashboardManifestDto(
            dashboard.Id,
            dashboard.DashboardKey,
            DashboardKeys.Title(dashboard.DashboardKey),
            manifest.LayoutVersion,
            manifest.ManifestVersion,
            manifest.Grid,
            widgets,
            manifest.HasAllowedGatedWidgets,
            manifest.CapabilitiesUnavailable));
    }
}
