using MediatR;
using ONEVO.Application.Common.Helpers;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.DTOs.Responses;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.Calendar.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Meetings.Contracts;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Meetings.Services;
using ONEVO.Domain.Features.Calendar.Entities;

namespace ONEVO.Application.Features.Calendar.Queries.GetCalendarEvents;

public sealed class GetCalendarEventsQueryHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    ICalendarEventRepository events,
    ICalendarRecurrenceExpander expander,
    MeetingCalendarProjection? meetings = null,
    IMeetingDelegateRepository? delegates = null,
    IDateTimeProvider? clock = null)
    : IRequestHandler<GetCalendarEventsQuery, Result<CalendarEventsResponse>>
{
    private static readonly Guid OccurrenceIdNamespace = Guid.Parse("6f1f9b2a-6c1e-4b7a-9c2e-8f6a1d2b3c4d");

    public async Task<Result<CalendarEventsResponse>> Handle(GetCalendarEventsQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<CalendarEventsResponse>.Forbidden();

        var tenantId = currentUser.TenantId;
        var employee = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        // Whose calendar this is: the caller's, or a principal's for their active delegate.
        var subjectUserId = currentUser.UserId;
        if (request.ForEmployeeId is Guid forId && forId != employee?.Id)
        {
            var principal = employee is not null && delegates is not null && clock is not null
                && await delegates.IsActiveDelegateAsync(tenantId, forId, employee.Id, clock.UtcNow, ct)
                    ? await employees.GetByIdAsync(tenantId, forId, ct)
                    : null;
            if (principal is null)
                return Result<CalendarEventsResponse>.Failure("You cannot see this person's calendar.", 403, MeetingErrorCodes.DelegateRequired);
            employee = principal;
            subjectUserId = principal.UserId;
        }

        var realRows = await events.GetInDateRangeForCallerAsync(
            tenantId, subjectUserId, employee?.Id, request.From, request.To, ct);

        var participantsByEvent = await events.GetParticipantsForEventsAsync(tenantId, realRows.Select(e => e.Id).ToList(), ct);
        var guestsByEvent = await events.GetGuestsForEventsAsync(tenantId, realRows.Select(e => e.Id).ToList(), ct);

        var items = new List<CalendarEventItem>();
        foreach (var e in realRows)
        {
            var participants = participantsByEvent.TryGetValue(e.Id, out var p)
                ? await ResolveParticipantSummariesAsync(p, tenantId, ct)
                : [];
            items.Add(new CalendarEventItem(
                e.Id, e.Title, e.Description, e.StartDate, e.EndDate, e.SourceType, e.Color,
                e.Recurrence, e.IsAllDay, e.Timezone, e.EventStatus, e.IsPrivate, e.Location,
                e.MeetingLink, e.ExternalSource, (e.CreatedById ?? Guid.Empty), Participants: participants,
                Guests: GuestSummaries(guestsByEvent, e.Id)));
        }

        var masters = await events.GetRecurringMastersForCallerAsync(tenantId, subjectUserId, employee?.Id, request.To, ct);

        foreach (var master in masters)
        {
            var children = await events.GetChildrenForMasterAsync(tenantId, master.Id, ct);
            var occurrenceStarts = expander.Expand(master.RecurrenceRule!, master.StartDate, request.From, request.To);
            var duration = master.EndDate - master.StartDate;

            var masterParticipantsByEvent = await events.GetParticipantsForEventsAsync(tenantId, [master.Id], ct);
            var masterGuests = GuestSummaries(await events.GetGuestsForEventsAsync(tenantId, [master.Id], ct), master.Id);
            var masterParticipants = masterParticipantsByEvent.TryGetValue(master.Id, out var mp)
                ? await ResolveParticipantSummariesAsync(mp, tenantId, ct)
                : [];

            foreach (var occurrenceStart in occurrenceStarts)
            {
                var overridden = children.Any(c => c.RecurrenceOriginalStart == occurrenceStart);
                if (overridden)
                    continue; // a detached row is already in realRows; a cancellation is never shown

                var occurrenceId = DeterministicGuid.Create(OccurrenceIdNamespace, $"{master.Id:N}|{occurrenceStart:O}");
                items.Add(new CalendarEventItem(
                    occurrenceId, master.Title, master.Description, occurrenceStart, occurrenceStart + duration,
                    master.SourceType, master.Color, master.Recurrence, master.IsAllDay, master.Timezone,
                    master.EventStatus, master.IsPrivate, master.Location, master.MeetingLink,
                    master.ExternalSource, (master.CreatedById ?? Guid.Empty),
                    IsRecurringOccurrence: true, RecurrenceMasterId: master.Id, OriginalStart: occurrenceStart,
                    Participants: masterParticipants, Guests: masterGuests));
            }
        }

        // Task meetings (meetings Phase 2) sit next to calendar events, and count for the conflict flags (spec 5.9).
        if (meetings is not null && employee is not null)
            items.AddRange(await meetings.ListAsync(tenantId, employee.Id, request.From, request.To, ct));

        var organizerNames = new Dictionary<Guid, string?>();
        foreach (var creatorId in items.Select(i => i.CreatedById).Distinct())
        {
            var organizer = creatorId == subjectUserId ? employee : await employees.GetDefaultForUserAsync(tenantId, creatorId, ct);
            organizerNames[creatorId] = organizer is null ? null : $"{organizer.FirstName} {organizer.LastName}";
        }

        var withConflictFlags = items.Select(item => item with
        {
            HasConflict = items.Any(other => other.Id != item.Id && other.StartDate < item.EndDate && item.StartDate < other.EndDate),
            IsOrganizer = item.CreatedById == subjectUserId,
            OrganizerName = organizerNames[item.CreatedById]
        }).ToList();

        return Result<CalendarEventsResponse>.Success(new CalendarEventsResponse(withConflictFlags.OrderBy(i => i.StartDate).ToList()));
    }

    private static IReadOnlyList<CalendarEventGuestSummary> GuestSummaries(
        IReadOnlyDictionary<Guid, IReadOnlyList<CalendarEventGuest>> guestsByEvent, Guid eventId)
        => guestsByEvent.TryGetValue(eventId, out var guests) ? guests.Select(g => new CalendarEventGuestSummary(g.Email)).ToList() : [];

    private async Task<IReadOnlyList<CalendarEventParticipantSummary>> ResolveParticipantSummariesAsync(
        IReadOnlyList<CalendarEventParticipant> participants, Guid tenantId, CancellationToken ct)
    {
        var summaries = new List<CalendarEventParticipantSummary>();
        foreach (var p in participants)
        {
            var employee = await employees.GetByIdAsync(tenantId, p.EmployeeId, ct);
            summaries.Add(new CalendarEventParticipantSummary(
                p.EmployeeId, employee is null ? "Unknown" : $"{employee.FirstName} {employee.LastName}", p.ResponseStatus));
        }
        return summaries;
    }
}
