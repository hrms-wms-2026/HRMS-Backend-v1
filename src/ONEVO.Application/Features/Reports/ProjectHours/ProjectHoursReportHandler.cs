using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.Services;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;

namespace ONEVO.Application.Features.Reports.ProjectHours;

/// <summary>
/// Project hours report. Same gate and scope as the timesheet (attendance:read, TimeTrackingRead coverage, the viewer
/// included): a task is listed when one of those people clocked time on it in the range, measured in each person's own
/// days. The estimate is compared with the task's total logged time by anyone, because the estimate covers everyone's
/// work on it. Lives in Features/Reports for the same architecture reason as the timesheet.
/// </summary>
public sealed class ProjectHoursReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    ITeamTimeReadRepository teamTime,
    ITaskHoursReadRepository taskHours,
    IDateTimeProvider clock)
    : IRequestHandler<GetProjectHoursReportQuery, Result<ProjectHoursReportResponse>>,
      IRequestHandler<ExportProjectHoursReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;

    /// <summary>Shown instead of the name of an assignee outside the viewer's visibility.</summary>
    public const string NotInView = "Not in your view";

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<ProjectHoursReportResponse>> Handle(GetProjectHoursReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<ProjectHoursReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<ProjectHoursReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<ProjectHoursReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var budgets = (query.Budget ?? []).Select(b => b.Trim().ToLowerInvariant()).Where(b => b.Length > 0).ToHashSet();
        if (budgets.Any(b => !ProjectHoursBudgets.All.Contains(b)))
            return Result<ProjectHoursReportResponse>.Failure("Budget must be over, within or none.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<ProjectHoursReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<ProjectHoursReportResponse>.Success(Empty(query, now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, actor.LegalEntityId.Value, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);
        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new ProjectHoursReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Whose time counts: the department filter narrows the viewer's people.
        var counted = query.DepartmentId is null
            ? covered
            : covered.Where(id => people.GetValueOrDefault(id)?.DepartmentId == query.DepartmentId).ToList();
        if (counted.Count == 0)
            return Result<ProjectHoursReportResponse>.Success(Empty(query, now) with { Departments = departments });

        var zoneIds = await teamTime.GetTimezonesAsync(tenantId, counted, ct);
        var windows = counted.ToDictionary(id => id, id =>
        {
            var zone = ZoneOf(zoneIds.GetValueOrDefault(id));
            return (Start: PlannerActuals.DayBounds(query.From, zone).Start, End: PlannerActuals.DayBounds(query.To, zone).End);
        });

        var sessions = await teamTime.ListSessionsForEmployeesAsync(
            tenantId, counted, windows.Values.Min(w => w.Start), windows.Values.Max(w => w.End), ct);
        var inRange = new Dictionary<Guid, TimeSpan>();
        foreach (var session in sessions)
        {
            if (!windows.TryGetValue(session.EmployeeId, out var window))
                continue;
            var span = Min(session.ClockOut ?? now, window.End) - Max(session.ClockIn, window.Start);
            if (span > TimeSpan.Zero)
                inRange[session.TaskId] = inRange.GetValueOrDefault(session.TaskId) + span;
        }

        var taskIds = inRange.Where(kv => Minutes(kv.Value) > 0).Select(kv => kv.Key).ToList();
        var tasks = await taskHours.GetTasksAsync(tenantId, taskIds, ct);
        var projectOptions = tasks.Values
            .GroupBy(t => t.ProjectId)
            .Select(g => new ProjectHoursReportOption(g.Key, g.First().Project))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var listed = tasks.Values.Where(t => query.ProjectId is null || t.ProjectId == query.ProjectId).ToList();
        var allTime = (await taskHours.ListSessionsForTasksAsync(tenantId, listed.Select(t => t.TaskId).ToList(), ct))
            .GroupBy(s => s.TaskId)
            .ToDictionary(g => g.Key, g => g.Aggregate(TimeSpan.Zero, (sum, s) =>
            {
                var span = (s.ClockOut ?? now) - s.ClockIn;
                return span > TimeSpan.Zero ? sum + span : sum;
            }));

        var search = query.Search?.Trim();
        var rows = listed
            .Select(t => ToRow(t, Hours(Minutes(inRange[t.TaskId])), Hours(Minutes(allTime.GetValueOrDefault(t.TaskId))), identities))
            .Where(r => budgets.Count == 0 || budgets.Contains(r.BudgetKey))
            .Where(r => string.IsNullOrEmpty(search)
                || r.Project.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.Task.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.TaskId.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (r.Assignee?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(r => r.Project, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.TaskId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Task, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totals = new ProjectHoursReportTotals(
            rows.Count,
            rows.Sum(r => r.EstimatedHours ?? 0m),
            rows.Sum(r => r.LoggedHours),
            rows.Sum(r => r.TotalLoggedHours),
            rows.Count(r => r.BudgetKey == ProjectHoursBudgets.Over),
            rows.Count(r => r.BudgetKey == ProjectHoursBudgets.Within),
            rows.Count(r => r.BudgetKey == ProjectHoursBudgets.None));

        return Result<ProjectHoursReportResponse>.Success(new ProjectHoursReportResponse(
            query.From, query.To, rows, departments, projectOptions, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportProjectHoursReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = ProjectHoursReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetProjectHoursReportQuery(
            query.From, query.To, query.DepartmentId, query.ProjectId, query.Search, query.Budget), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? ProjectHoursReportColumns.Csv(report.Value!, columns)
            : ProjectHoursReportColumns.Xlsx(report.Value!, columns));
    }

    private static ProjectHoursReportRow ToRow(TaskHoursDetail task, decimal logged, decimal totalLogged,
        IReadOnlyDictionary<Guid, AttendanceHistoryEmployee> identities)
    {
        var estimate = task.EstimatedHours is > 0m ? task.EstimatedHours : null;
        var budget = estimate is null ? ProjectHoursBudgets.None
            : totalLogged > estimate ? ProjectHoursBudgets.Over
            : ProjectHoursBudgets.Within;

        var assignee = task.AssigneeId is Guid id
            ? identities.GetValueOrDefault(id)?.DisplayName ?? NotInView
            : null;

        return new ProjectHoursReportRow(
            task.TaskId,
            task.Project,
            task.ShortId,
            task.Title,
            task.Sprint,
            assignee,
            task.Status,
            task.DueDate,
            task.CompletedAt is DateTimeOffset done ? DateOnly.FromDateTime(done.UtcDateTime) : null,
            estimate,
            logged,
            totalLogged,
            estimate is decimal e ? Math.Max(0m, e - totalLogged) : null,
            estimate is decimal e2 ? Math.Round(totalLogged / e2 * 100m, 1, MidpointRounding.AwayFromZero) : null,
            budget,
            ProjectHoursBudgets.Label(budget));
    }

    private static ProjectHoursReportResponse Empty(GetProjectHoursReportQuery query, DateTimeOffset now) =>
        new(query.From, query.To, [], [], [], new ProjectHoursReportTotals(0, 0m, 0m, 0m, 0, 0, 0), now);

    private static int Minutes(TimeSpan span) => (int)Math.Round(span.TotalMinutes, MidpointRounding.AwayFromZero);

    private static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);

    /// <summary>An unknown zone id reads in UTC instead of failing, like the Planner.</summary>
    private static TimeZoneInfo ZoneOf(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var info) ? info : TimeZoneInfo.Utc;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
