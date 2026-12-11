using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Entitlement.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Domain.Features.Leave.Common;

namespace ONEVO.Application.Features.Reports.LeaveBalance;

/// <summary>
/// Leave balance report: the year's leave entitlements of the employees the viewer may see (leave:read, visibility
/// coverage including themselves, the same "people you may see" rule as the other reports). Figures come straight
/// from the entitlement rows Leave → Entitlements lists, so the two always agree.
/// </summary>
public sealed class LeaveBalanceReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    ILeaveEntitlementRepository entitlements,
    IDateTimeProvider clock)
    : IRequestHandler<GetLeaveBalanceReportQuery, Result<LeaveBalanceReportResponse>>,
      IRequestHandler<ExportLeaveBalanceReportQuery, Result<ReportFile>>
{
    public const int MinYear = 2000;
    public const int MaxYear = 2100;
    public const int MaxPreviewRows = 500;

    private const string LeaveReadPermission = PermissionCatalog.Leave.Read;

    public async Task<Result<LeaveBalanceReportResponse>> Handle(GetLeaveBalanceReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(LeaveReadPermission))
            return Result<LeaveBalanceReportResponse>.Failure("Access denied.", 403);
        if (query.Year is < MinYear or > MaxYear)
            return Result<LeaveBalanceReportResponse>.Failure($"Pick a year between {MinYear} and {MaxYear}.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<LeaveBalanceReportResponse>.Failure("Current employee record was not found.", 404);

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                actor.LegalEntityId.Value,
                LeaveReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.EmployeeListRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<LeaveBalanceReportResponse>.Success(Empty(query.Year, now));

        // Every visible entitlement of the year; filters below run in memory so the option lists stay complete.
        var all = await entitlements.ListRowsAsync(tenantId,
            new LeaveEntitlementListFilter(query.Year, null, covered, null, null, null, null, null), ct);

        var departments = all
            .Where(r => r.DepartmentId is not null && r.DepartmentName is not null)
            .GroupBy(r => r.DepartmentId!.Value)
            .Select(g => new LeaveBalanceReportOption(g.Key, g.First().DepartmentName!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var leaveTypes = all
            .GroupBy(r => r.Entitlement.LeaveTypeId)
            .Select(g => new LeaveBalanceReportOption(g.Key, g.First().LeaveTypeName))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = all
            .Where(r => query.DepartmentId is null || r.DepartmentId == query.DepartmentId)
            .Where(r => query.LeaveTypeId is null || r.Entitlement.LeaveTypeId == query.LeaveTypeId)
            .Where(r => !query.NegativeOnly || r.RemainingHours < 0)
            .Where(r => string.IsNullOrEmpty(search)
                || r.EmployeeName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.LeaveTypeName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(BuildRow)
            .OrderBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.LeaveType, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totals = new LeaveBalanceReportTotals(
            rows.Count,
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Sum(r => r.EntitledHours),
            rows.Sum(r => r.CarriedForwardHours),
            rows.Sum(r => r.UsedHours),
            rows.Sum(r => r.PendingHours),
            rows.Sum(r => r.RemainingHours),
            rows.Count(r => r.RemainingHours < 0));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<LeaveBalanceReportResponse>.Success(new LeaveBalanceReportResponse(
            query.Year, rows.Take(limit).ToList(), rows.Count, departments, leaveTypes, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportLeaveBalanceReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = LeaveBalanceReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetLeaveBalanceReportQuery(
            query.Year, query.DepartmentId, query.LeaveTypeId, query.Search, query.NegativeOnly), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? LeaveBalanceReportColumns.Csv(report.Value!, columns)
            : LeaveBalanceReportColumns.Xlsx(report.Value!, columns));
    }

    private static LeaveBalanceReportResponse Empty(int year, DateTimeOffset now) =>
        new(year, [], 0, [], [], new LeaveBalanceReportTotals(0, 0, 0m, 0m, 0m, 0m, 0m, 0), now);

    private static LeaveBalanceReportRow BuildRow(LeaveEntitlementRow source)
    {
        var entitlement = source.Entitlement;
        return new LeaveBalanceReportRow(
            entitlement.Id,
            entitlement.EmployeeId,
            source.EmployeeNumber,
            source.EmployeeName,
            source.DepartmentName,
            source.LegalEntityName,
            source.LeaveTypeName,
            entitlement.TotalHours,
            entitlement.CarriedForwardHours,
            entitlement.UsedHours,
            entitlement.PendingHours,
            source.RemainingHours,
            entitlement.Source == LeaveEntitlementSources.Manual ? "Manual" : "Auto");
    }
}
