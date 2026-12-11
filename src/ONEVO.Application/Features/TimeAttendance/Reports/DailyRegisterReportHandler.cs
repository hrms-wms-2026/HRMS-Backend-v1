using System.Globalization;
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
using ONEVO.Application.Features.TimeAttendance.Team.Services;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>
/// Daily attendance register. Same scope and day classification as the attendance summary (attendance:read
/// TimeTrackingRead coverage including the viewer; ITeamAttendancePeriodReader), so a summary row's absent count
/// equals the register's Absent rows for that person. Times and minutes come from the stored daily records.
/// </summary>
public sealed class DailyRegisterReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    ITeamAttendancePeriodReader reader,
    IAttendanceReadRepository attendance,
    IDateTimeProvider clock)
    : IRequestHandler<GetDailyRegisterReportQuery, Result<DailyRegisterReportResponse>>,
      IRequestHandler<ExportDailyRegisterReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = AttendanceSummaryReportHandler.MaxRangeDays;
    public const int MaxPreviewRows = 500;

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<DailyRegisterReportResponse>> Handle(GetDailyRegisterReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<DailyRegisterReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<DailyRegisterReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<DailyRegisterReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var statuses = (query.Statuses ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (statuses.Any(s => !DailyRegisterStatuses.All.Contains(s)))
            return Result<DailyRegisterReportResponse>.Failure("One or more statuses are not part of this report.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<DailyRegisterReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<DailyRegisterReportResponse>.Success(new DailyRegisterReportResponse(
                query.From, query.To, [], 0, [], new DailyRegisterReportTotals(0, 0, 0m, 0, 0), now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, actor.LegalEntityId.Value, covered, ct);
        var days = await reader.LoadAsync(tenantId, covered, query.From, query.To, ct);
        var records = (await attendance.ListRecordsForEmployeesAsync(tenantId, covered, query.From, query.To, ct))
            .GroupBy(r => (r.EmployeeId, r.Date))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.UpdatedAt).First());

        var departments = days
            .Where(d => d.DepartmentId is not null && identities.GetValueOrDefault(d.EmployeeId)?.Department is not null)
            .GroupBy(d => d.DepartmentId!.Value)
            .Select(g => new AttendanceSummaryReportDepartment(g.Key, identities[g.First().EmployeeId].Department!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var includeOff = query.IncludeDaysOff || statuses.Contains(DailyRegisterStatuses.Off);
        var search = query.Search?.Trim();
        var rows = new List<DailyRegisterReportRow>();
        foreach (var person in days.Where(d => query.DepartmentId is null || d.DepartmentId == query.DepartmentId))
        {
            var identity = identities.GetValueOrDefault(person.EmployeeId);
            var number = identity?.EmployeeNumber ?? string.Empty;
            var name = identity?.DisplayName ?? "Unknown";
            if (!string.IsNullOrEmpty(search)
                && !name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !number.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            for (var date = query.From; date <= query.To; date = date.AddDays(1))
            {
                var status = person.BucketByDate.GetValueOrDefault(date, TeamAttendanceBuckets.Off);
                if (status == DailyRegisterStatuses.Off && !includeOff)
                    continue;
                if (statuses.Count > 0 && !statuses.Contains(status))
                    continue;
                rows.Add(BuildRow(person.EmployeeId, number, name, identity?.Department, date, status,
                    records.GetValueOrDefault((person.EmployeeId, date))));
            }
        }

        rows = rows
            .OrderBy(r => r.Date)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totals = new DailyRegisterReportTotals(
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Count,
            rows.Sum(r => r.WorkedHours ?? 0m),
            rows.Sum(r => r.LateMinutes ?? 0),
            rows.Sum(r => r.LeftEarlyMinutes ?? 0));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<DailyRegisterReportResponse>.Success(new DailyRegisterReportResponse(
            query.From, query.To, rows.Take(limit).ToList(), rows.Count, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportDailyRegisterReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = DailyRegisterReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetDailyRegisterReportQuery(
            query.From, query.To, query.DepartmentId, query.Search, query.Statuses, query.IncludeDaysOff), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? DailyRegisterReportColumns.Csv(report.Value!, columns)
            : DailyRegisterReportColumns.Xlsx(report.Value!, columns));
    }

    private static DailyRegisterReportRow BuildRow(
        Guid employeeId, string number, string name, string? department, DateOnly date, string status,
        AttendanceRecord? record)
    {
        var zone = ZoneOf(record?.ScheduleTimezone);
        var clockIn = record?.ActualStart is { } start ? TimeZoneInfo.ConvertTime(start, zone) : (DateTimeOffset?)null;
        var clockOut = record?.ActualEnd is { } end ? TimeZoneInfo.ConvertTime(end, zone) : (DateTimeOffset?)null;
        var attended = status is DailyRegisterStatuses.Present or DailyRegisterStatuses.Late;

        int? leftEarly = null;
        if (attended && record?.ScheduledEnd is { } scheduledEnd && clockOut is { } localOut
            && DateOnly.FromDateTime(localOut.DateTime) == date)
        {
            var minutes = (int)Math.Round((scheduledEnd.ToTimeSpan() - localOut.TimeOfDay).TotalMinutes);
            leftEarly = minutes > 0 ? minutes : null;
        }

        var dayType = record?.IsHoliday == true
            ? string.IsNullOrWhiteSpace(record.HolidayName) ? "Holiday" : $"Holiday: {record.HolidayName}"
            : status == DailyRegisterStatuses.Off ? "Day off" : "Working day";
        var worked = record is not null && (record.WorkedMinutes > 0 || record.ActualStart is not null)
            ? Math.Round(record.WorkedMinutes / 60m, 2, MidpointRounding.AwayFromZero)
            : (decimal?)null;

        return new DailyRegisterReportRow(
            employeeId,
            number,
            name,
            department,
            date,
            dayType,
            status,
            DailyRegisterStatuses.Label(status),
            Time(record?.ScheduledStart),
            Time(record?.ScheduledEnd),
            clockIn?.ToString("HH:mm", CultureInfo.InvariantCulture),
            clockOut?.ToString("HH:mm", CultureInfo.InvariantCulture),
            worked,
            record?.BreakMinutes > 0 ? record.BreakMinutes : null,
            record?.LateMinutes > 0 ? record.LateMinutes : null,
            leftEarly,
            string.IsNullOrWhiteSpace(record?.ExpectedWorkModeName) ? null : record.ExpectedWorkModeName,
            SourceLabel(record?.AttendanceSource));
    }

    private static string? Time(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"web" → "Web", "desktop_agent" → "Desktop agent".</summary>
    private static string? SourceLabel(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return null;
        var words = source.Trim().Replace('_', ' ').Replace('-', ' ');
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>The record's schedule timezone; UTC when it has none or it is unknown here.</summary>
    private static TimeZoneInfo ZoneOf(string? id) =>
        id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var info) ? info : TimeZoneInfo.Utc;
}
