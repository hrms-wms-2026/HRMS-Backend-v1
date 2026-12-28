using ONEVO.Application.Features.Dashboard.Layout.Services;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Dashboard.Layout;

public sealed class DashboardManifestVersionTests
{
    private static readonly Guid DashboardId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid UserId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void Allowed_key_order_does_not_change_digest()
    {
        var first = DashboardManifestVersion.Create(
            DashboardId, TenantId, UserId, "desktop", 7,
            ["today-total-time", "active-projects"], capabilitiesUnavailable: false);
        var second = DashboardManifestVersion.Create(
            DashboardId, TenantId, UserId, "desktop", 7,
            ["active-projects", "today-total-time"], capabilitiesUnavailable: false);

        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void Every_binding_input_changes_digest()
    {
        var baseline = Create();

        Assert.NotEqual(baseline, Create(dashboardId: Guid.NewGuid()));
        Assert.NotEqual(baseline, Create(tenantId: Guid.NewGuid()));
        Assert.NotEqual(baseline, Create(userId: Guid.NewGuid()));
        Assert.NotEqual(baseline, Create(breakpoint: "tablet"));
        Assert.NotEqual(baseline, Create(layoutVersion: 8));
        Assert.NotEqual(baseline, Create(allowedKeys: ["active-projects"]));
        Assert.NotEqual(baseline, Create(capabilitiesUnavailable: true));
    }

    private static string Create(
        Guid? dashboardId = null,
        Guid? tenantId = null,
        Guid? userId = null,
        string breakpoint = "desktop",
        long layoutVersion = 7,
        IReadOnlyCollection<string>? allowedKeys = null,
        bool capabilitiesUnavailable = false) =>
        DashboardManifestVersion.Create(
            dashboardId ?? DashboardId,
            tenantId ?? TenantId,
            userId ?? UserId,
            breakpoint,
            layoutVersion,
            allowedKeys ?? ["active-projects", "today-total-time"],
            capabilitiesUnavailable);
}
