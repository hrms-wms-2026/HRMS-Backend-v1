using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.AttendanceCorrections;

/// <summary>
/// Settings → Reports → Attendance corrections: every correction request whose work date falls in the range.
/// Statuses (AttendanceCorrectionsFilters keys) keep pending / approved / rejected / cancelled requests (any match;
/// none means every status), and on_behalf further keeps only requests someone else made for the employee.
/// </summary>
public sealed record GetAttendanceCorrectionsReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search,
    IReadOnlyList<string>? Statuses = null, int? PreviewLimit = null)
    : IRequest<Result<AttendanceCorrectionsReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (AttendanceCorrectionsReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportAttendanceCorrectionsReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Statuses = null)
    : IRequest<Result<ReportFile>>;

public static class AttendanceCorrectionsFilters
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Cancelled = "cancelled";
    public const string OnBehalf = "on_behalf";

    public static readonly IReadOnlyList<string> Statuses = [Pending, Approved, Rejected, Cancelled];
    public static readonly IReadOnlyList<string> All = [Pending, Approved, Rejected, Cancelled, OnBehalf];
}

/// <summary>
/// Times are local HH:mm in the legal entity's timezone (Timezone), with "+1d" / "-1d" when they fall on another day
/// than the work date. PaidMinutesChange is set on approved requests only; the totals sum those.
/// </summary>
public sealed record AttendanceCorrectionsReportResponse(
    DateOnly From,
    DateOnly To,
    string Timezone,
    IReadOnlyList<AttendanceCorrectionsReportRow> Rows,
    int TotalCount,
    IReadOnlyList<AttendanceCorrectionsReportOption> Departments,
    AttendanceCorrectionsReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One correction request. Original* is the day as it was when asked, Requested* what was asked, Approved* what was
/// applied (approved requests only: the approver's edit, else the request). Break minutes are only filled on break
/// corrections. SubmittedOn / ReviewedOn are local "yyyy-MM-dd HH:mm". DaysWaiting is set while the request is pending.
/// </summary>
public sealed record AttendanceCorrectionsReportRow(
    Guid Id,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    DateOnly WorkDate,
    string TypeKey,
    string Type,
    string? OriginalIn,
    string? OriginalOut,
    int? OriginalBreakMinutes,
    string? RequestedIn,
    string? RequestedOut,
    int? RequestedBreakMinutes,
    string? ApprovedIn,
    string? ApprovedOut,
    int? ApprovedBreakMinutes,
    int? PaidMinutesChange,
    decimal? PaidHoursChange,
    string Reason,
    string StatusKey,
    string Status,
    string AutoApproved,
    string RequestedBy,
    string OnBehalf,
    string SubmittedOn,
    string? ReviewedBy,
    string? ReviewedOn,
    string? ReviewComment,
    int? DaysWaiting);

public sealed record AttendanceCorrectionsReportTotals(
    int Requests, int Employees, int Pending, int Approved, int Rejected, int Cancelled,
    int PaidMinutesChange, decimal PaidHoursChange);

public sealed record AttendanceCorrectionsReportOption(Guid Id, string Name);
