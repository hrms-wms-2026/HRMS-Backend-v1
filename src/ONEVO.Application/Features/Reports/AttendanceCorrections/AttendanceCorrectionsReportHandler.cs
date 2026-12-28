using System.Globalization;
using System.Text.Json;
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
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using UserEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.Reports.AttendanceCorrections;

/// <summary>
/// Attendance corrections report: every correction request of the people the viewer may see (attendance:read,
/// TimeTrackingRead coverage, themselves included: the timesheet's scope) whose work date is in the range, in the
/// viewer's legal entity. Reads through the approval inbox's query. Times are shown in the legal entity's timezone.
/// </summary>
public sealed class AttendanceCorrectionsReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    UserEmployees userEmployees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    IAttendanceCorrectionRepository corrections,
    ILegalEntityRepository legalEntities,
    IDateTimeProvider clock)
    : IRequestHandler<GetAttendanceCorrectionsReportQuery, Result<AttendanceCorrectionsReportResponse>>,
      IRequestHandler<ExportAttendanceCorrectionsReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;
    public const string UnknownPerson = "Unknown";

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<AttendanceCorrectionsReportResponse>> Handle(
        GetAttendanceCorrectionsReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<AttendanceCorrectionsReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<AttendanceCorrectionsReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<AttendanceCorrectionsReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var filters = (query.Statuses ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (filters.Any(s => !AttendanceCorrectionsFilters.All.Contains(s)))
            return Result<AttendanceCorrectionsReportResponse>.Failure(
                "Statuses must be pending, approved, rejected, cancelled or on_behalf.", 400);
        var statuses = filters.Where(s => s != AttendanceCorrectionsFilters.OnBehalf).ToHashSet();
        var onBehalfOnly = filters.Contains(AttendanceCorrectionsFilters.OnBehalf);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<AttendanceCorrectionsReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;
        var legalEntity = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        var local = legalEntity is null
            ? new LocalZone("UTC", TimeZoneInfo.Utc)
            : ToLocalZone(AttendanceScheduleResolver.LocalClock(legalEntity, now));

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                legalEntityId,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<AttendanceCorrectionsReportResponse>.Success(Empty(query, local.Timezone, now));

        var requests = await corrections.ListApprovalInboxAsync(
            tenantId, legalEntityId, covered, query.From, query.To, status: null, ct);
        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, legalEntityId, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);
        var userIds = requests.Select(r => r.RequestedById)
            .Concat(requests.Where(r => r.ReviewedById is not null).Select(r => r.ReviewedById!.Value))
            .Distinct().ToList();
        var userNames = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await userEmployees.GetByUserIdsAsync(tenantId, userIds, ct))
                .GroupBy(e => e.UserId)
                .ToDictionary(g => g.Key, g => $"{g.First().FirstName} {g.First().LastName}".Trim());

        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new AttendanceCorrectionsReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var search = query.Search?.Trim();
        var rows = requests
            .Where(r => query.DepartmentId is null || people.GetValueOrDefault(r.EmployeeId)?.DepartmentId == query.DepartmentId)
            .Select(r =>
            {
                var person = people.GetValueOrDefault(r.EmployeeId);
                var onBehalf = person is null || r.RequestedById != person.UserId;
                return ToRow(r, identities.GetValueOrDefault(r.EmployeeId), onBehalf, userNames, local.Zone, today);
            })
            .Where(r => statuses.Count == 0 || statuses.Contains(r.StatusKey))
            .Where(r => !onBehalfOnly || r.OnBehalf == "Yes")
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.Reason.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.WorkDate)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.SubmittedOn, StringComparer.Ordinal)
            .ToList();

        var paidMinutes = rows.Sum(r => r.PaidMinutesChange ?? 0);
        var totals = new AttendanceCorrectionsReportTotals(
            rows.Count,
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Count(r => r.StatusKey == AttendanceCorrection.StatusPending),
            rows.Count(r => r.StatusKey == AttendanceCorrection.StatusApproved),
            rows.Count(r => r.StatusKey == AttendanceCorrection.StatusRejected),
            rows.Count(r => r.StatusKey == AttendanceCorrection.StatusCancelled),
            paidMinutes,
            Hours(paidMinutes));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<AttendanceCorrectionsReportResponse>.Success(new AttendanceCorrectionsReportResponse(
            query.From, query.To, local.Timezone, rows.Take(limit).ToList(), rows.Count, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportAttendanceCorrectionsReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = AttendanceCorrectionsReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetAttendanceCorrectionsReportQuery(
            query.From, query.To, query.DepartmentId, query.Search, query.Statuses), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? AttendanceCorrectionsReportColumns.Csv(report.Value!, columns)
            : AttendanceCorrectionsReportColumns.Xlsx(report.Value!, columns));
    }

    private static AttendanceCorrectionsReportRow ToRow(
        AttendanceCorrection c,
        ONEVO.Application.Features.TimeAttendance.DTOs.Responses.AttendanceHistoryEmployee? identity,
        bool onBehalf,
        IReadOnlyDictionary<Guid, string> userNames,
        TimeZoneInfo zone,
        DateOnly today)
    {
        var isBreak = c.CorrectionType == AttendanceCorrection.TypeBreak;
        var approved = c.Status == AttendanceCorrection.StatusApproved;
        var changesIn = c.CorrectionType is AttendanceCorrection.TypeClockIn or AttendanceCorrection.TypeFullDay;
        var changesOut = c.CorrectionType is AttendanceCorrection.TypeClockOut or AttendanceCorrection.TypeFullDay;

        var originalBreaks = BreakMinutes(c.OriginalBreakJson) ?? 0;
        // What was applied: the approver's edit when there was one, else the request (as the workflow applies it).
        var appliedIn = changesIn ? c.ApprovedClockInAt ?? c.RequestedClockInAt : c.OriginalClockInAt;
        var appliedOut = changesOut ? c.ApprovedClockOutAt ?? c.RequestedClockOutAt : c.OriginalClockOutAt;
        var appliedBreaks = isBreak ? BreakMinutes(c.ApprovedBreakJson ?? c.RequestedBreakJson) ?? 0 : originalBreaks;
        int? paidChange = approved
            ? Worked(appliedIn, appliedOut, appliedBreaks) - Worked(c.OriginalClockInAt, c.OriginalClockOutAt, originalBreaks)
            : null;

        var autoApproved = approved && !c.ApprovalRequired;
        return new AttendanceCorrectionsReportRow(
            c.Id,
            c.EmployeeId,
            identity?.EmployeeNumber ?? string.Empty,
            identity?.DisplayName ?? UnknownPerson,
            identity?.Department,
            c.WorkDate,
            c.CorrectionType,
            TypeLabel(c.CorrectionType),
            Time(c.OriginalClockInAt, c.WorkDate, zone),
            Time(c.OriginalClockOutAt, c.WorkDate, zone),
            isBreak ? originalBreaks : null,
            changesIn ? Time(c.RequestedClockInAt, c.WorkDate, zone) : null,
            changesOut ? Time(c.RequestedClockOutAt, c.WorkDate, zone) : null,
            isBreak ? BreakMinutes(c.RequestedBreakJson) : null,
            approved && changesIn ? Time(appliedIn, c.WorkDate, zone) : null,
            approved && changesOut ? Time(appliedOut, c.WorkDate, zone) : null,
            approved && isBreak ? appliedBreaks : null,
            paidChange,
            paidChange is int minutes ? Hours(minutes) : null,
            c.Reason,
            c.Status,
            StatusLabel(c.Status),
            autoApproved ? "Yes" : "No",
            userNames.GetValueOrDefault(c.RequestedById) ?? UnknownPerson,
            onBehalf ? "Yes" : "No",
            Stamp(c.CreatedAt, zone),
            autoApproved || c.ReviewedById is null
                ? null
                : userNames.GetValueOrDefault(c.ReviewedById.Value) ?? UnknownPerson,
            autoApproved || c.ReviewedAt is null ? null : Stamp(c.ReviewedAt.Value, zone),
            c.ReviewComment,
            c.Status == AttendanceCorrection.StatusPending
                ? Math.Max(0, today.DayNumber - DateOnly.FromDateTime(c.CreatedAt.UtcDateTime).DayNumber)
                : null);
    }

    /// <summary>Worked minutes as the correction workflow counts them: (out − in) truncated, less breaks, never below 0;
    /// 0 when either end is missing.</summary>
    private static int Worked(DateTimeOffset? start, DateTimeOffset? end, int breakMinutes) =>
        start is DateTimeOffset s && end is DateTimeOffset e ? Math.Max(0, (int)(e - s).TotalMinutes - breakMinutes) : 0;

    private static int? BreakMinutes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            var breaks = JsonSerializer.Deserialize<AttendanceCorrectionBreak[]>(json) ?? [];
            return breaks.Sum(b => Math.Max(0, (int)(b.BreakEnd - b.BreakStart).TotalMinutes));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Local HH:mm, with +1d / -1d when the time falls on another day than the work date.</summary>
    private static string? Time(DateTimeOffset? at, DateOnly workDate, TimeZoneInfo zone)
    {
        if (at is not DateTimeOffset value)
            return null;
        var local = TimeZoneInfo.ConvertTime(value, zone);
        var dayOffset = DateOnly.FromDateTime(local.DateTime).DayNumber - workDate.DayNumber;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return dayOffset == 0 ? time : $"{time} ({(dayOffset > 0 ? "+" : "")}{dayOffset}d)";
    }

    private static string Stamp(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string TypeLabel(string type) => type switch
    {
        AttendanceCorrection.TypeClockIn => "Clock in",
        AttendanceCorrection.TypeClockOut => "Clock out",
        AttendanceCorrection.TypeBreak => "Breaks",
        AttendanceCorrection.TypeFullDay => "Full day",
        _ => type,
    };

    private static string StatusLabel(string status) => status switch
    {
        AttendanceCorrection.StatusPending => "Pending",
        AttendanceCorrection.StatusApproved => "Approved",
        AttendanceCorrection.StatusRejected => "Rejected",
        AttendanceCorrection.StatusCancelled => "Cancelled",
        _ => status,
    };

    private static decimal Hours(int minutes) => Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);

    private static AttendanceCorrectionsReportResponse Empty(
        GetAttendanceCorrectionsReportQuery query, string timezone, DateTimeOffset now) =>
        new(query.From, query.To, timezone, [], 0, [],
            new AttendanceCorrectionsReportTotals(0, 0, 0, 0, 0, 0, 0, 0m), now);

    private static LocalZone ToLocalZone(AttendanceLocalClock clock) => new(clock.Timezone, clock.TimeZone);

    private sealed record LocalZone(string Timezone, TimeZoneInfo Zone);
}
