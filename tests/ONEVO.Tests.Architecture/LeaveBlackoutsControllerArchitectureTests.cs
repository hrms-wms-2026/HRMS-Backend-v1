using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using ONEVO.Api.Contracts.Leave.Blackouts;
using ONEVO.Api.Controllers.Tenant.Leave;
using ONEVO.Api.Filters;
using Xunit;

namespace ONEVO.Tests.Architecture;

public class LeaveBlackoutsControllerArchitectureTests
{
    private static readonly Type ControllerType = typeof(LeaveBlackoutsController);

    [Fact]
    public void Controller_RequiresTenantPolicy()
    {
        Assert.Equal("TenantPolicy", ControllerType.GetCustomAttribute<AuthorizeAttribute>()!.Policy);
    }

    [Fact]
    public void Actions_UseExpectedPermissions()
    {
        // Managed like leave policies (leave:manage); readable by anyone who can request leave (MTG-12).
        Assert.Equal(new[] { "leave:read", "leave:read-own", "leave:manage" }, AnyPermissions(nameof(LeaveBlackoutsController.List)));
        Assert.Equal(new[] { "leave:read", "leave:read-own", "leave:manage" }, AnyPermissions(nameof(LeaveBlackoutsController.Calendar)));
        Assert.Equal("leave:manage", Permission(nameof(LeaveBlackoutsController.Impact)));
        Assert.Equal("leave:manage", Permission(nameof(LeaveBlackoutsController.Create)));
        Assert.Equal("leave:manage", Permission(nameof(LeaveBlackoutsController.Update)));
        Assert.Equal("leave:manage", Permission(nameof(LeaveBlackoutsController.Deactivate)));
    }

    [Fact]
    public void Controller_InjectsIMediatorOnly()
    {
        var parameter = Assert.Single(Assert.Single(ControllerType.GetConstructors()).GetParameters());
        Assert.Equal("IMediator", parameter.ParameterType.Name);
    }

    [Fact]
    public void RequestContract_DoesNotExposeTenantId()
    {
        Assert.DoesNotContain(typeof(SaveLeaveBlackoutRequest).GetProperties(),
            p => string.Equals(p.Name, "TenantId", StringComparison.OrdinalIgnoreCase));
    }

    private static string Permission(string action)
    {
        var attribute = ControllerType.GetMethod(action)!.GetCustomAttribute<RequirePermissionAttribute>();
        Assert.NotNull(attribute);
        return (string)typeof(RequirePermissionAttribute)
            .GetField("_permission", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(attribute)!;
    }

    private static string[] AnyPermissions(string action)
    {
        var attribute = ControllerType.GetMethod(action)!.GetCustomAttribute<RequireAnyPermissionAttribute>();
        Assert.NotNull(attribute);
        return (string[])typeof(RequireAnyPermissionAttribute)
            .GetField("_permissions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(attribute)!;
    }
}
