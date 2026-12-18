using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.LeaveTaken;

/// <summary>
/// Settings → Reports → Leave taken: one row per leave request of a visible employee that overlaps the inclusive date
/// range. Statuses (LeaveTakenStatuses keys) narrow the rows; none means every status. Rows are capped at
/// PreviewLimit for the page; Totals always cover every row.
/// </summary>
public sealed record GetLeaveTakenReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? LeaveTypeId, string? Search,
    IReadOnlyList<string>? Statuses = null, int? PreviewLimit = null)
    : IRequest<Result<LeaveTakenReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (LeaveTakenReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportLeaveTakenReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? LeaveTypeId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Statuses = null)
    : IRequest<Result<ReportFile>>;

/// <summary>
/// Report status keys. PartlyCancelled is a cancelled request whose earlier days still stand (it has a partial
/// cancel effective date); those days were taken, so payroll counts it with Approved.
/// </summary>
public static class LeaveTakenStatuses
{
    public const string Approved = "approved";
    public const string PartlyCancelled = "partly_cancelled";
    public const string Pending = "pending";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All = [Approved, PartlyCancelled, Pending, Rejected, Cancelled];

    public static string Label(string status) => status switch
    {
        Approved => "Approved",
        PartlyCancelled => "Partly cancelled",
        Pending => "Pending",
        Rejected => "Rejected",
        Cancelled => "Cancelled",
        _ => status,
    };
}

public sealed record LeaveTakenReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<LeaveTakenReportRow> Rows,
    int TotalRows,
    IReadOnlyList<LeaveTakenReportOption> Departments,
    IReadOnlyList<LeaveTakenReportOption> LeaveTypes,
    LeaveTakenReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One leave request. Days and hours come from the request's active day allocations (what is booked now, after
/// any partial cancel or date edit); the "in range" figures are the part of them inside [From, To]. Requests with no
/// allocations (older data) fall back to the request's own hours and leave the day counts empty.
/// </summary>
public sealed record LeaveTakenReportRow(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string LeaveType,
    string Paid,
    DateOnly StartDate,
    DateOnly EndDate,
    string StatusKey,
    string Status,
    int? Days,
    decimal PaidHours,
    decimal UnpaidHours,
    int? DaysInRange,
    decimal? PaidHoursInRange,
    decimal? UnpaidHoursInRange,
    string? Reason,
    DateOnly SubmittedOn,
    string? ApprovedBy,
    DateOnly? ApprovedOn,
    string OnBehalf,
    string NoticeMissed,
    decimal? OverBalanceHours);

public sealed record LeaveTakenReportOption(Guid Id, string Name);

public sealed record LeaveTakenReportTotals(
    int Requests, int Employees, int DaysInRange, decimal PaidHoursInRange, decimal UnpaidHoursInRange);
