using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Dashboard.Layout.Data;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Registry;
using ONEVO.Application.Features.Dashboard.Layout.Services;

namespace ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardBootstrap;

public sealed class GetDashboardBootstrapQueryHandler(
    DashboardManifestBuilder manifestBuilder,
    IWidgetDataOrchestrator widgetData)
    : IRequestHandler<GetDashboardBootstrapQuery, Result<DashboardBootstrapDto>>
{
    public const string UnsupportedWidget = "UNSUPPORTED_WIDGET";

    public async Task<Result<DashboardBootstrapDto>> Handle(GetDashboardBootstrapQuery query, CancellationToken ct)
    {
        var built = await manifestBuilder.BuildAsync(query.DashboardId, query.Breakpoint, ct);
        if (!built.IsSuccess)
            return Result<DashboardBootstrapDto>.Failure(
                built.Error ?? "Dashboard request failed.",
                built.StatusCode ?? 400,
                built.ErrorCode);

        var manifest = built.Value!;

        // Bounded, concurrent provider loads; a failing provider becomes that widget's error state. A widget the web
        // keeps in the layout but never renders loads nothing (ToDto gives it the client state).
        var data = await widgetData.LoadAsync(
            manifest.Widgets
                .Where(item => DashboardWidgetRegistry.Get(item.Widget.WidgetKey) is { ShownOnWeb: true })
                .Select(item => item.Widget.WidgetKey)
                .ToList(),
            ct);

        var widgets = manifest.Widgets
            .Select(item => ToDto(item, data))
            .ToList();

        var dashboard = manifest.Dashboard;
        return Result<DashboardBootstrapDto>.Success(new DashboardBootstrapDto(
            dashboard.Id,
            dashboard.DashboardKey,
            DashboardKeys.Title(dashboard.DashboardKey),
            manifest.LayoutVersion,
            manifest.Grid,
            widgets,
            manifest.HasAllowedGatedWidgets,
            manifest.CapabilitiesUnavailable));
    }

    private static BootstrapWidgetDto ToDto(
        ResolvedDashboardWidget resolved,
        IReadOnlyDictionary<string, (WidgetDataStateDto State, object? Data)> data)
    {
        var widget = resolved.Widget;
        var def = DashboardWidgetRegistry.Get(widget.WidgetKey);
        if (def is null)
        {
            return new BootstrapWidgetDto(
                widget.Id, widget.WidgetKey, widget.WidgetKey, resolved.Layout, resolved.Size,
                new WidgetDataStateDto(WidgetDataStatus.Error, null, UnsupportedWidget), null);
        }

        var loaded = data.TryGetValue(widget.WidgetKey, out var value)
            ? value
            : (State: new WidgetDataStateDto(def.ShownOnWeb ? WidgetDataStatus.NotLoaded : WidgetDataStatus.Client, null, null),
                Data: (object?)null);
        return new BootstrapWidgetDto(
            widget.Id, widget.WidgetKey, def.Title, resolved.Layout, resolved.Size,
            loaded.State, loaded.Data);
    }
}
