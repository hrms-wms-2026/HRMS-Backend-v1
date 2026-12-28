using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Team.Services;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>
/// Attendance summary report. Scope is the viewer's attendance:read TimeTrackingRead coverage including themselves
/// (a report, unlike the My Team widget, lists the whole visible company). Days are classified by the same
/// ITeamAttendancePeriodReader as the Team attendance widget, so excused days, holidays, schedules and leave
/// visibility follow the exact same rules.
/// </summary>
public sealed class AttendanceSummaryReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    ITeamAttendancePeriodReader reader,
    IAttendanceReadRepository attendance,
    IDateTimeProvider clock)
    : IRequestHandler<GetAttendanceSummaryReportQuery, Result<AttendanceSummaryReportResponse>>,
      IRequestHandler<ExportAttendanceSummaryReportQuery, Result<ReportFile>>
{
    /// <summary>A quarter and a bit: long enough for any month or quarter, short enough to load in one pass.</summary>
    public const int MaxRangeDays = 92;

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<AttendanceSummaryReportResponse>> Handle(GetAttendanceSummaryReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<AttendanceSummaryReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<AttendanceSummaryReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<AttendanceSummaryReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var actor = await employees.GetDefaultForUserAsync(currentUser.TenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<AttendanceSummaryReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();

        var identities = covered.Count == 0
            ? new Dictionary<Guid, AttendanceHistoryEmployee>()
            : await attendance.ListEmployeeIdentitiesAsync(currentUser.TenantId, actor.LegalEntityId.Value, covered, ct);
        var days = covered.Count == 0
            ? []
            : await reader.LoadAsync(currentUser.TenantId, covered, query.From, query.To, ct);

        var departments = days
            .Where(d => d.DepartmentId is not null && identities.GetValueOrDefault(d.EmployeeId)?.Department is not null)
            .GroupBy(d => d.DepartmentId!.Value)
            .Select(g => new AttendanceSummaryReportDepartment(g.Key, identities[g.First().EmployeeId].Department!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = days
            .Where(d => query.DepartmentId is null || d.DepartmentId == query.DepartmentId)
            .Select(d => BuildRow(d, identities.GetValueOrDefault(d.EmployeeId), query.From, query.To))
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var present = rows.Sum(r => r.PresentDays);
        var absent = rows.Sum(r => r.AbsentDays);
        var totals = new AttendanceSummaryReportTotals(
            rows.Count,
            rows.Sum(r => r.WorkingDays),
            present,
            rows.Sum(r => r.LateDays),
            absent,
            rows.Sum(r => r.LeaveDays),
            TeamAttendanceMath.Rate(present, present + absent));

        return Result<AttendanceSummaryReportResponse>.Success(
            new AttendanceSummaryReportResponse(query.From, query.To, rows, departments, totals, clock.UtcNow));
    }

    public async Task<Result<ReportFile>> Handle(ExportAttendanceSummaryReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = AttendanceSummaryReportFileBuilder.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetAttendanceSummaryReportQuery(query.From, query.To, query.DepartmentId, query.Search), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? AttendanceSummaryReportFileBuilder.Csv(report.Value!, columns)
            : AttendanceSummaryReportFileBuilder.Xlsx(report.Value!, columns));
    }

    private static AttendanceSummaryReportRow BuildRow(
        TeamAttendanceEmployeeDays days, AttendanceHistoryEmployee? identity, DateOnly from, DateOnly to)
    {
        int present = 0, late = 0, absent = 0, leave = 0, pending = 0, notRequired = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            switch (days.BucketByDate.GetValueOrDefault(d, TeamAttendanceBuckets.Off))
            {
                case TeamAttendanceBuckets.Present: present++; break;
                case TeamAttendanceBuckets.Late: late++; break;
                case TeamAttendanceBuckets.Absent: absent++; break;
                case TeamAttendanceBuckets.Leave: leave++; break;
                case TeamAttendanceBuckets.Pending: pending++; break;
                case TeamAttendanceBuckets.NotRequired: notRequired++; break;
            }
        }

        var attended = present + late;
        return new AttendanceSummaryReportRow(
            days.EmployeeId,
            identity?.EmployeeNumber ?? string.Empty,
            identity?.DisplayName ?? "Unknown",
            identity?.Department,
            identity?.Position,
            attended + absent + leave + pending,
            attended,
            late,
            absent,
            leave,
            pending,
            TeamAttendanceMath.Rate(attended, attended + absent),
            notRequired);
    }
}
