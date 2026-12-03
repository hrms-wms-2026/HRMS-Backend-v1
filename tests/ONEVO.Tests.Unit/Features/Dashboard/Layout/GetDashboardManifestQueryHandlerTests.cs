using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Dashboard.Layout.Access;
using ONEVO.Application.Features.Dashboard.Layout.Data;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardBootstrap;
using ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifest;
using ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifestByKey;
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

    private DashboardManifestBuilder Builder(bool authenticated = true)
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(authenticated);
        return new DashboardManifestBuilder(
            _repo.Object, _access.Object, _user.Object, new DashboardSeeder(_repo.Object, _user.Object));
    }

    private UserDashboard Seed(string dashboardKey = DashboardKeys.MyWork)
    {
        var dashboard = new UserDashboard
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            UserId = UserId,
            DashboardKey = dashboardKey,
            LayoutVersion = 4,
            Widgets = DashboardSeeder.BuildDefaultWidgets(TenantId, dashboardKey),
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
        _repo.Setup(r => r.GetByKeyAsync(TenantId, UserId, dashboardKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(dashboard);
        _repo.Setup(r => r.SaveWithVersionAsync(dashboard, It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _access.Setup(a => a.GetAllowedKeysAsync(dashboardKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DashboardWidgetRegistry.ForDashboard(dashboardKey)
                .Select(definition => definition.Key)
                .ToHashSet(StringComparer.Ordinal));
        return dashboard;
    }

    private void Allow(string dashboardKey, IEnumerable<string> keys) =>
        _access.Setup(a => a.GetAllowedKeysAsync(dashboardKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(keys.ToHashSet(StringComparer.Ordinal));

    private static GetDashboardBootstrapQueryHandler BootstrapHandler(DashboardManifestBuilder builder)
    {
        var orchestrator = new Mock<IWidgetDataOrchestrator>();
        orchestrator.Setup(o => o.LoadAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, (WidgetDataStateDto State, object? Data)>());
        return new GetDashboardBootstrapQueryHandler(builder, orchestrator.Object);
    }

    [Fact]
    public async Task Returns_layout_only_contract_with_bootstrap_rectangles_and_data_sources()
    {
        var dashboard = Seed();
        var builder = Builder();
        var manifest = await new GetDashboardManifestQueryHandler(builder)
            .Handle(new GetDashboardManifestQuery(dashboard.Id, Breakpoints.Desktop), default);

        var bootstrap = await BootstrapHandler(builder)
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

    [Theory]
    [InlineData(DashboardKeys.MyWork, Breakpoints.Desktop, false)]
    [InlineData(DashboardKeys.MyWork, Breakpoints.Tablet, false)]
    [InlineData(DashboardKeys.MyWork, Breakpoints.Mobile, false)]
    [InlineData(DashboardKeys.MyWork, Breakpoints.Desktop, true)]
    [InlineData(DashboardKeys.MyTeam, Breakpoints.Desktop, false)]
    [InlineData(DashboardKeys.MyTeam, Breakpoints.Desktop, true)]
    public async Task Manifest_rectangles_match_bootstrap_for_permissions_and_breakpoints(
        string dashboardKey,
        string breakpoint,
        bool fullAccess)
    {
        var dashboard = Seed(dashboardKey);
        var allowed = DashboardWidgetRegistry.ForDashboard(dashboardKey)
            .Select(definition => definition.Key)
            .Where(key => fullAccess || key is not "action-center" and not "team-status" and not "team-attendance")
            .ToArray();
        Allow(dashboardKey, allowed);
        var builder = Builder();

        var manifest = await new GetDashboardManifestQueryHandler(builder)
            .Handle(new GetDashboardManifestQuery(dashboard.Id, breakpoint), default);
        var bootstrap = await BootstrapHandler(builder)
            .Handle(new GetDashboardBootstrapQuery(dashboard.Id, breakpoint), default);

        Assert.Equal(
            bootstrap.Value!.Widgets.Select(widget => (widget.InstanceId, widget.Layout)),
            manifest.Value!.Widgets.Select(widget => (widget.InstanceId, widget.Layout)));
    }

    [Fact]
    public async Task Customized_manifest_rectangles_match_bootstrap()
    {
        var dashboard = Seed();
        var layout = dashboard.Widgets.Single(widget => widget.WidgetKey == "my-tasks")
            .Layouts.Single(row => row.Breakpoint == Breakpoints.Desktop);
        layout.W = 4;
        Allow(DashboardKeys.MyWork, DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyWork)
            .Select(definition => definition.Key)
            .Where(key => key != "action-center"));
        var builder = Builder();

        var manifest = await new GetDashboardManifestQueryHandler(builder)
            .Handle(new GetDashboardManifestQuery(dashboard.Id, Breakpoints.Desktop), default);
        var bootstrap = await BootstrapHandler(builder)
            .Handle(new GetDashboardBootstrapQuery(dashboard.Id, Breakpoints.Desktop), default);

        Assert.Equal(
            bootstrap.Value!.Widgets.Select(widget => (widget.InstanceId, widget.Layout)),
            manifest.Value!.Widgets.Select(widget => (widget.InstanceId, widget.Layout)));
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

    [Fact]
    public async Task Key_query_returns_the_exact_same_authorized_manifest_as_id_query()
    {
        var dashboard = Seed();
        var builder = Builder();

        var byId = await new GetDashboardManifestQueryHandler(builder)
            .Handle(new GetDashboardManifestQuery(dashboard.Id, Breakpoints.Desktop), default);
        var byKey = await new GetDashboardManifestByKeyQueryHandler(builder)
            .Handle(new GetDashboardManifestByKeyQuery(DashboardKeys.MyWork, Breakpoints.Desktop), default);

        Assert.True(byId.IsSuccess);
        Assert.True(byKey.IsSuccess);
        byKey.Value.Should().BeEquivalentTo(byId.Value, options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task Unknown_key_is_not_found()
    {
        var result = await new GetDashboardManifestByKeyQueryHandler(Builder())
            .Handle(new GetDashboardManifestByKeyQuery("missing", Breakpoints.Desktop), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
    }

    [Theory]
    [InlineData(DashboardKeys.MyWork)]
    [InlineData(DashboardKeys.MyTeam)]
    public async Task First_key_query_seeds_a_missing_dashboard_like_the_dashboards_list_does(string dashboardKey)
    {
        // A brand-new user has never called GET /dashboards/me, so no dashboard row exists yet.
        // Like EfUserDashboardRepository.TryAddAsync, the insert assigns the missing ids.
        _repo.Setup(r => r.TryAddAsync(It.IsAny<UserDashboard>(), It.IsAny<CancellationToken>()))
            .Callback<UserDashboard, CancellationToken>((dashboard, _) =>
            {
                dashboard.Id = Guid.NewGuid();
                foreach (var widget in dashboard.Widgets)
                {
                    widget.Id = Guid.NewGuid();
                    widget.DashboardId = dashboard.Id;
                    foreach (var layout in widget.Layouts)
                        layout.WidgetId = widget.Id;
                }
            })
            .ReturnsAsync(true);
        _access.Setup(a => a.GetAllowedKeysAsync(dashboardKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DashboardWidgetRegistry.ForDashboard(dashboardKey)
                .Select(definition => definition.Key)
                .ToHashSet(StringComparer.Ordinal));

        var result = await new GetDashboardManifestByKeyQueryHandler(Builder())
            .Handle(new GetDashboardManifestByKeyQuery(dashboardKey, Breakpoints.Desktop), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(dashboardKey, result.Value!.Key);
        Assert.NotEmpty(result.Value.Widgets);
        _repo.Verify(r => r.TryAddAsync(
            It.Is<UserDashboard>(d =>
                d.TenantId == TenantId && d.UserId == UserId && d.DashboardKey == dashboardKey),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Unknown_key_is_never_seeded()
    {
        var result = await new GetDashboardManifestByKeyQueryHandler(Builder())
            .Handle(new GetDashboardManifestByKeyQuery("missing", Breakpoints.Desktop), default);

        Assert.Equal(404, result.StatusCode);
        _repo.Verify(r => r.TryAddAsync(It.IsAny<UserDashboard>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Invalid_breakpoint_is_rejected_before_key_lookup()
    {
        var result = await new GetDashboardManifestByKeyQueryHandler(Builder())
            .Handle(new GetDashboardManifestByKeyQuery(DashboardKeys.MyWork, "watch"), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(422, result.StatusCode);
        _repo.Verify(r => r.GetByKeyAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Unauthenticated_key_query_is_forbidden_before_lookup()
    {
        var result = await new GetDashboardManifestByKeyQueryHandler(Builder(authenticated: false))
            .Handle(new GetDashboardManifestByKeyQuery(DashboardKeys.MyWork, Breakpoints.Desktop), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
        _repo.Verify(r => r.GetByKeyAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Key_lookup_never_returns_a_dashboard_owned_by_another_user_or_tenant(bool otherTenant)
    {
        var dashboard = Seed();
        if (otherTenant)
            dashboard.TenantId = Guid.NewGuid();
        else
            dashboard.UserId = Guid.NewGuid();

        var result = await new GetDashboardManifestByKeyQueryHandler(Builder())
            .Handle(new GetDashboardManifestByKeyQuery(DashboardKeys.MyWork, Breakpoints.Desktop), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
    }
}
