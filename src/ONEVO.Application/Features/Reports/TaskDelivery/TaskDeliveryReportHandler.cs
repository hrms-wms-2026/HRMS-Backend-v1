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
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;

namespace ONEVO.Application.Features.Reports.TaskDelivery;

/// <summary>
/// Task delivery report. Same gate and scope as the timesheet and project hours (attendance:read, TimeTrackingRead
/// coverage, the viewer included). Each task counts for its current assignee (a task has at most one). Days are the
/// assignee's own: a task is completed in the range when its completion time falls in their From..To, on time when
/// that local day is on or before the due date, and overdue when it is still open and the due date is before their
/// today.
/// </summary>
public sealed class TaskDeliveryReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    ITeamTimeReadRepository teamTime,
    ITaskDeliveryReadRepository tasks,
    IDateTimeProvider clock)
    : IRequestHandler<GetTaskDeliveryReportQuery, Result<TaskDeliveryReportResponse>>,
      IRequestHandler<ExportTaskDeliveryReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<TaskDeliveryReportResponse>> Handle(GetTaskDeliveryReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<TaskDeliveryReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<TaskDeliveryReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<TaskDeliveryReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var show = (query.Show ?? []).Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0).ToHashSet();
        if (show.Any(s => !TaskDeliveryShow.All.Contains(s)))
            return Result<TaskDeliveryReportResponse>.Failure("Show must be overdue or late.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<TaskDeliveryReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<TaskDeliveryReportResponse>.Success(Empty(query, now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, actor.LegalEntityId.Value, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);
        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new TaskDeliveryReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var counted = covered
            .Where(id => identities.ContainsKey(id))
            .Where(id => query.DepartmentId is null || people.GetValueOrDefault(id)?.DepartmentId == query.DepartmentId)
            .ToList();
        if (counted.Count == 0)
            return Result<TaskDeliveryReportResponse>.Success(Empty(query, now) with { Departments = departments });

        var zoneIds = await teamTime.GetTimezonesAsync(tenantId, counted, ct);
        var zones = counted.ToDictionary(id => id, id => ZoneOf(zoneIds.GetValueOrDefault(id)));
        var windows = counted.ToDictionary(id => id, id =>
            (Start: PlannerActuals.DayBounds(query.From, zones[id]).Start, End: PlannerActuals.DayBounds(query.To, zones[id]).End));

        var assigned = await tasks.ListAssignedTasksAsync(
            tenantId, counted, windows.Values.Min(w => w.Start), windows.Values.Max(w => w.End), ct);
        var projects = assigned
            .GroupBy(t => t.ProjectId)
            .Select(g => new TaskDeliveryReportOption(g.Key, g.First().Project))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var byAssignee = assigned
            .Where(t => query.ProjectId is null || t.ProjectId == query.ProjectId)
            .GroupBy(t => t.AssigneeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var search = query.Search?.Trim();
        var rows = new List<TaskDeliveryReportRow>();
        var totalDaysLate = 0;
        foreach (var id in counted)
        {
            var who = identities[id];
            if (!string.IsNullOrEmpty(search)
                && !who.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !who.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            var (row, daysLate) = BuildRow(who.EmployeeId, who.EmployeeNumber, who.DisplayName, who.Department,
                byAssignee.GetValueOrDefault(id) ?? [], zones[id], windows[id], now);
            if (show.Count > 0
                && !(show.Contains(TaskDeliveryShow.Overdue) && row.OverdueNow > 0)
                && !(show.Contains(TaskDeliveryShow.Late) && row.Late > 0))
                continue;
            rows.Add(row);
            totalDaysLate += daysLate;
        }

        rows = rows
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var onTime = rows.Sum(r => r.OnTime);
        var late = rows.Sum(r => r.Late);
        var totals = new TaskDeliveryReportTotals(
            rows.Count,
            rows.Sum(r => r.Completed),
            onTime,
            late,
            rows.Sum(r => r.NoDueDate),
            Percent(onTime, late),
            late > 0 ? Math.Round((decimal)totalDaysLate / late, 1, MidpointRounding.AwayFromZero) : null,
            rows.Sum(r => r.OpenTasks),
            rows.Sum(r => r.OverdueNow),
            rows.Sum(r => r.StoryPoints));

        return Result<TaskDeliveryReportResponse>.Success(new TaskDeliveryReportResponse(
            query.From, query.To, rows, departments, projects, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportTaskDeliveryReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = TaskDeliveryReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetTaskDeliveryReportQuery(
            query.From, query.To, query.DepartmentId, query.ProjectId, query.Search, query.Show), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? TaskDeliveryReportColumns.Csv(report.Value!, columns)
            : TaskDeliveryReportColumns.Xlsx(report.Value!, columns));
    }

    /// <summary>The row, and the total days late behind its average (for the report-wide average).</summary>
    private static (TaskDeliveryReportRow Row, int DaysLate) BuildRow(
        Guid employeeId, string employeeNumber, string name, string? department,
        IReadOnlyList<TaskDeliveryItem> items, TimeZoneInfo zone,
        (DateTimeOffset Start, DateTimeOffset End) window, DateTimeOffset now)
    {
        var today = LocalDay(now, zone);
        int completed = 0, onTime = 0, late = 0, noDueDate = 0, open = 0, overdue = 0, points = 0, daysLate = 0;
        foreach (var task in items)
        {
            if (!task.IsComplete)
            {
                open++;
                if (task.DueDate is { } due && due < today)
                    overdue++;
                continue;
            }

            if (task.CompletedAt is not { } done || done < window.Start || done > window.End)
                continue;
            completed++;
            points += task.StoryPoints ?? 0;
            if (task.DueDate is not { } dueDate)
            {
                noDueDate++;
                continue;
            }

            var finished = LocalDay(done, zone);
            if (finished <= dueDate)
            {
                onTime++;
            }
            else
            {
                late++;
                daysLate += finished.DayNumber - dueDate.DayNumber;
            }
        }

        return (new TaskDeliveryReportRow(
            employeeId, employeeNumber, name, department,
            completed, onTime, late, noDueDate,
            Percent(onTime, late),
            late > 0 ? Math.Round((decimal)daysLate / late, 1, MidpointRounding.AwayFromZero) : null,
            open, overdue, points), daysLate);
    }

    private static decimal? Percent(int onTime, int late) =>
        onTime + late > 0 ? Math.Round(onTime * 100m / (onTime + late), 1, MidpointRounding.AwayFromZero) : null;

    private static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static TaskDeliveryReportResponse Empty(GetTaskDeliveryReportQuery query, DateTimeOffset now) =>
        new(query.From, query.To, [], [], [], new TaskDeliveryReportTotals(0, 0, 0, 0, 0, null, null, 0, 0, 0), now);

    /// <summary>An unknown zone id reads in UTC instead of failing, like the Planner.</summary>
    private static TimeZoneInfo ZoneOf(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var info) ? info : TimeZoneInfo.Utc;
}
