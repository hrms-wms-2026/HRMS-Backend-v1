using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.TimeAttendance.Team.Services;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>
/// Overtime &amp; short hours. Same scope and day classification as the attendance summary and daily register
/// (attendance:read TimeTrackingRead coverage including the viewer; ITeamAttendancePeriodReader buckets), with the
/// minutes from the stored daily records. The required time is recomputed from the record's scheduled start and end
/// less the break allowance (AttendanceScheduleResolver.RequiredWorkMinutes), because records written before that
/// rule stored the full shift, break included, while worked time never includes breaks.
/// </summary>
public sealed class OvertimeReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    ITeamAttendancePeriodReader reader,
    IAttendanceReadRepository attendance,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleProvider workSchedules,
    IDateTimeProvider clock)
    : IRequestHandler<GetOvertimeReportQuery, Result<OvertimeReportResponse>>,
      IRequestHandler<ExportOvertimeReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = AttendanceSummaryReportHandler.MaxRangeDays;

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    private static readonly OvertimeReportTotals EmptyTotals = new(0, 0m, 0m, 0m, 0m, 0m, 0, 0, 0m, 0, 0, 0);

    public async Task<Result<OvertimeReportResponse>> Handle(GetOvertimeReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<OvertimeReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<OvertimeReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<OvertimeReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var hours = (query.Hours ?? []).Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => h.Trim().ToLowerInvariant()).ToHashSet();
        if (hours.Any(h => !OvertimeReportHours.All.Contains(h)))
            return Result<OvertimeReportResponse>.Failure("One or more hour filters are not part of this report.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<OvertimeReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                legalEntityId,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<OvertimeReportResponse>.Success(new OvertimeReportResponse(
                query.From, query.To, [], [], EmptyTotals, now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, legalEntityId, covered, ct);
        var days = await reader.LoadAsync(tenantId, covered, query.From, query.To, ct);
        var records = (await attendance.ListRecordsForEmployeesAsync(tenantId, covered, query.From, query.To, ct))
            .GroupBy(r => (r.EmployeeId, r.Date))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.UpdatedAt).First());
        var legalEntity = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        var schedules = await workSchedules.LoadAsync(tenantId, covered, query.To, ct);

        var departments = days
            .Where(d => d.DepartmentId is not null && identities.GetValueOrDefault(d.EmployeeId)?.Department is not null)
            .GroupBy(d => d.DepartmentId!.Value)
            .Select(g => new AttendanceSummaryReportDepartment(g.Key, identities[g.First().EmployeeId].Department!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var search = query.Search?.Trim();
        var rows = new List<OvertimeReportRow>();
        foreach (var person in days.Where(d => query.DepartmentId is null || d.DepartmentId == query.DepartmentId))
        {
            var identity = identities.GetValueOrDefault(person.EmployeeId);
            var number = identity?.EmployeeNumber ?? string.Empty;
            var name = identity?.DisplayName ?? "Unknown";
            if (!string.IsNullOrEmpty(search)
                && !name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !number.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            var tally = new Tally();
            for (var date = query.From; date <= query.To; date = date.AddDays(1))
            {
                var bucket = person.BucketByDate.GetValueOrDefault(date, TeamAttendanceBuckets.Off);
                var record = records.GetValueOrDefault((person.EmployeeId, date));
                var breakAllowance = schedules.For(person.EmployeeId, legalEntity, date).BreakMinutes;
                tally.Add(bucket, record, breakAllowance, date, today);
            }

            var row = tally.ToRow(person.EmployeeId, number, name, identity?.Department);
            if (hours.Count > 0
                && !(hours.Contains(OvertimeReportHours.Overtime) && row.OvertimeHours > 0)
                && !(hours.Contains(OvertimeReportHours.Short) && row.ShortHours > 0))
                continue;
            rows.Add(row);
        }

        rows = rows
            .OrderBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Result<OvertimeReportResponse>.Success(new OvertimeReportResponse(
            query.From, query.To, rows, departments, Totals(rows), now));
    }

    public async Task<Result<ReportFile>> Handle(ExportOvertimeReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = OvertimeReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetOvertimeReportQuery(
            query.From, query.To, query.DepartmentId, query.Search, query.Hours), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? OvertimeReportColumns.Csv(report.Value!, columns)
            : OvertimeReportColumns.Xlsx(report.Value!, columns));
    }

    /// <summary>
    /// The time to work on the record's day: its scheduled start to end less the break allowance, the rule the
    /// schedule resolver uses now. Falls back to the stored minutes when the record has no usable schedule times.
    /// </summary>
    internal static int RequiredMinutes(AttendanceRecord record, int? breakAllowance)
    {
        if (record.ScheduledStart is { } start && record.ScheduledEnd is { } end && end > start)
            return AttendanceScheduleResolver.RequiredWorkMinutes(start, end, breakAllowance);
        return Math.Max(0, record.RequiredWorkMinutes ?? 0);
    }

    private static OvertimeReportTotals Totals(IReadOnlyList<OvertimeReportRow> rows) => new(
        rows.Count,
        rows.Sum(r => r.RequiredHours),
        rows.Sum(r => r.WorkedHours),
        rows.Sum(r => r.OvertimeHours),
        rows.Sum(r => r.ShortHours),
        rows.Sum(r => r.NetHours),
        rows.Sum(r => r.OvertimeDays),
        rows.Sum(r => r.ShortDays),
        rows.Sum(r => r.DaysOffWorkedHours),
        rows.Sum(r => r.AbsentDays),
        rows.Sum(r => r.LeaveDays),
        rows.Sum(r => r.MissingClockOutDays));

    /// <summary>One person's running minutes and day counts.</summary>
    private sealed class Tally
    {
        private int _required;
        private int _worked;
        private int _overtime;
        private int _short;
        private int _daysOff;
        private int _overtimeDays;
        private int _shortDays;
        private int _absentDays;
        private int _leaveDays;
        private int _missingClockOutDays;

        public void Add(string bucket, AttendanceRecord? record, int? breakAllowance, DateOnly date, DateOnly today)
        {
            switch (bucket)
            {
                case TeamAttendanceBuckets.Pending:
                    return;
                case TeamAttendanceBuckets.Leave:
                    _leaveDays++;
                    return;
                case TeamAttendanceBuckets.Absent:
                    _absentDays++;
                    return;
            }

            var attended = bucket is TeamAttendanceBuckets.Present or TeamAttendanceBuckets.Late;
            if (!attended && (record is null || record.ActualStart is null))
                return; // a day off with no work

            if (record is null || !IsClosed(record))
            {
                // Today's open day is not finished yet; an older one lost its clock-out, so its hours are unknown.
                if (date < today)
                    _missingClockOutDays++;
                return;
            }

            var worked = Math.Max(0, record.WorkedMinutes);
            var dayOff = !attended || record.IsHoliday || !record.ExpectedWorkingDay;
            if (dayOff)
            {
                if (worked == 0)
                    return;
                _worked += worked;
                _overtime += worked;
                _daysOff += worked;
                _overtimeDays++;
                return;
            }

            var required = RequiredMinutes(record, breakAllowance);
            _required += required;
            _worked += worked;
            if (worked > required)
            {
                _overtime += worked - required;
                _overtimeDays++;
            }
            else if (worked < required)
            {
                _short += required - worked;
                _shortDays++;
            }
        }

        public OvertimeReportRow ToRow(Guid employeeId, string number, string name, string? department) => new(
            employeeId,
            number,
            name,
            department,
            Hours(_required),
            Hours(_worked),
            Hours(_overtime),
            Hours(_short),
            Hours(_worked - _required),
            _overtimeDays,
            _shortDays,
            Hours(_daysOff),
            _absentDays,
            _leaveDays,
            _missingClockOutDays);

        private static bool IsClosed(AttendanceRecord record) =>
            record.ActualStart is not null
            && record.ActualEnd is not null
            && record.Status is not (AttendanceRecord.StatusActive or AttendanceRecord.StatusOnBreak
                or AttendanceRecord.StatusMissingClockOut);

        private static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);
    }
}
