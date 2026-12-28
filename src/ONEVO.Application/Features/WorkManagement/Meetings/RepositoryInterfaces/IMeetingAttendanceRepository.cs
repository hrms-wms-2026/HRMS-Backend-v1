using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Features.WorkManagement.Meetings.Entities;

namespace ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;

/// <summary>
/// Per-occurrence attendance of series-owned links (spec 5.8): provider sessions (<c>meeting_attendance_sessions</c>) and
/// their records (<c>calendar_event_meeting_attendances</c> rows that carry a session). Rows of calendar-event links are
/// never read or written here. Never calls SaveChangesAsync.
/// </summary>
public interface IMeetingAttendanceRepository
{
    /// <summary>Series-owned links with at least one occurrence whose check is due: not cancelled, not finalized,
    /// <c>attendance_next_check_at &lt;= now</c>.</summary>
    Task<IReadOnlyList<Guid>> ListDueLinkIdsAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The link's due occurrences (see <see cref="ListDueLinkIdsAsync"/>), tracked.</summary>
    Task<IReadOnlyList<MeetingDetails>> ListDueOccurrencesTrackedAsync(Guid tenantId, Guid linkId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The link's non-cancelled occurrences overlapping [from, to], untracked - the candidates for session matching.</summary>
    Task<IReadOnlyList<MeetingDetails>> ListLinkOccurrencesAsync(Guid tenantId, Guid linkId, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct = default);

    /// <summary>Every session recorded for the link, tracked.</summary>
    Task<IReadOnlyList<MeetingAttendanceSession>> ListSessionsTrackedAsync(Guid tenantId, Guid linkId, CancellationToken ct = default);

    void AddSession(MeetingAttendanceSession session);

    /// <summary>The records of these sessions, tracked.</summary>
    Task<IReadOnlyList<CalendarEventMeetingAttendance>> ListRecordsTrackedAsync(Guid tenantId, IReadOnlyCollection<Guid> sessionIds,
        CancellationToken ct = default);

    void AddRecord(CalendarEventMeetingAttendance record);

    /// <summary>The occurrence's attendance records, untracked.</summary>
    Task<IReadOnlyList<CalendarEventMeetingAttendance>> ListOccurrenceRecordsAsync(Guid tenantId, Guid occurrenceTaskId, CancellationToken ct = default);

    /// <summary>The employee's own occurrences in [from, to] that have ended by <paramref name="now"/> and where they
    /// are an effective employee attendee (the series attendees minus that occurrence's "remove" overrides plus its
    /// "add" overrides), newest first, each with the employee's own attendance intervals. Legacy calendar events are
    /// never in it.</summary>
    Task<IReadOnlyList<EmployeeMeetingOccurrence>> ListEmployeeOccurrencesAsync(Guid tenantId, Guid employeeId, DateTimeOffset from,
        DateTimeOffset to, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The batched form of <see cref="ListEmployeeOccurrencesAsync"/> for Settings → Reports → Meeting attendance:
    /// for every given employee, the occurrences starting in [from, to) that have ended by <paramref name="now"/> and where
    /// they are an effective employee attendee (the same rule), with the series organizer, the link's provider and the
    /// employee's own attendance intervals. Like the profile view, the caller takes titles from
    /// IMeetingRepository.ListOccurrencesByTaskIdsAsync, which also drops a removed occurrence. The caller decides who
    /// may be listed; nothing here reads the reporting line.</summary>
    Task<IReadOnlyList<MeetingAttendanceReportItem>> ListReportOccurrencesAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds,
        DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>The link's sessions that fit no occurrence, oldest first, untracked.</summary>
    Task<IReadOnlyList<MeetingAttendanceSession>> ListUnmatchedSessionsAsync(Guid tenantId, Guid linkId, CancellationToken ct = default);

    /// <summary>Employees by email, lower-cased: an employee's work email and the account email of each of their calendar
    /// connections (the C2 engine's identity rule). An email two employees share resolves to neither.</summary>
    Task<IReadOnlyDictionary<string, Guid>> ResolveEmployeesByEmailAsync(Guid tenantId, IReadOnlyCollection<string> emails,
        CancellationToken ct = default);

    /// <summary><c>pg_try_advisory_xact_lock</c> on <c>link:{linkId}</c>: false while another sync of the link runs.
    /// Needs a transaction.</summary>
    Task<bool> TryLockLinkSyncAsync(Guid tenantId, Guid linkId, CancellationToken ct = default);
}

/// <summary>One occurrence of the reporting-line attendance view, with the employee's own attendance intervals
/// (the provider's join/leave pairs for that occurrence).</summary>
public sealed record EmployeeMeetingOccurrence(
    Guid TaskId, Guid SeriesId, DateTimeOffset StartAt, DateTimeOffset EndAt, bool IsPrivate, string? AttendanceStatus,
    IReadOnlyList<(DateTimeOffset Joined, DateTimeOffset? Left)> Intervals);

/// <summary>One employee's place in one ended occurrence, for the meeting attendance report. Provider is the meeting
/// link's provider (microsoft_teams, zoom), null when the occurrence has no link. Intervals are that employee's own
/// join/leave pairs for the occurrence.</summary>
public sealed record MeetingAttendanceReportItem(
    Guid EmployeeId, Guid TaskId, Guid SeriesId, DateTimeOffset StartAt, DateTimeOffset EndAt, bool IsAllDay,
    bool IsPrivate, string? AttendanceStatus, string? Provider, Guid OrganizerEmployeeId,
    IReadOnlyList<(DateTimeOffset Joined, DateTimeOffset? Left)> Intervals);
