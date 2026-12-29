using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.AttendanceAlerts;

/// <summary>
/// Settings → Reports → Attendance alerts: every attendance alert whose work date falls in the range. States
/// (AttendanceAlertsFilters keys) keep open / excused / confirmed / converted-to-leave alerts (any match; none means
/// every alert), and with_deduction further keeps only alerts that charge leave.
/// </summary>
public sealed record GetAttendanceAlertsReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search,
    IReadOnlyList<string>? States = null, int? PreviewLimit = null)
    : IRequest<Result<AttendanceAlertsReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (AttendanceAlertsReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportAttendanceAlertsReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? States = null)
    : IRequest<Result<ReportFile>>;

public static class AttendanceAlertsFilters
{
    public const string Open = "open";
    public const string Excused = "excused";
    public const string Confirmed = "confirmed";
    public const string ConvertedToLeave = "converted_to_leave";
    public const string TimeOffReturned = "time_off_returned";
    public const string TimeOffKept = "time_off_kept";
    public const string WithDeduction = "with_deduction";

    public static readonly IReadOnlyList<string> States = [Open, Excused, Confirmed, ConvertedToLeave, TimeOffReturned, TimeOffKept];
    public static readonly IReadOnlyList<string> All = [.. States, WithDeduction];
}

/// <summary>
/// Times are in the legal entity's timezone (Timezone). DeductedHours sums deductions still charged or about to be
/// (pending), not refunded ones.
/// </summary>
public sealed record AttendanceAlertsReportResponse(
    DateOnly From,
    DateOnly To,
    string Timezone,
    IReadOnlyList<AttendanceAlertsReportRow> Rows,
    int TotalCount,
    IReadOnlyList<AttendanceAlertsReportOption> Departments,
    AttendanceAlertsReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One alert. State is Open, or the reviewer's outcome (a resolved alert without one counts as Confirmed, as the Inbox
/// shows it). Detail is what the alert recorded (for example the meeting title). DetectedOn / ResolvedOn are local
/// "yyyy-MM-dd HH:mm". DaysOpen is set while the alert is open.
/// </summary>
public sealed record AttendanceAlertsReportRow(
    Guid Id,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    DateOnly WorkDate,
    string IssueKey,
    string Issue,
    string? Detail,
    string StateKey,
    string State,
    string? ResolvedBy,
    string? ResolvedOn,
    string? Note,
    decimal? DeductedHours,
    string? DeductionStatus,
    string? LeaveType,
    string DetectedOn,
    int? DaysOpen);

public sealed record AttendanceAlertsReportTotals(
    int Alerts, int Employees, int Open, int Excused, int Confirmed, int ConvertedToLeave, decimal DeductedHours,
    int TimeOffReturned = 0, int TimeOffKept = 0);

public sealed record AttendanceAlertsReportOption(Guid Id, string Name);
