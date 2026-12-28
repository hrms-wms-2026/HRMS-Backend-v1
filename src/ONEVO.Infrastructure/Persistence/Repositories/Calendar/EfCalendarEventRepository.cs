using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Domain.Features.Calendar.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Calendar;

public class EfCalendarEventRepository : ICalendarEventRepository
{
    private readonly ApplicationDbContext _db;

    public EfCalendarEventRepository(ApplicationDbContext db) => _db = db;

    public async Task AddAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents.AddAsync(calendarEvent, ct);

    public async Task<CalendarEvent?> GetByIdForTenantAsync(Guid tenantId, Guid id, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents.AsNoTracking().FirstOrDefaultAsync(e => e.TenantId == tenantId && e.Id == id, ct);

    public async Task<CalendarEvent?> GetTrackedByIdForTenantAsync(Guid tenantId, Guid id, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents.FirstOrDefaultAsync(e => e.TenantId == tenantId && e.Id == id, ct);

    public async Task<IReadOnlyList<CalendarEvent>> GetInDateRangeForCallerAsync(
        Guid tenantId, Guid userId, Guid? employeeId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        return await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                        && !e.IsRecurrenceCancelled
                        && (e.RecurrenceParentId != null || e.Recurrence == CalendarRecurrences.None)
                        && e.StartDate <= to && e.EndDate >= from
                        && (e.CreatedById == userId
                            || (employeeId != null && _db.CalendarEventParticipants.Any(p => p.EventId == e.Id && p.EmployeeId == employeeId))))
            .OrderBy(e => e.StartDate)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetRecurringMastersForCallerAsync(
        Guid tenantId, Guid userId, Guid? employeeId, DateTimeOffset to, CancellationToken ct = default)
    {
        return await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                        && e.Recurrence != CalendarRecurrences.None
                        && e.RecurrenceParentId == null
                        && e.StartDate <= to
                        && (e.CreatedById == userId
                            || (employeeId != null && _db.CalendarEventParticipants.Any(p => p.EventId == e.Id && p.EmployeeId == employeeId))))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetChildrenForMasterAsync(Guid tenantId, Guid masterId, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents
            .Where(e => e.TenantId == tenantId && e.RecurrenceParentId == masterId)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CalendarEvent>>> GetChildrenForMastersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> masterIds, CancellationToken ct = default)
    {
        if (masterIds.Count == 0)
            return new Dictionary<Guid, IReadOnlyList<CalendarEvent>>();

        var ids = masterIds.ToList();
        var rows = await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.RecurrenceParentId != null && ids.Contains(e.RecurrenceParentId.Value))
            .ToListAsync(ct);
        return rows.GroupBy(e => e.RecurrenceParentId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<CalendarEvent>)g.ToList());
    }

