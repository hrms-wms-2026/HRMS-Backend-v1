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
using ONEVO.Application.Features.TimeAttendance.Alerts;
using ONEVO.Application.Features.TimeAttendance.Inbox;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.TimeAttendance.Alerts;

namespace ONEVO.Application.Features.Reports.AttendanceAlerts;

/// <summary>
/// Attendance alerts report: every alert of the people the viewer may see (attendance:read, TimeTrackingRead coverage,
/// themselves included: the timesheet's scope, which is also who may open an alert from the Inbox as a reader) whose
/// work date is in the range, in the viewer's legal entity. Times are shown in the legal entity's timezone.
/// </summary>
public sealed class AttendanceAlertsReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    IAttendanceAlertReportReadRepository alerts,
    ILegalEntityRepository legalEntities,
    IDateTimeProvider clock)
    : IRequestHandler<GetAttendanceAlertsReportQuery, Result<AttendanceAlertsReportResponse>>,
      IRequestHandler<ExportAttendanceAlertsReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;
    public const string UnknownPerson = "Unknown";

    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    public async Task<Result<AttendanceAlertsReportResponse>> Handle(GetAttendanceAlertsReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(AttendanceReadPermission))
            return Result<AttendanceAlertsReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<AttendanceAlertsReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<AttendanceAlertsReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var filters = (query.States ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (filters.Any(s => !AttendanceAlertsFilters.All.Contains(s)))
            return Result<AttendanceAlertsReportResponse>.Failure(
                "States must be open, excused, confirmed, converted_to_leave or with_deduction.", 400);
        var states = filters.Where(s => s != AttendanceAlertsFilters.WithDeduction).ToHashSet();
        var deductionsOnly = filters.Contains(AttendanceAlertsFilters.WithDeduction);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<AttendanceAlertsReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;
        var legalEntity = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        var (timezone, zone) = legalEntity is null
            ? ("UTC", TimeZoneInfo.Utc)
            : ZoneOf(AttendanceScheduleResolver.LocalClock(legalEntity, now));

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                legalEntityId,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<AttendanceAlertsReportResponse>.Success(Empty(query, timezone, now));

        var items = await alerts.ListAsync(tenantId, legalEntityId, covered, query.From, query.To, ct);
        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, legalEntityId, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);

        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new AttendanceAlertsReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var search = query.Search?.Trim();
        var rows = items
            .Where(a => query.DepartmentId is null || people.GetValueOrDefault(a.EmployeeId)?.DepartmentId == query.DepartmentId)
            .Select(a => ToRow(a, identities.GetValueOrDefault(a.EmployeeId), zone, today))
            .Where(r => states.Count == 0 || states.Contains(r.StateKey))
            .Where(r => !deductionsOnly || r.DeductedHours is not null)
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.Issue.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (r.Detail?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(r => r.WorkDate)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Issue, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totals = new AttendanceAlertsReportTotals(
            rows.Count,
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Count(r => r.StateKey == AttendanceAlertsFilters.Open),
            rows.Count(r => r.StateKey == AttendanceAlertsFilters.Excused),
            rows.Count(r => r.StateKey == AttendanceAlertsFilters.Confirmed),
            rows.Count(r => r.StateKey == AttendanceAlertsFilters.ConvertedToLeave),
            rows.Sum(r => r.DeductedHours ?? 0m),
            rows.Count(r => r.StateKey == AttendanceAlertsFilters.TimeOffReturned),
            rows.Count(r => r.StateKey == AttendanceAlertsFilters.TimeOffKept));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<AttendanceAlertsReportResponse>.Success(new AttendanceAlertsReportResponse(
            query.From, query.To, timezone, rows.Take(limit).ToList(), rows.Count, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportAttendanceAlertsReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = AttendanceAlertsReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetAttendanceAlertsReportQuery(
            query.From, query.To, query.DepartmentId, query.Search, query.States), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? AttendanceAlertsReportColumns.Csv(report.Value!, columns)
            : AttendanceAlertsReportColumns.Xlsx(report.Value!, columns));
    }

    private static AttendanceAlertsReportRow ToRow(
        AttendanceAlertReportItem a,
        ONEVO.Application.Features.TimeAttendance.DTOs.Responses.AttendanceHistoryEmployee? identity,
        TimeZoneInfo zone,
        DateOnly today)
    {
        var open = a.Status == AttendanceAlertStatuses.Open;
        // The Inbox shows a resolved alert without an outcome as confirmed.
        var stateKey = open ? AttendanceAlertsFilters.Open : a.Outcome ?? AttendanceAlertOutcomes.Confirmed;
        // A refunded deduction is shown, but no longer counts as leave taken off.
        var charged = a.DeductionHours is decimal hours && a.DeductionStatus != AttendanceAlertDeductionStatuses.Refunded
            ? hours
            : (decimal?)null;

        return new AttendanceAlertsReportRow(
            a.Id,
            a.EmployeeId,
            identity?.EmployeeNumber ?? string.Empty,
            identity?.DisplayName ?? UnknownPerson,
            identity?.Department,
            a.WorkDate,
            a.SignalKey,
            AttendanceAlertInbox.SignalLabel(a.SignalKey),
            Title(a.DetailsJson),
            stateKey,
            StateLabel(stateKey),
            open ? null : a.ResolvedBy,
            open || a.ResolvedAt is null ? null : Stamp(a.ResolvedAt.Value, zone),
            a.Note,
            charged,
            a.DeductionStatus is null ? null : DeductionLabel(a.DeductionStatus),
            a.DeductionHours is null ? null : a.DeductionLeaveType,
            Stamp(a.DetectedAt, zone),
            open ? Math.Max(0, today.DayNumber - DateOnly.FromDateTime(a.DetectedAt.UtcDateTime).DayNumber) : null);
    }

    /// <summary>The "title" the materializer stores (for example the meeting worked off schedule), if any.</summary>
    private static string? Title(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("title", out var title)
                && title.ValueKind == JsonValueKind.String
                ? title.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string StateLabel(string state) => state switch
    {
        AttendanceAlertsFilters.Open => "Open",
        AttendanceAlertsFilters.Excused => "Excused",
        AttendanceAlertsFilters.Confirmed => "Confirmed",
        AttendanceAlertsFilters.ConvertedToLeave => "Converted to time off",
        AttendanceAlertsFilters.TimeOffReturned => "Time off given back",
        AttendanceAlertsFilters.TimeOffKept => "Kept as time off",
        _ => state,
    };

    private static string DeductionLabel(string status) => status switch
    {
        AttendanceAlertDeductionStatuses.Pending => "Pending",
        AttendanceAlertDeductionStatuses.Charged => "Charged",
        AttendanceAlertDeductionStatuses.Refunded => "Refunded",
        _ => status,
    };

    private static string Stamp(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static (string Timezone, TimeZoneInfo Zone) ZoneOf(AttendanceLocalClock clock) => (clock.Timezone, clock.TimeZone);

    private static AttendanceAlertsReportResponse Empty(GetAttendanceAlertsReportQuery query, string timezone, DateTimeOffset now) =>
        new(query.From, query.To, timezone, [], 0, [], new AttendanceAlertsReportTotals(0, 0, 0, 0, 0, 0, 0m), now);
}
