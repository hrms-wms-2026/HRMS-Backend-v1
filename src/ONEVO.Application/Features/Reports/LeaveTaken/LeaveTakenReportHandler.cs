using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Reports.LeaveTaken;

/// <summary>
/// Leave taken report: every leave request of the employees the viewer may see (leave:read, visibility coverage
/// including themselves, the same "people you may see" rule as the other reports) that overlaps the range. Days and
/// hours come from the requests' active day allocations, so partial cancels and date edits are already applied.
/// </summary>
public sealed class LeaveTakenReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    ILeaveRequestReadRepository leave,
    IDateTimeProvider clock)
    : IRequestHandler<GetLeaveTakenReportQuery, Result<LeaveTakenReportResponse>>,
      IRequestHandler<ExportLeaveTakenReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;

    private const string LeaveReadPermission = PermissionCatalog.Leave.Read;

    public async Task<Result<LeaveTakenReportResponse>> Handle(GetLeaveTakenReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(LeaveReadPermission))
            return Result<LeaveTakenReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<LeaveTakenReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<LeaveTakenReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var statuses = (query.Statuses ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (statuses.Any(s => !LeaveTakenStatuses.All.Contains(s)))
            return Result<LeaveTakenReportResponse>.Failure("One or more statuses are not part of this report.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<LeaveTakenReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                LeaveReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.EmployeeListRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<LeaveTakenReportResponse>.Success(new LeaveTakenReportResponse(
                query.From, query.To, [], 0, [], [], new LeaveTakenReportTotals(0, 0, 0, 0m, 0m), now));

        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, actor.LegalEntityId.Value, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);
        var requests = await leave.ListForReportAsync(tenantId, covered, query.From, query.To, ct);

        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new LeaveTakenReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var leaveTypes = requests
            .GroupBy(r => r.Request.LeaveTypeId)
            .Select(g => new LeaveTakenReportOption(g.Key, g.First().LeaveTypeName))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = requests
            .Where(r => query.DepartmentId is null || people.GetValueOrDefault(r.Request.EmployeeId)?.DepartmentId == query.DepartmentId)
            .Where(r => query.LeaveTypeId is null || r.Request.LeaveTypeId == query.LeaveTypeId)
            .Select(r => BuildRow(r, identities.GetValueOrDefault(r.Request.EmployeeId)?.EmployeeNumber,
                identities.GetValueOrDefault(r.Request.EmployeeId)?.DisplayName,
                identities.GetValueOrDefault(r.Request.EmployeeId)?.Department, query.From, query.To))
            .Where(r => statuses.Count == 0 || statuses.Contains(r.StatusKey))
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.LeaveType.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.StartDate)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totals = new LeaveTakenReportTotals(
            rows.Count,
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Sum(r => r.DaysInRange ?? 0),
            rows.Sum(r => r.PaidHoursInRange ?? 0m),
            rows.Sum(r => r.UnpaidHoursInRange ?? 0m));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<LeaveTakenReportResponse>.Success(new LeaveTakenReportResponse(
            query.From, query.To, rows.Take(limit).ToList(), rows.Count, departments, leaveTypes, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportLeaveTakenReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = LeaveTakenReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetLeaveTakenReportQuery(
            query.From, query.To, query.DepartmentId, query.LeaveTypeId, query.Search, query.Statuses), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? LeaveTakenReportColumns.Csv(report.Value!, columns)
            : LeaveTakenReportColumns.Xlsx(report.Value!, columns));
    }

    /// <summary>The report status: a cancelled request with a partial cancel date keeps its earlier days.</summary>
    public static string StatusKeyOf(LeaveRequest request) =>
        request.Status == LeaveRequestStatuses.Cancelled && request.PartialCancelEffectiveDate is not null
            ? LeaveTakenStatuses.PartlyCancelled
            : request.Status;

    private static LeaveTakenReportRow BuildRow(
        LeaveReportRequestRow source, string? number, string? name, string? department, DateOnly from, DateOnly to)
    {
        var request = source.Request;
        var statusKey = StatusKeyOf(request);
        var active = source.Allocations
            .Where(a => a.Status == LeaveRequestDayAllocationStatuses.Active)
            .ToList();
        var hasAllocations = source.Allocations.Count > 0;
        var inRange = active.Where(a => a.LeaveDate >= from && a.LeaveDate <= to).ToList();

        // Dates as booked now; a fully cancelled request keeps the dates it was booked for.
        var dated = active.Count > 0 ? active : source.Allocations.ToList();
        var startDate = dated.Count > 0 ? dated.Min(a => a.LeaveDate) : DateOnly.FromDateTime(request.StartAt.UtcDateTime);
        var endDate = dated.Count > 0 ? dated.Max(a => a.LeaveDate) : LastDay(request.EndAt);
        var approved = statusKey is LeaveTakenStatuses.Approved or LeaveTakenStatuses.PartlyCancelled;

        return new LeaveTakenReportRow(
            request.Id,
            request.EmployeeId,
            number ?? string.Empty,
            name ?? "Unknown",
            department,
            source.LeaveTypeName,
            source.LeaveTypeIsPaid ? "Paid" : "Unpaid",
            startDate,
            endDate,
            statusKey,
            LeaveTakenStatuses.Label(statusKey),
            hasAllocations ? active.Select(a => a.LeaveDate).Distinct().Count() : null,
            hasAllocations ? active.Sum(a => a.PaidHoursUnit) : request.PaidHours,
            hasAllocations ? active.Sum(a => a.UnpaidHoursUnit) : request.UnpaidHours,
            hasAllocations ? inRange.Select(a => a.LeaveDate).Distinct().Count() : null,
            hasAllocations ? inRange.Sum(a => a.PaidHoursUnit) : null,
            hasAllocations ? inRange.Sum(a => a.UnpaidHoursUnit) : null,
            string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            DateOnly.FromDateTime(request.CreatedAt.UtcDateTime),
            approved ? source.ApprovedByName : null,
            approved && request.ApprovedAt is { } at ? DateOnly.FromDateTime(at.UtcDateTime) : null,
            request.SubmittedOnBehalfOfBy is null ? "No" : "Yes",
            request.NoticePeriodMissed ? "Yes" : "No",
            request.ExceedsBalanceByHours > 0 ? request.ExceedsBalanceByHours : null);
    }

    /// <summary>The last day an end instant covers: midnight exactly belongs to the day before.</summary>
    private static DateOnly LastDay(DateTimeOffset endAt)
    {
        var utc = endAt.UtcDateTime;
        var day = DateOnly.FromDateTime(utc);
        return utc.TimeOfDay == TimeSpan.Zero ? day.AddDays(-1) : day;
    }
}
