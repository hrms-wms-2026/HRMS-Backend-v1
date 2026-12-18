using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Features.WorkManagement.Meetings.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Repositories.WorkManagement.Meetings;

public sealed class EfMeetingAttendanceRepository : IMeetingAttendanceRepository
{
    private readonly ApplicationDbContext _db;

    public EfMeetingAttendanceRepository(ApplicationDbContext db) => _db = db;

    private IQueryable<MeetingDetails> Due(Guid tenantId, DateTimeOffset now)
    {
        var at = now.ToUniversalTime();
        return _db.MeetingDetails.Where(d => d.TenantId == tenantId && d.CalendarEventMeetingId != null && d.CancelledAt == null
            && d.AttendanceFinalizedAt == null && d.AttendanceNextCheckAt != null && d.AttendanceNextCheckAt <= at
            && _db.CalendarEventMeetings.Any(m => m.Id == d.CalendarEventMeetingId && m.OwnerKind == CalendarMeetingOwnerKinds.MeetingSeries));
    }

    public async Task<IReadOnlyList<Guid>> ListDueLinkIdsAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct = default)
        => await Due(tenantId, now).AsNoTracking().Select(d => d.CalendarEventMeetingId!.Value).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyList<MeetingDetails>> ListDueOccurrencesTrackedAsync(Guid tenantId, Guid linkId, DateTimeOffset now,
        CancellationToken ct = default)
        => await Due(tenantId, now).Where(d => d.CalendarEventMeetingId == linkId).OrderBy(d => d.StartAt).ToListAsync(ct);

    public async Task<IReadOnlyList<MeetingDetails>> ListLinkOccurrencesAsync(Guid tenantId, Guid linkId, DateTimeOffset from, DateTimeOffset to,
        CancellationToken ct = default)
    {
        var (start, end) = (from.ToUniversalTime(), to.ToUniversalTime());
        return await _db.MeetingDetails.AsNoTracking()
            .Where(d => d.TenantId == tenantId && d.CalendarEventMeetingId == linkId && d.CancelledAt == null && d.EndAt >= start && d.StartAt <= end)
            .OrderBy(d => d.StartAt).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<MeetingAttendanceSession>> ListSessionsTrackedAsync(Guid tenantId, Guid linkId, CancellationToken ct = default)
        => await _db.MeetingAttendanceSessions.Where(s => s.TenantId == tenantId && s.CalendarEventMeetingId == linkId).ToListAsync(ct);

    public void AddSession(MeetingAttendanceSession session) => _db.MeetingAttendanceSessions.Add(session);

    public async Task<IReadOnlyList<CalendarEventMeetingAttendance>> ListRecordsTrackedAsync(Guid tenantId, IReadOnlyCollection<Guid> sessionIds,
        CancellationToken ct = default)
        => sessionIds.Count == 0
            ? []
            : await _db.CalendarEventMeetingAttendances
                .Where(a => a.TenantId == tenantId && a.AttendanceSessionId != null && sessionIds.Contains(a.AttendanceSessionId.Value))
                .ToListAsync(ct);

    public void AddRecord(CalendarEventMeetingAttendance record) => _db.CalendarEventMeetingAttendances.Add(record);

    public async Task<IReadOnlyList<CalendarEventMeetingAttendance>> ListOccurrenceRecordsAsync(Guid tenantId, Guid occurrenceTaskId,
        CancellationToken ct = default)
        => await _db.CalendarEventMeetingAttendances.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.OccurrenceTaskId == occurrenceTaskId).ToListAsync(ct);

    public async Task<IReadOnlyList<EmployeeMeetingOccurrence>> ListEmployeeOccurrencesAsync(Guid tenantId, Guid employeeId,
        DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, CancellationToken ct = default)
    {
        var (fromUtc, toUtc, nowUtc) = (from.ToUniversalTime(), to.ToUniversalTime(), now.ToUniversalTime());

        // The occurrences the employee effectively attends: a series participant (a removed one is filtered out)
        // without a "remove" override for that occurrence, or an occurrence "add".
        var attended = await _db.MeetingDetails.AsNoTracking()
            .Where(d => d.TenantId == tenantId && d.CancelledAt == null && d.StartAt >= fromUtc && d.StartAt <= toUtc && d.EndAt <= nowUtc
                && (_db.CalendarEventParticipants.Any(p => p.MeetingSeriesId == d.SeriesId && p.EmployeeId == employeeId && !p.IsDeleted)
                    ? !_db.MeetingOccurrenceAttendees.Any(a => a.OccurrenceTaskId == d.TaskId
                        && a.AttendeeKind == MeetingAttendeeKinds.Employee && a.EmployeeId == employeeId
                        && a.Change == MeetingAttendeeChanges.Remove)
                    : _db.MeetingOccurrenceAttendees.Any(a => a.OccurrenceTaskId == d.TaskId
                        && a.AttendeeKind == MeetingAttendeeKinds.Employee && a.EmployeeId == employeeId
                        && a.Change == MeetingAttendeeChanges.Add)))
            .OrderByDescending(d => d.StartAt)
            .ToListAsync(ct);

        if (attended.Count == 0)
            return [];

        var taskIds = attended.Select(d => d.TaskId).ToList();
        var records = await _db.CalendarEventMeetingAttendances.AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.EmployeeId == employeeId && a.OccurrenceTaskId != null
                && taskIds.Contains(a.OccurrenceTaskId.Value))
            .ToListAsync(ct);

        var byOccurrence = records
            .GroupBy(r => r.OccurrenceTaskId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<(DateTimeOffset, DateTimeOffset?)>)g
                .Select(r => (r.JoinedAt, r.LeftAt)).ToList());

        return attended.Select(d => new EmployeeMeetingOccurrence(
            d.TaskId, d.SeriesId, d.StartAt, d.EndAt, d.IsPrivate, d.AttendanceStatus,
            byOccurrence.TryGetValue(d.TaskId, out var intervals) ? intervals : [])).ToList();
    }

    public async Task<IReadOnlyList<MeetingAttendanceReportItem>> ListReportOccurrencesAsync(Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds, DateTimeOffset from, DateTimeOffset to, DateTimeOffset now, CancellationToken ct = default)
    {
        var ids = employeeIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];
        var (fromUtc, toUtc, nowUtc) = (from.ToUniversalTime(), to.ToUniversalTime(), now.ToUniversalTime());

        // Ended occurrences in the window that at least one of the employees may attend: a series participant, or an
        // occurrence "add". Titles (and dropping a removed occurrence) are the caller's, through IMeetingRepository.
        var occurrences = await (
                from d in _db.MeetingDetails.AsNoTracking()
                join s in _db.MeetingSeries.AsNoTracking() on d.SeriesId equals s.Id
                where d.TenantId == tenantId && s.TenantId == tenantId
                    && d.CancelledAt == null && d.StartAt >= fromUtc && d.StartAt < toUtc && d.EndAt <= nowUtc
                    && (_db.CalendarEventParticipants.Any(p => p.MeetingSeriesId == d.SeriesId && ids.Contains(p.EmployeeId) && !p.IsDeleted)
                        || _db.MeetingOccurrenceAttendees.Any(a => a.OccurrenceTaskId == d.TaskId
                            && a.AttendeeKind == MeetingAttendeeKinds.Employee && a.EmployeeId != null && ids.Contains(a.EmployeeId.Value)
                            && a.Change == MeetingAttendeeChanges.Add))
                select new
                {
                    d.TaskId, d.SeriesId, d.StartAt, d.EndAt, d.IsAllDay, d.IsPrivate, d.AttendanceStatus,
                    d.CalendarEventMeetingId, s.OrganizerEmployeeId,
                })
            .ToListAsync(ct);
        if (occurrences.Count == 0)
            return [];

        var taskIds = occurrences.Select(o => o.TaskId).Distinct().ToList();
        var seriesIds = occurrences.Select(o => o.SeriesId).Distinct().ToList();

        var participants = (await _db.CalendarEventParticipants.AsNoTracking()
                .Where(p => p.TenantId == tenantId && p.MeetingSeriesId != null && seriesIds.Contains(p.MeetingSeriesId.Value)
                    && ids.Contains(p.EmployeeId) && !p.IsDeleted)
                .Select(p => new { SeriesId = p.MeetingSeriesId!.Value, p.EmployeeId })
                .ToListAsync(ct))
            .ToLookup(p => p.SeriesId, p => p.EmployeeId);

        var overrides = (await _db.MeetingOccurrenceAttendees.AsNoTracking()
                .Where(a => a.TenantId == tenantId && taskIds.Contains(a.OccurrenceTaskId)
                    && a.AttendeeKind == MeetingAttendeeKinds.Employee && a.EmployeeId != null && ids.Contains(a.EmployeeId.Value))
                .Select(a => new { a.OccurrenceTaskId, EmployeeId = a.EmployeeId!.Value, a.Change })
                .ToListAsync(ct))
            .ToLookup(a => a.OccurrenceTaskId);

        var records = (await _db.CalendarEventMeetingAttendances.AsNoTracking()
                .Where(a => a.TenantId == tenantId && a.OccurrenceTaskId != null && taskIds.Contains(a.OccurrenceTaskId.Value)
                    && a.EmployeeId != null && ids.Contains(a.EmployeeId.Value))
                .Select(a => new { TaskId = a.OccurrenceTaskId!.Value, EmployeeId = a.EmployeeId!.Value, a.JoinedAt, a.LeftAt })
                .ToListAsync(ct))
            .ToLookup(a => (a.TaskId, a.EmployeeId));

        var linkIds = occurrences.Where(o => o.CalendarEventMeetingId != null).Select(o => o.CalendarEventMeetingId!.Value)
            .Distinct().ToList();
        var providers = linkIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.CalendarEventMeetings.AsNoTracking()
                .Where(m => m.TenantId == tenantId && linkIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.Provider, ct);

        var result = new List<MeetingAttendanceReportItem>();
        foreach (var o in occurrences)
        {
            var changes = overrides[o.TaskId].ToList();
            // The same rule as ListEmployeeOccurrencesAsync: a series participant without a "remove" for this occurrence,
            // or anyone else with an "add".
            var attendees = participants[o.SeriesId]
                .Where(e => !changes.Any(c => c.EmployeeId == e && c.Change == MeetingAttendeeChanges.Remove))
                .ToHashSet();
            var seriesMembers = participants[o.SeriesId].ToHashSet();
            foreach (var added in changes.Where(c => c.Change == MeetingAttendeeChanges.Add && !seriesMembers.Contains(c.EmployeeId)))
                attendees.Add(added.EmployeeId);

            var provider = o.CalendarEventMeetingId is Guid linkId && providers.TryGetValue(linkId, out var p) ? p : null;
            foreach (var employeeId in attendees)
            {
                var intervals = records[(o.TaskId, employeeId)]
                    .Select(r => (r.JoinedAt, r.LeftAt)).ToList();
                result.Add(new MeetingAttendanceReportItem(employeeId, o.TaskId, o.SeriesId, o.StartAt, o.EndAt, o.IsAllDay,
                    o.IsPrivate, o.AttendanceStatus, provider, o.OrganizerEmployeeId, intervals));
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<MeetingAttendanceSession>> ListUnmatchedSessionsAsync(Guid tenantId, Guid linkId, CancellationToken ct = default)
        => await _db.MeetingAttendanceSessions.AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.CalendarEventMeetingId == linkId && s.OccurrenceTaskId == null)
            .OrderBy(s => s.SessionStart).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<string, Guid>> ResolveEmployeesByEmailAsync(Guid tenantId, IReadOnlyCollection<string> emails,
        CancellationToken ct = default)
    {
        var wanted = emails.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim().ToLowerInvariant()).Distinct().ToList();
        if (wanted.Count == 0)
            return new Dictionary<string, Guid>();

        var byWorkEmail = await _db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.Email != null && wanted.Contains(e.Email.ToLower()))
            .Select(e => new { Email = e.Email!.ToLower(), e.Id }).ToListAsync(ct);
        var byConnection = await (
                from c in _db.ExternalCalendarConnections.AsNoTracking()
                join e in _db.Employees.AsNoTracking() on c.UserId equals e.UserId
                where c.TenantId == tenantId && e.TenantId == tenantId && wanted.Contains(c.ExternalAccountEmail.ToLower())
                select new { Email = c.ExternalAccountEmail.ToLower(), e.Id })
            .ToListAsync(ct);

        // An address that points at two different employees is not evidence for either.
        return byWorkEmail.Concat(byConnection).Distinct()
            .GroupBy(x => x.Email)
            .Where(g => g.Select(x => x.Id).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
    }

    public async Task<bool> TryLockLinkSyncAsync(Guid tenantId, Guid linkId, CancellationToken ct = default)
    {
        if (_db.Database.CurrentTransaction is null)
            throw new InvalidOperationException($"{nameof(TryLockLinkSyncAsync)} needs a transaction.");
        return await SqlAppLock.TryAcquireAsync(_db, $"meeting-link:{tenantId}:{linkId}", SqlAppLock.NoWait, ct);
    }
}
