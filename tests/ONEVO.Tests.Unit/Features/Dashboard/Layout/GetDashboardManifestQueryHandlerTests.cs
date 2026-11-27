using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Dashboard.Layout.Access;
using ONEVO.Application.Features.Dashboard.Layout.Data;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardBootstrap;
using ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifest;
using ONEVO.Application.Features.Dashboard.Layout.Registry;
using ONEVO.Application.Features.Dashboard.Layout.RepositoryInterfaces;
using ONEVO.Application.Features.Dashboard.Layout.Services;
using ONEVO.Domain.Features.Dashboard.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Dashboard.Layout;

public sealed class GetDashboardManifestQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    private readonly Mock<IUserDashboardRepository> _repo = new();
    private readonly Mock<IDashboardWidgetAccess> _access = new();
    private readonly Mock<ICurrentUser> _user = new();

    private DashboardManifestBuilder Builder()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        return new DashboardManifestBuilder(_repo.Object, _access.Object, _user.Object);
    }

    private UserDashboard Seed()
    {
        var dashboard = new UserDashboard
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            UserId = UserId,
            DashboardKey = DashboardKeys.MyWork,
            LayoutVersion = 4,
            Widgets = DashboardSeeder.BuildDefaultWidgets(TenantId, DashboardKeys.MyWork),
        };
        foreach (var widget in dashboard.Widgets)
        {
            widget.Id = Guid.NewGuid();
            widget.DashboardId = dashboard.Id;
            foreach (var layout in widget.Layouts)
                layout.WidgetId = widget.Id;
        }

        dashboard.Widgets.Add(new DashboardWidget
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            DashboardId = dashboard.Id,
            WidgetKey = "retired-widget",
            Layouts =
            [
                new DashboardWidgetLayout
                {
                    TenantId = TenantId,
                    Breakpoint = Breakpoints.Desktop,
                    X = 9,
                    Y = 20,
                    W = 3,
                    H = 3,
                },
            ],
        });
        _repo.Setup(r => r.GetByIdAsync(TenantId, dashboard.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(dashboard);
        _repo.Setup(r => r.SaveWithVersionAsync(dashboard, It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _access.Setup(a => a.GetAllowedKeysAsync(DashboardKeys.MyWork, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyWork)
                .Select(definition => definition.Key)
                .ToHashSet(StringComparer.Ordinal));
        return dashboard;
    }

    [Fact]
    public async Task Returns_layout_only_contract_with_bootstrap_rectangles_and_data_sources()
    {
        var dashboard = Seed();
        var builder = Builder();
        var manifest = await new GetDashboardManifestQueryHandler(builder)
            .Handle(new GetDashboardManifestQuery(dashboard.Id, Breakpoints.Desktop), default);

        var orchestrator = new Mock<IWidgetDataOrchestrator>();
        orchestrator.Setup(o => o.LoadAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, (WidgetDataStateDto State, object? Data)>());
        var bootstrap = await new GetDashboardBootstrapQueryHandler(builder, orchestrator.Object)
            .Handle(new GetDashboardBootstrapQuery(dashboard.Id, Breakpoints.Desktop), default);

        Assert.True(manifest.IsSuccess);
        Assert.Equal(dashboard.Id, manifest.Value!.Id);
        Assert.Equal(DashboardKeys.MyWork, manifest.Value.Key);
        Assert.Equal("My Work", manifest.Value.Title);
        Assert.Equal(4, manifest.Value.LayoutVersion);
        Assert.NotEmpty(manifest.Value.ManifestVersion);
        Assert.Equal(new GridSpecDto(Breakpoints.Desktop, 12, 96, 12), manifest.Value.Grid);
        Assert.Equal(
            bootstrap.Value!.Widgets.Select(widget => (widget.InstanceId, widget.Layout)),
            manifest.Value.Widgets.Select(widget => (widget.InstanceId, widget.Layout)));
        Assert.Equal("server", manifest.Value.Widgets.Single(widget => widget.WidgetKey == "today-total-time").DataSource);
        Assert.Equal("client", manifest.Value.Widgets.Single(widget => widget.WidgetKey == "quick-actions").DataSource);
        Assert.Equal("client", manifest.Value.Widgets.Single(widget => widget.WidgetKey == "my-tasks").DataSource);
        Assert.Equal("unsupported", manifest.Value.Widgets.Single(widget => widget.WidgetKey == "retired-widget").DataSource);
    }

    [Fact]
    public async Task Other_users_dashboard_is_not_found()
    {
        var dashboard = Seed();
        dashboard.UserId = Guid.NewGuid();

        var result = await new GetDashboardManifestQueryHandler(Builder())
            .Handle(new GetDashboardManifestQuery(dashboard.Id, Breakpoints.Desktop), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
    }
}
