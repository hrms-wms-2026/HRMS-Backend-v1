using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.MeetingAttendance;

/// <summary>
/// Settings → Reports → Meeting attendance: one row per person per meeting occurrence that started in the range (local
/// days) and has ended. Outcomes (MeetingAttendanceFilters keys) keep joined / no-join / unknown / not-tracked rows (any
/// match; none means every row), and late_or_left_early further keeps rows where the person joined more than
/// MeetingAttendanceFilters.LateThresholdMinutes late or left that much early.
/// </summary>
public sealed record GetMeetingAttendanceReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search,
    IReadOnlyList<string>? Outcomes = null, int? PreviewLimit = null)
    : IRequest<Result<MeetingAttendanceReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (MeetingAttendanceReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportMeetingAttendanceReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Outcomes = null)
    : IRequest<Result<ReportFile>>;

public static class MeetingAttendanceFilters
{
    public const string Joined = "joined";
    public const string NoJoinRecorded = "no_join_recorded";
    public const string Unknown = "unknown";
    public const string NotTracked = "not_tracked";
    public const string LateOrLeftEarly = "late_or_left_early";

    /// <summary>Joining this many minutes late, or leaving this many minutes early, or less, is not flagged.</summary>
    public const int LateThresholdMinutes = 10;

    public static readonly IReadOnlyList<string> Outcomes = [Joined, NoJoinRecorded, Unknown, NotTracked];
    public static readonly IReadOnlyList<string> All = [Joined, NoJoinRecorded, Unknown, NotTracked, LateOrLeftEarly];
}

/// <summary>
/// Times are in the legal entity's timezone (Timezone). Rows cover the viewer and the people below them in their
/// current reporting line, in the viewer's legal entity.
/// </summary>
public sealed record MeetingAttendanceReportResponse(
    DateOnly From,
    DateOnly To,
    string Timezone,
    IReadOnlyList<MeetingAttendanceReportRow> Rows,
    int TotalCount,
    IReadOnlyList<MeetingAttendanceReportOption> Departments,
    MeetingAttendanceReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One person in one meeting occurrence. A private meeting is "Private meeting" with no organizer except on the
/// viewer's own rows. Time is local "HH:mm–HH:mm" ("All day" for an all-day meeting). MinutesAttended counts
/// overlapping joins once and is 0 when attendance was synced with no join; it is empty when attendance is not known.
/// AttendedPercent (capped at 100) is set like it, for timed meetings only. LateMinutes and LeftEarlyMinutes are set
/// only for a timed meeting the person joined. FirstJoined / LastLeft are local "HH:mm".
/// </summary>
public sealed record MeetingAttendanceReportRow(
    Guid MeetingId,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    DateOnly Date,
    string Time,
    string Meeting,
    string? Organizer,
    string OutcomeKey,
    string Outcome,
    int? MinutesAttended,
    decimal? AttendedPercent,
    int? LateMinutes,
    int? LeftEarlyMinutes,
    string? FirstJoined,
    string? LastLeft,
    int ScheduledMinutes,
    string Source);

/// <summary>
/// Meetings counts distinct occurrences. AverageAttendedPercent is the mean AttendedPercent of the rows that have one
/// (timed meetings whose attendance is known: a synced meeting with no join counts as 0%); null when there are none.
/// </summary>
public sealed record MeetingAttendanceReportTotals(
    int Rows, int Employees, int Meetings, int Joined, int NoJoinRecorded, int Unknown, int NotTracked,
    decimal? AverageAttendedPercent);

public sealed record MeetingAttendanceReportOption(Guid Id, string Name);