    public async Task<CalendarEvent?> GetTrackedChildByOriginalStartAsync(
        Guid tenantId, Guid masterId, DateTimeOffset originalStart, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents.FirstOrDefaultAsync(
            e => e.TenantId == tenantId && e.RecurrenceParentId == masterId && e.RecurrenceOriginalStart == originalStart, ct);

    public async Task AddParticipantsAsync(IReadOnlyList<CalendarEventParticipant> participants, CancellationToken ct = default)
        => await _db.CalendarEventParticipants.AddRangeAsync(participants, ct);

    public async Task AddRsvpHistoryAsync(CalendarEventParticipantRsvpHistory entry, CancellationToken ct = default)
        => await _db.CalendarEventParticipantRsvpHistory.AddAsync(entry, ct);

    public async Task<IReadOnlyList<CalendarEvent>> ListWithParticipantsStartingBetweenAsync(
        Guid tenantId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default) =>
        await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.StartDate >= from && e.StartDate < to && !e.IsRecurrenceCancelled
                        && (e.Recurrence == CalendarRecurrences.None || e.RecurrenceParentId != null)
                        // A moved occurrence keeps its series' participants.
                        && _db.CalendarEventParticipants.Any(p => p.EventId == e.Id || p.EventId == e.RecurrenceParentId))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<CalendarEvent>> ListRecurringMastersWithParticipantsAsync(
        Guid tenantId, DateTimeOffset to, CancellationToken ct = default) =>
        await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.Recurrence != CalendarRecurrences.None && e.RecurrenceParentId == null
                        && e.RecurrenceRule != null && e.StartDate < to
                        && _db.CalendarEventParticipants.Any(p => p.EventId == e.Id))
            .ToListAsync(ct);

    public async Task<IReadOnlySet<(Guid EventId, DateTimeOffset OccurrenceStart, Guid EmployeeId)>> ListSentRemindersAsync(
        Guid tenantId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var rows = await _db.CalendarEventRemindersSent.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.OccurrenceStart >= from && r.OccurrenceStart < to)
            .Select(r => new { r.EventId, r.OccurrenceStart, r.EmployeeId })
            .ToListAsync(ct);
        return rows.Select(r => (r.EventId, r.OccurrenceStart, r.EmployeeId)).ToHashSet();
    }

    public async Task AddReminderLogsAsync(IReadOnlyList<CalendarEventReminderLog> logs, CancellationToken ct = default)
        => await _db.CalendarEventRemindersSent.AddRangeAsync(logs, ct);

    public async Task<IReadOnlyList<CalendarEventParticipantRsvpHistory>> ListRsvpHistoryAsync(
        Guid tenantId, Guid employeeId, IReadOnlyCollection<Guid> eventIds, CancellationToken ct = default) =>
        eventIds.Count == 0
            ? []
            : await _db.CalendarEventParticipantRsvpHistory.AsNoTracking()
                .Where(h => h.TenantId == tenantId && h.EmployeeId == employeeId && eventIds.Contains(h.EventId))
                .OrderBy(h => h.ChangedAt)
                .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> ListParticipantEmployeeIdsInRangeAsync(
        Guid tenantId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default) =>
        await (from p in _db.CalendarEventParticipants.AsNoTracking()
               join e in _db.PersonalCalendarEvents.AsNoTracking() on p.EventId equals e.Id
               where p.TenantId == tenantId
                     && ((e.StartDate <= to && e.EndDate >= @from)
                         || (e.Recurrence != CalendarRecurrences.None && e.RecurrenceParentId == null && e.StartDate <= to))
               select p.EmployeeId).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CalendarEventParticipant>>> GetParticipantsForEventsAsync(
        Guid tenantId, IReadOnlyList<Guid> eventIds, CancellationToken ct = default)
    {
        var rows = await _db.CalendarEventParticipants.AsNoTracking()
            .Where(p => p.TenantId == tenantId && eventIds.Contains(p.EventId!.Value))
            .ToListAsync(ct);
        return rows.GroupBy(p => p.EventId!.Value).ToDictionary(g => g.Key, g => (IReadOnlyList<CalendarEventParticipant>)g.ToList());
    }

    public async Task<CalendarEventParticipant?> GetTrackedParticipantAsync(
        Guid tenantId, Guid eventId, Guid employeeId, CancellationToken ct = default)
        => await _db.CalendarEventParticipants.FirstOrDefaultAsync(
            p => p.TenantId == tenantId && p.EventId == eventId && p.EmployeeId == employeeId, ct);

    public void RemoveParticipant(CalendarEventParticipant participant) => _db.CalendarEventParticipants.Remove(participant);

    // IgnoreQueryFilters() drops the soft-delete half of the composed filter on purpose (we want the
    // removed rows); tenant scoping is kept by the explicit TenantId predicate.
    public async Task<IReadOnlyList<CalendarEventParticipant>> GetRemovedParticipantsAsync(
        Guid tenantId, Guid eventId, IReadOnlyList<Guid> employeeIds, CancellationToken ct = default)
        => await _db.CalendarEventParticipants.IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId && p.EventId == eventId && p.IsDeleted && employeeIds.Contains(p.EmployeeId))
            .ToListAsync(ct);

    public async Task AddGuestsAsync(IReadOnlyList<CalendarEventGuest> guests, CancellationToken ct = default)
        => await _db.CalendarEventGuests.AddRangeAsync(guests, ct);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CalendarEventGuest>>> GetGuestsForEventsAsync(
        Guid tenantId, IReadOnlyList<Guid> eventIds, CancellationToken ct = default)
    {
        var rows = await _db.CalendarEventGuests.AsNoTracking()
            .Where(g => g.TenantId == tenantId && eventIds.Contains(g.EventId!.Value))
            .OrderBy(g => g.CreatedAt)
            .ToListAsync(ct);
        return rows.GroupBy(g => g.EventId!.Value).ToDictionary(g => g.Key, g => (IReadOnlyList<CalendarEventGuest>)g.ToList());
    }

    public async Task<CalendarEventGuest?> GetTrackedGuestAsync(
        Guid tenantId, Guid eventId, string email, CancellationToken ct = default)
        => await _db.CalendarEventGuests.FirstOrDefaultAsync(
            g => g.TenantId == tenantId && g.EventId == eventId && g.Email == email, ct);

    public void RemoveGuest(CalendarEventGuest guest) => _db.CalendarEventGuests.Remove(guest);

    public async Task<IReadOnlyList<CalendarEvent>> GetInDateRangeForEmployeeAsync(
        Guid tenantId, Guid employeeId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        // CalendarEvent.CreatedById is a User id (set by AuditableEntityInterceptor from
        // ICurrentUser.UserId), not an Employee id - it cannot be compared to `employeeId`
        // directly. Resolve the employee's own User id first via a correlated subquery.
        var ownerUserId = _db.Employees.Where(emp => emp.TenantId == tenantId && emp.Id == employeeId).Select(emp => (Guid?)emp.UserId);

        return await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                        && !e.IsRecurrenceCancelled
                        && (e.RecurrenceParentId != null || e.Recurrence == CalendarRecurrences.None)
                        && e.StartDate <= to && e.EndDate >= from
                        // Owner OR participant - matches GetInDateRangeForCallerAsync's pattern.
                        // A participant-only check misses two real cases: a synced external event
                        // (CreatedById = the connecting user, never given a participant row) and a
                        // participant-less personal block ("Busy 2-3pm", no invitees). Both are
                        // real time on this employee's calendar and must count as a conflict when
                        // someone else checks their availability.
                        && (ownerUserId.Contains(e.CreatedById)
                            || _db.CalendarEventParticipants.Any(p => p.EventId == e.Id && p.EmployeeId == employeeId)))
            .OrderBy(e => e.StartDate)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetRecurringMastersForEmployeeAsync(
        Guid tenantId, Guid employeeId, DateTimeOffset to, CancellationToken ct = default)
    {
        var ownerUserId = _db.Employees.Where(emp => emp.TenantId == tenantId && emp.Id == employeeId).Select(emp => (Guid?)emp.UserId);

        return await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                        && e.Recurrence != CalendarRecurrences.None
                        && e.RecurrenceParentId == null
                        && e.StartDate <= to
                        && (ownerUserId.Contains(e.CreatedById)
                            || _db.CalendarEventParticipants.Any(p => p.EventId == e.Id && p.EmployeeId == employeeId)))
            .ToListAsync(ct);
    }

    public void Update(CalendarEvent calendarEvent) => _db.PersonalCalendarEvents.Update(calendarEvent);
    public void Remove(CalendarEvent calendarEvent) => _db.PersonalCalendarEvents.Remove(calendarEvent);

    public async Task<IReadOnlyList<CalendarEvent>> GetManualEventsUpdatedSinceForUserAsync(
        Guid tenantId, Guid userId, DateTimeOffset since, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.CreatedById == userId
                        && e.SourceType == CalendarEventSourceTypes.Manual
                        && e.Recurrence == CalendarRecurrences.None
                        && (e.UpdatedAt ?? e.CreatedAt) > since)
            // Ordered ascending so a caller that batches this result (CalendarSyncService.PushAsync)
            // processes oldest-changed-first and can derive a safe watermark from the last item in
            // whatever batch it actually pushes, instead of an arbitrary unordered cutoff.
            .OrderBy(e => e.UpdatedAt ?? e.CreatedAt)
            .ToListAsync(ct);

    public async Task RemoveHolidayEventsForYearAsync(Guid tenantId, int year, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents
            .Where(e => e.TenantId == tenantId
                        && e.SourceType == CalendarEventSourceTypes.Holiday
                        && e.ExternalSource == CalendarExternalSources.CountryHoliday
                        && e.StartDate.Year == year)
            .ExecuteDeleteAsync(ct);

    public async Task<IReadOnlyList<CalendarEvent>> ListBySourceTypeInRangeAsync(
        Guid tenantId, string sourceType, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
        => await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                        && e.SourceType == sourceType
                        && !e.IsDeleted
                        && !e.IsRecurrenceCancelled
                        && e.EventStatus != CalendarEventStatuses.Cancelled
                        && e.StartDate < to
                        && e.EndDate > from)
            .OrderBy(e => e.StartDate)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<DateOnly>> ListHolidayDatesAsync(Guid tenantId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var starts = await _db.PersonalCalendarEvents.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                        && e.SourceType == CalendarEventSourceTypes.Holiday
                        && e.StartDate >= start && e.StartDate < end)
            .Select(e => e.StartDate)
            .ToListAsync(ct);
        return starts.Select(s => DateOnly.FromDateTime(s.UtcDateTime)).Distinct().ToList();
    }
}
