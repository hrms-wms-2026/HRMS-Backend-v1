using Xunit;

namespace ONEVO.Tests.Architecture;

public sealed class EmployeesControllerArchitectureTests
{
    [Fact]
    public void EmployeesController_DoesNotReferenceApplicationDbContextOrRepositoriesDirectly()
    {
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        Assert.DoesNotContain("ApplicationDbContext", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EfEmployeeRepository", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IEmployeeRepository", source, StringComparison.Ordinal);
    }

    [Fact]
    public void EmployeesController_OnlyDependsOnIMediatorConstructorParameter()
    {
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        Assert.Contains("private readonly IMediator _mediator;", source, StringComparison.Ordinal);
    }

    // EMPLOYEE_LIST_AUTHORITY_RESOLVER_BACKEND_PART1 requirement 17/18: the List action keeps
    // requiring employees:read (unchanged from before this task - see the report's "self
    // visibility decision" section for why this was not loosened) and takes no tenantId
    // parameter from the query string or request body; tenant context always comes from
    // ICurrentUser inside the handler.
    [Fact]
    public void EmployeesController_NoLongerUsesEmployeesReadPermission()
    {
        // Employee visibility is relationship-based (management coverage): the directory and
        // per-employee endpoints never gate on a permission code.
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        Assert.DoesNotContain("\"employees:read\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void EmployeesController_List_DoesNotAcceptATenantIdParameter()
    {
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        var listActionIndex = source.IndexOf("public async Task<IActionResult> List(", StringComparison.Ordinal);
        var listActionEnd = source.IndexOf(")", listActionIndex, StringComparison.Ordinal);
        var signature = source[listActionIndex..listActionEnd];

        Assert.DoesNotContain("tenantId", signature, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EmployeesController_GetWorkGraph_RequiresVisibleEmployeeAndUsesTheWorkGraphRoute()
    {
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        var actionIndex = source.IndexOf("public async Task<IActionResult> GetWorkGraph(", StringComparison.Ordinal);
        Assert.True(actionIndex > 0, "Could not locate the GetWorkGraph action.");

        var preceding = source[..actionIndex];
        var routeIndex = preceding.LastIndexOf("[HttpGet(\"{id:guid}/work-graph\")]", StringComparison.Ordinal);
        var permissionIndex = preceding.LastIndexOf("[RequireVisibleEmployee]", StringComparison.Ordinal);
        Assert.True(routeIndex > 0, "GetWorkGraph is missing [HttpGet(\"{id:guid}/work-graph\")].");
        Assert.True(permissionIndex > routeIndex, "GetWorkGraph is missing [RequireVisibleEmployee] after its route attribute.");
    }

    [Theory]
    [InlineData("overview/attendance", "GetOverviewAttendance")]
    [InlineData("overview/attendance-discipline", "GetOverviewAttendanceDiscipline")]
    [InlineData("overview/time-off", "GetOverviewTimeOff")]
    [InlineData("overview/work", "GetOverviewWork")]
    [InlineData("overview/delivery", "GetOverviewDelivery")]
    [InlineData("overview/activity", "GetOverviewActivity")]
    [InlineData("overview/approvals", "GetOverviewApprovals")]
    [InlineData("work-activity/needs-attention", "GetWorkActivityNeedsAttention")]
    [InlineData("work-activity/recent-tasks", "GetWorkActivityRecentTasks")]
    [InlineData("work-activity/delivery-trend", "GetWorkActivityDeliveryTrend")]
    [InlineData("work-activity/activity-by-hour", "GetWorkActivityByHour")]
    [InlineData("work-activity/app-usage", "GetWorkActivityAppUsage")]
    [InlineData("work-activity/work-pattern", "GetWorkActivityWorkPattern")]
    [InlineData("overview/checklists", "GetOverviewChecklists")]
    [InlineData("overview/history", "GetOverviewHistory")]
    [InlineData("overview/upcoming", "GetOverviewUpcoming")]
    [InlineData("overview/recent-activity", "GetOverviewRecentActivity")]
    public void EmployeesController_OverviewWidgetActions_RequireVisibleEmployeeAndUseTheirRoute(string route, string action)
    {
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        var actionIndex = source.IndexOf($"public async Task<IActionResult> {action}(", StringComparison.Ordinal);
        Assert.True(actionIndex > 0, $"Could not locate the {action} action.");

        var preceding = source[..actionIndex];
        var routeIndex = preceding.LastIndexOf($"[HttpGet(\"{{id:guid}}/{route}\")]", StringComparison.Ordinal);
        var permissionIndex = preceding.LastIndexOf("[RequireVisibleEmployee]", StringComparison.Ordinal);
        Assert.True(routeIndex > 0, $"{action} is missing its [HttpGet] route for {route}.");
        Assert.True(permissionIndex > routeIndex, $"{action} is missing [RequireVisibleEmployee] after its route attribute.");
    }

    // Employee work schedule: the read relies on the handler's visibility check (there is no
    // employees:read), the three writes require employees:write; the handlers add the coverage check.
    [Theory]
    [InlineData("HttpGet", "{id:guid}/work-schedule", "GetWorkSchedule", null)]
    [InlineData("HttpPost", "{id:guid}/work-schedule", "AddWorkSchedule", "PermissionCatalog.Employees.Write")]
    [InlineData("HttpPut", "{id:guid}/work-schedule/{versionId:guid}", "UpdateWorkSchedule", "PermissionCatalog.Employees.Write")]
    [InlineData("HttpDelete", "{id:guid}/work-schedule/{versionId:guid}", "DeleteWorkSchedule", "PermissionCatalog.Employees.Write")]
    public void EmployeesController_WorkScheduleActions_CarryTheirRouteAndPermission(
        string verb, string route, string action, string? permission)
    {
        var path = FindRepositoryPath(
            "src", "ONEVO.Api", "Controllers", "Tenant", "CoreHr", "EmployeesController.cs");
        var source = File.ReadAllText(path);

        var actionIndex = source.IndexOf($"public async Task<IActionResult> {action}(", StringComparison.Ordinal);
        Assert.True(actionIndex > 0, $"Could not locate the {action} action.");

        var routeAttribute = $"[{verb}(\"{route}\")]";
        var routeIndex = source[..actionIndex].LastIndexOf(routeAttribute, StringComparison.Ordinal);
        Assert.True(routeIndex > 0, $"{action} is missing {routeAttribute}.");

        // Only the attributes between this action's route and its signature.
        var attributes = source[routeIndex..actionIndex];
        Assert.DoesNotContain("public ", attributes, StringComparison.Ordinal);

        if (permission is null)
            Assert.DoesNotContain("[RequirePermission(", attributes, StringComparison.Ordinal);
        else
            Assert.Contains($"[RequirePermission({permission})]", attributes, StringComparison.Ordinal);
    }

    private static string FindRepositoryPath(params string[] segments)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var repositoryMarker = Path.Combine(directory.FullName, "src", "ONEVO.Api");
            if (Directory.Exists(repositoryMarker))
            {
                return Path.Combine([directory.FullName, .. segments]);
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
