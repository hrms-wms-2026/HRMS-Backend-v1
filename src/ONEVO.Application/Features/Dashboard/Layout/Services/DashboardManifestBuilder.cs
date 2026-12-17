using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Dashboard.Layout.Access;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Grid;
using ONEVO.Application.Features.Dashboard.Layout.Registry;
using ONEVO.Application.Features.Dashboard.Layout.RepositoryInterfaces;
using ONEVO.Domain.Features.Dashboard.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Dashboard.Layout.Services;

public sealed record ResolvedDashboardWidget(
    DashboardWidget Widget,
    GridRect Layout,
    WidgetSizeDto Size);

public sealed record DashboardManifestBuild(
    UserDashboard Dashboard,
    long LayoutVersion,
    string ManifestVersion,
    GridSpecDto Grid,
    IReadOnlyList<ResolvedDashboardWidget> Widgets,
    IReadOnlySet<string> AllowedKeys,
    bool HasAllowedGatedWidgets,
    bool CapabilitiesUnavailable);

/// <summary>
/// Resolves the authorized dashboard widget set and final rectangles. This is the only owner of the
/// layout-normalization write shared by bootstrap and manifest reads.
/// </summary>
public sealed class DashboardManifestBuilder(
    IUserDashboardRepository dashboards,
    IDashboardWidgetAccess access,
    ICurrentUser currentUser,
    DashboardSeeder seeder)
{
    public const int RowHeight = 96;
    public const int Gap = 12;

    public async Task<Result<DashboardManifestBuild>> BuildAsync(
        Guid dashboardId,
        string breakpoint,
        CancellationToken ct)
        => await BuildResolvedAsync(
            breakpoint,
            async () =>
            {
                var dashboard = await dashboards.GetByIdAsync(currentUser.TenantId, dashboardId, ct);
                return IsOwnedByCurrentUser(dashboard) ? dashboard : null;
            },
            ct);

    public async Task<Result<DashboardManifestBuild>> BuildByKeyAsync(
        string dashboardKey,
        string breakpoint,
        CancellationToken ct)
        => await BuildResolvedAsync(
            breakpoint,
            async () =>
            {
                if (dashboardKey is not (DashboardKeys.MyWork or DashboardKeys.MyTeam))
                    return null;

                var dashboard = await dashboards.GetAsync(
                    currentUser.TenantId,
                    currentUser.UserId,
                    dashboardKey,
                    ct);
                // A first-time user has no row yet: seed it here, as GET /dashboards/me does, because the
                // key-based load no longer calls /me first.
                dashboard ??= await seeder.EnsureAsync(dashboardKey, ct);
                return IsOwnedByCurrentUser(dashboard) ? dashboard : null;
            },
            ct);

    private async Task<Result<DashboardManifestBuild>> BuildResolvedAsync(
        string breakpoint,
        Func<Task<UserDashboard?>> resolveDashboard,
        CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<DashboardManifestBuild>.Forbidden();

        if (!Breakpoints.All.Contains(breakpoint))
            return Result<DashboardManifestBuild>.UnprocessableEntity($"Unknown breakpoint '{breakpoint}'.");

        var dashboard = await resolveDashboard();
        if (dashboard is null)
            return Result<DashboardManifestBuild>.NotFound("Dashboard not found.");

        var columns = Breakpoints.Columns(breakpoint);
        var allowed = await access.GetAllowedKeysAsync(dashboard.DashboardKey, ct);
        var capabilitiesUnavailable = await access.CapabilitiesUnavailableAsync(ct);
        var visible = DashboardLayoutSupport.VisibleWidgets(dashboard, allowed);

        var variant = DashboardLayoutSupport.VariantRects(dashboard.DashboardKey, visible, allowed, breakpoint);
        var final = variant ?? ResolveRects(visible, breakpoint, columns);

        var changed = false;
        foreach (var widget in variant is null ? visible : [])
        {
            var rect = final[widget.Id];
            var row = widget.Layouts.FirstOrDefault(l => l.Breakpoint == breakpoint);
            if (row is null)
            {
                widget.Layouts.Add(new DashboardWidgetLayout
                {
                    Id = SequentialGuid.NewId(), TenantId = dashboard.TenantId, WidgetId = widget.Id,
                    Breakpoint = breakpoint, X = rect.X, Y = rect.Y, W = rect.W, H = rect.H,
                });
                changed = true;
            }
            else if (row.X != rect.X || row.Y != rect.Y || row.W != rect.W || row.H != rect.H)
            {
                row.X = rect.X; row.Y = rect.Y; row.W = rect.W; row.H = rect.H;
                changed = true;
            }
        }

        var version = dashboard.LayoutVersion;
        if (changed)
        {
            var expected = dashboard.LayoutVersion;
            // On a lost race the next load retries; keep the computed layout with the old version.
            if (await dashboards.SaveWithVersionAsync(dashboard, expected, ct))
                version = dashboard.LayoutVersion;
        }

        var widgets = visible
            .Select(widget => new ResolvedDashboardWidget(
                widget,
                final[widget.Id],
                SizeFor(widget, columns)))
            .OrderBy(widget => widget.Layout.Y)
            .ThenBy(widget => widget.Layout.X)
            .ToList();

        var hasGated = dashboard.DashboardKey != DashboardKeys.MyTeam
            || allowed.Contains(DashboardWidgetAccess.TeamStatus)
            || allowed.Contains(DashboardWidgetAccess.TeamProgress);
        var manifestVersion = DashboardManifestVersion.Create(
            dashboard.Id,
            dashboard.TenantId,
            dashboard.UserId,
            breakpoint,
            version,
            allowed,
            capabilitiesUnavailable);
        return Result<DashboardManifestBuild>.Success(new DashboardManifestBuild(
            dashboard,
            version,
            manifestVersion,
            new GridSpecDto(breakpoint, columns, RowHeight, Gap),
            widgets,
            allowed,
            hasGated,
            capabilitiesUnavailable));
    }

    private bool IsOwnedByCurrentUser(UserDashboard? dashboard) =>
        dashboard is not null
        && dashboard.TenantId == currentUser.TenantId
        && dashboard.UserId == currentUser.UserId;

    /// <summary>Keeps valid non-overlapping stored rects, auto-places the rest, then gravity-compacts.</summary>
    private static Dictionary<Guid, GridRect> ResolveRects(
        List<DashboardWidget> visible,
        string breakpoint,
        int columns)
    {
        var stored = visible.ToDictionary(
            widget => widget.Id,
            widget => widget.Layouts.FirstOrDefault(layout => layout.Breakpoint == breakpoint));

        var accepted = new List<(Guid Id, GridRect Rect)>();
        var pending = new List<DashboardWidget>();

        var candidates = visible
            .Where(widget => stored[widget.Id] is { } layout && InBounds(layout, columns))
            .OrderBy(widget => stored[widget.Id]!.Y)
            .ThenBy(widget => stored[widget.Id]!.X);
        foreach (var widget in candidates)
        {
            var layout = stored[widget.Id]!;
            var rect = new GridRect(layout.X, layout.Y, layout.W, layout.H);
            if (accepted.Any(item => DashboardGrid.Overlaps(item.Rect, rect)))
                pending.Add(widget);
            else
                accepted.Add((widget.Id, rect));
        }

        pending.AddRange(visible.Where(widget =>
            stored[widget.Id] is not { } layout || !InBounds(layout, columns)));

        foreach (var widget in pending)
        {
            var (width, height) = PlacementSize(widget, stored[widget.Id], breakpoint, columns);
            accepted.Add((widget.Id, DashboardGrid.AutoPlace(
                accepted.Select(item => item.Rect), width, height, columns)));
        }

        var compacted = DashboardGrid.Compact(
            accepted.Select(item => (item.Id.ToString(), item.Rect)).ToList());
        return compacted.ToDictionary(item => Guid.Parse(item.Key), item => item.Rect);
    }

    private static bool InBounds(DashboardWidgetLayout layout, int columns) =>
        layout.X >= 0 && layout.Y >= 0 && layout.W >= 1 && layout.H >= 1
        && layout.X < columns && layout.W <= columns - layout.X
        && layout.H <= DashboardGrid.MaxRows - layout.Y;

    private static (int Width, int Height) PlacementSize(
        DashboardWidget widget,
        DashboardWidgetLayout? row,
        string breakpoint,
        int columns)
    {
        if (row is { W: >= 1, H: >= 1 } && row.H <= DashboardGrid.MaxRows)
            return (Math.Min(row.W, columns), row.H);

        var definition = DashboardWidgetRegistry.Get(widget.WidgetKey);
        if (definition is null)
            return (Math.Min(3, columns), 3);

        var (defaultWidth, defaultHeight) = DashboardWidgetRegistry.DefaultSize(widget.WidgetKey);
        var width = breakpoint switch
        {
            Breakpoints.Mobile => columns,
            Breakpoints.Tablet => DashboardWidgetRegistry.TabletWidth(definition, defaultWidth),
            _ => defaultWidth,
        };
        return (Math.Min(width, columns), defaultHeight);
    }

    private static WidgetSizeDto SizeFor(DashboardWidget widget, int columns)
    {
        var definition = DashboardWidgetRegistry.Get(widget.WidgetKey);
        return definition is null
            ? new WidgetSizeDto(1, 1, columns, DashboardGrid.MaxRows)
            : new WidgetSizeDto(
                Math.Min(definition.MinW, columns),
                definition.MinH,
                Math.Min(definition.MaxW, columns),
                definition.MaxH);
    }
}
