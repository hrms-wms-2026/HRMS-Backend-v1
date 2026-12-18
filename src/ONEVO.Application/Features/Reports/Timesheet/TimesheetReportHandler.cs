using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.Services;
using ONEVO.Application.Features.WorkManagement.Projects.RepositoryInterfaces;

namespace ONEVO.Application.Features.Reports.Timesheet;

/// <summary>
/// Timesheet report: task clocking sessions of every employee the viewer may see (attendance:read, TimeTrackingRead
/// coverage, themselves included, the same scope as the attendance summary), cut into each person's own local days.
/// Lives outside Features/WorkManagement because WorkManagement may only reach IEmployeeAuthorityResolver through
/// Approvals (MyTeamBoundaryArchitectureTests); it reads work data through the batched ITeamTimeReadRepository.
/// </summary>
public sealed class TimesheetReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    ITeamTimeReadRepository teamTime,
    IProjectRepository projects,
    IDateTimeProvider clock)
    : IRequestHandler<GetTimesheetReportQuery, Result<TimesheetReportResponse>>,
      IRequestHandler<ExportTimesheetReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;
    public const string UnknownTask = "Unknown task";

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<TimesheetReportResponse>> Handle(GetTimesheetReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<TimesheetReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<TimesheetReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<TimesheetReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<TimesheetReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<TimesheetReportResponse>.Success(Empty(query, now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, actor.LegalEntityId.Value, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);
        var zoneIds = await teamTime.GetTimezonesAsync(tenantId, covered, ct);
        var windows = covered.ToDictionary(id => id, id =>
        {
            var zone = ZoneOf(zoneIds.GetValueOrDefault(id));
            return (Zone: zone, Start: PlannerActuals.DayBounds(query.From, zone).Start, End: PlannerActuals.DayBounds(query.To, zone).End);
        });

        var sessions = await teamTime.ListSessionsForEmployeesAsync(
            tenantId, covered, windows.Values.Min(w => w.Start), windows.Values.Max(w => w.End), ct);
        var tasks = await teamTime.GetTasksAsync(tenantId, sessions.Select(s => s.TaskId).Distinct().ToList(), ct);
        var projectIds = tasks.Values.Where(t => t.ProjectId is not null).Select(t => t.ProjectId!.Value).Distinct().ToList();
        var projectNames = projectIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await projects.ListByIdsAsync(tenantId, projectIds, ct)).ToDictionary(p => p.Id, p => p.Name);

        // (employee, local date, task) → time clocked.
        var spans = new Dictionary<(Guid EmployeeId, DateOnly Date, Guid TaskId), TimeSpan>();
        foreach (var session in sessions)
        {
            if (!windows.TryGetValue(session.EmployeeId, out var window))
                continue;
            var start = Max(session.ClockIn, window.Start);
            var end = Min(session.ClockOut ?? now, window.End);
            if (end <= start)
                continue;

            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, window.Zone).DateTime);
            while (true)
            {
                var (dayStart, dayEnd) = PlannerActuals.DayBounds(day, window.Zone);
                if (dayStart >= end)
                    break;
                var overlap = Min(end, dayEnd) - Max(start, dayStart);
                if (overlap > TimeSpan.Zero)
                {
                    var key = (session.EmployeeId, day, session.TaskId);
                    spans[key] = spans.GetValueOrDefault(key) + overlap;
                }
                day = day.AddDays(1);
            }
        }

        var allRows = spans
            .Select(kv =>
            {
                identities.TryGetValue(kv.Key.EmployeeId, out var identity);
                tasks.TryGetValue(kv.Key.TaskId, out var task);
                var minutes = (int)Math.Round(kv.Value.TotalMinutes, MidpointRounding.AwayFromZero);
                return new
                {
                    DepartmentId = people.GetValueOrDefault(kv.Key.EmployeeId)?.DepartmentId,
                    ProjectId = task?.ProjectId,
                    Row = new TimesheetReportRow(
                        kv.Key.EmployeeId,
                        identity?.EmployeeNumber ?? string.Empty,
                        identity?.DisplayName ?? "Unknown",
                        identity?.Department,
                        kv.Key.Date,
                        task?.ProjectId is Guid projectId ? projectNames.GetValueOrDefault(projectId) : null,
                        task?.ShortId,
                        task?.Title ?? UnknownTask,
                        minutes,
                        Hours(minutes)),
                };
            })
            .Where(x => x.Row.Minutes > 0)
            .ToList();

        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new TimesheetReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var projectOptions = projectNames
            .Select(p => new TimesheetReportOption(p.Key, p.Value))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = allRows
            .Where(x => query.DepartmentId is null || x.DepartmentId == query.DepartmentId)
            .Where(x => query.ProjectId is null || x.ProjectId == query.ProjectId)
            .Select(x => x.Row)
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (r.Project?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || r.Task.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (r.TaskId?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(r => r.Date)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Project ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Task, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totalMinutes = rows.Sum(r => r.Minutes);
        var totals = new TimesheetReportTotals(
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Select(r => (r.TaskId, r.Task)).Distinct().Count(),
            totalMinutes,
            Hours(totalMinutes));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<TimesheetReportResponse>.Success(new TimesheetReportResponse(
            query.From, query.To, rows.Take(limit).ToList(), rows.Count, departments, projectOptions, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportTimesheetReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = TimesheetReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(
            new GetTimesheetReportQuery(query.From, query.To, query.DepartmentId, query.ProjectId, query.Search), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? TimesheetReportColumns.Csv(report.Value!, columns)
            : TimesheetReportColumns.Xlsx(report.Value!, columns));
    }

    private static TimesheetReportResponse Empty(GetTimesheetReportQuery query, DateTimeOffset now) =>
        new(query.From, query.To, [], 0, [], [], new TimesheetReportTotals(0, 0, 0, 0m), now);

    private static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);

    /// <summary>An unknown zone id reads in UTC instead of failing, like the Planner.</summary>
    private static TimeZoneInfo ZoneOf(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var info) ? info : TimeZoneInfo.Utc;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
