using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.LeaveBalance;

/// <summary>
/// Settings → Reports → Leave balance: one row per leave entitlement (employee × leave type) of a visible employee
/// for the year. NegativeOnly keeps only rows whose remaining hours are below zero. Rows are capped at PreviewLimit
/// for the page; Totals always cover every row.
/// </summary>
public sealed record GetLeaveBalanceReportQuery(
    int Year, Guid? DepartmentId, Guid? LeaveTypeId, string? Search, bool NegativeOnly = false, int? PreviewLimit = null)
    : IRequest<Result<LeaveBalanceReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (LeaveBalanceReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportLeaveBalanceReportQuery(
    int Year, Guid? DepartmentId, Guid? LeaveTypeId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, bool NegativeOnly = false)
    : IRequest<Result<ReportFile>>;

public sealed record LeaveBalanceReportResponse(
    int Year,
    IReadOnlyList<LeaveBalanceReportRow> Rows,
    int TotalRows,
    IReadOnlyList<LeaveBalanceReportOption> Departments,
    IReadOnlyList<LeaveBalanceReportOption> LeaveTypes,
    LeaveBalanceReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One entitlement, in hours, exactly as Leave → Entitlements shows it. Remaining = entitled + carried forward − used
/// − pending.
/// </summary>
public sealed record LeaveBalanceReportRow(
    Guid EntitlementId,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string? LegalEntity,
    string LeaveType,
    decimal EntitledHours,
    decimal CarriedForwardHours,
    decimal UsedHours,
    decimal PendingHours,
    decimal RemainingHours,
    string Source);

public sealed record LeaveBalanceReportOption(Guid Id, string Name);

public sealed record LeaveBalanceReportTotals(
    int Rows, int Employees, decimal EntitledHours, decimal CarriedForwardHours, decimal UsedHours,
    decimal PendingHours, decimal RemainingHours, int NegativeRows);
