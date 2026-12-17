using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.LeaveApprovals;

/// <summary>
/// Settings → Reports → Leave approvals: every leave request submitted in the range (local days in the legal entity's
/// timezone) with its approvers and how long the decision took. Statuses (LeaveApprovalsFilters keys) keep pending /
/// approved / rejected / cancelled requests (any match; none means every request), and waiting_over_2_days further
/// keeps pending requests waiting longer than LeaveApprovalsFilters.SlowWaitDays.
/// </summary>
public sealed record GetLeaveApprovalsReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? LeaveTypeId, string? Search,
    IReadOnlyList<string>? Statuses = null, int? PreviewLimit = null)
    : IRequest<Result<LeaveApprovalsReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (LeaveApprovalsReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportLeaveApprovalsReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? LeaveTypeId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Statuses = null)
    : IRequest<Result<ReportFile>>;

public static class LeaveApprovalsFilters
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";
    public const string WaitingOver2Days = "waiting_over_2_days";

    /// <summary>A pending request waiting more than this many whole days is flagged.</summary>
    public const int SlowWaitDays = 2;

    /// <summary>A decision taking more than this many hours is flagged.</summary>
    public const int SlowDecisionHours = 48;

    public static readonly IReadOnlyList<string> Statuses = [Pending, Approved, Rejected, Cancelled];
    public static readonly IReadOnlyList<string> All = [Pending, Approved, Rejected, Cancelled, WaitingOver2Days];
}

/// <summary>Times are in the legal entity's timezone (Timezone).</summary>
public sealed record LeaveApprovalsReportResponse(
    DateOnly From,
    DateOnly To,
    string Timezone,
    IReadOnlyList<LeaveApprovalsReportRow> Rows,
    int TotalCount,
    IReadOnlyList<LeaveApprovalsReportOption> Departments,
    IReadOnlyList<LeaveApprovalsReportOption> LeaveTypes,
    LeaveApprovalsReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One leave request. StatusKey is pending / approved / rejected / cancelled; a partly cancelled request counts as
/// approved (its approval went through) and Status says "Partly cancelled". Approvers lists each approver with their
/// decision ("→" between them when they decide in order). DecidedBy / DecidedOn are the final decision ("Auto-approved"
/// when the policy needs no approval); a request withdrawn before anyone decided has neither. HoursToDecide runs from
/// submission to that decision and is left empty for auto-approved requests. DaysWaiting is set while pending.
/// SubmittedOn / DecidedOn are local "yyyy-MM-dd HH:mm".
/// </summary>
public sealed record LeaveApprovalsReportRow(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string LeaveType,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal Hours,
    string SubmittedOn,
    string StatusKey,
    string Status,
    string? Approvers,
    string? DecidedBy,
    string? DecidedOn,
    decimal? HoursToDecide,
    int? DaysWaiting,
    string? ApprovalRule,
    string? Delegates,
    string OnBehalf,
    string SubmittedBy,
    string NoticeMissed,
    string? Comment);

/// <summary>AverageHoursToDecide is over requests with HoursToDecide (null when none); OldestWaitingDays is the
/// longest DaysWaiting (null when nothing is pending).</summary>
public sealed record LeaveApprovalsReportTotals(
    int Requests, int Employees, int Pending, int Approved, int Rejected, int Cancelled,
    decimal? AverageHoursToDecide, int? OldestWaitingDays);

public sealed record LeaveApprovalsReportOption(Guid Id, string Name);
