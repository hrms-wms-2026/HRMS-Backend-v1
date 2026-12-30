using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>
/// Settings → Reports → Daily attendance register: one row per visible employee per day for an inclusive date range.
/// Statuses (DailyRegisterStatuses keys) narrow the rows; days off (weekends, holidays) are only included when
/// IncludeDaysOff is set. Rows are capped at PreviewLimit for the page; Totals always cover every row.
/// </summary>
public sealed record GetDailyRegisterReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search,
    IReadOnlyList<string>? Statuses = null, bool IncludeDaysOff = false, int? PreviewLimit = null)
    : IRequest<Result<DailyRegisterReportResponse>>;

/// <summary>
/// The full register as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (DailyRegisterReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportDailyRegisterReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Statuses = null, bool IncludeDaysOff = false)
    : IRequest<Result<ReportFile>>;

/// <summary>Status keys, the same day classification as the attendance summary.</summary>
public static class DailyRegisterStatuses
{
    public const string Present = "present";
    public const string Late = "late";
    public const string Absent = "absent";
    public const string Leave = "leave";
    public const string Pending = "pending";
    public const string NotRequired = "not_required";
    public const string Off = "off";

    public static readonly IReadOnlyList<string> All = [Present, Late, Absent, Leave, Pending, NotRequired, Off];

    public static string Label(string status) => status switch
    {
        Present => "Present",
        Late => "Late",
        Absent => "Absent",
        Leave => "Time off",
        Pending => "Not yet recorded",
        NotRequired => "Not required",
        _ => "Day off",
    };
}

public sealed record DailyRegisterReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<DailyRegisterReportRow> Rows,
    int TotalRows,
    IReadOnlyList<AttendanceSummaryReportDepartment> Departments,
    DailyRegisterReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One employee's day. Times are "HH:mm" in the day's schedule timezone; they and the minute fields are null when
/// there is nothing to show (no record, not scheduled, on time). StatusKey is a DailyRegisterStatuses key; Status is
/// its label.
/// </summary>
public sealed record DailyRegisterReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    DateOnly Date,
    string DayType,
    string StatusKey,
    string Status,
    string? ScheduledIn,
    string? ScheduledOut,
    string? ClockIn,
    string? ClockOut,
    decimal? WorkedHours,
    int? BreakMinutes,
    int? LateMinutes,
    int? LeftEarlyMinutes,
    string? WorkMode,
    string? ClockedInFrom);

public sealed record DailyRegisterReportTotals(
    int Employees, int Days, decimal WorkedHours, int LateMinutes, int LeftEarlyMinutes);
