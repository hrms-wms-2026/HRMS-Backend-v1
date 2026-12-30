using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.DTOs.Responses;
using ONEVO.Application.Features.Calendar.Helpers;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.Calendar.Services;
using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Calendar.Commands.CreateCalendarEvent;

public sealed class CreateCalendarEventCommandHandler(
    ICurrentUser currentUser,
    ICalendarEventRepository events,
    ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository employees,
    ICalendarNotificationSender notifications,
    ICalendarTimezoneResolver timezoneResolver,
    IUnitOfWork unitOfWork,
    CalendarMeetingGuard? meetingGuard = null)
    : IRequestHandler<CreateCalendarEventCommand, Result<CalendarEventItem>>
{
    public async Task<Result<CalendarEventItem>> Handle(CreateCalendarEventCommand request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<CalendarEventItem>.Forbidden();
        if (meetingGuard?.RefusesNewEvent(request.ParticipantEmployeeIds, request.GuestEmails, request.MeetingLink,
                request.PendingMeetingProvider) == true)
            return CalendarMeetingGuard.Refusal<CalendarEventItem>();

        if (request.EndDate < request.StartDate)
            return Result<CalendarEventItem>.Failure("End date cannot be before start date.", 400);

        if (string.IsNullOrWhiteSpace(request.Title))
            return Result<CalendarEventItem>.Failure("Title is required.", 400);

        if (request.Recurrence != CalendarRecurrences.None && string.IsNullOrWhiteSpace(request.RecurrenceRule))
            return Result<CalendarEventItem>.Failure("RecurrenceRule is required when Recurrence is not 'none'.", 400);

        if (!CalendarEventValidation.IsValidMeetingLink(request.MeetingLink))
            return Result<CalendarEventItem>.Failure("Meeting link must be a valid http(s) URL.", 400);

        var (guestEmails, invalidGuestEmail) = CalendarEventValidation.NormalizeGuestEmails(request.GuestEmails);
        if (invalidGuestEmail is not null)
            return Result<CalendarEventItem>.Failure($"'{invalidGuestEmail}' is not a valid email address.", 400);

        if (guestEmails.Count > CalendarEventValidation.MaxGuestsPerEvent)
            return Result<CalendarEventItem>.Failure($"An event can have at most {CalendarEventValidation.MaxGuestsPerEvent} guests.", 400);

        var tenantId = currentUser.TenantId;
        var hasPendingMeeting = !string.IsNullOrWhiteSpace(request.PendingMeetingProvider);

        return await unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var organizerTimezone = await timezoneResolver.ResolveForUserAsync(tenantId, currentUser.UserId, innerCt);
            var calendarEvent = new CalendarEvent
            {
                Id = SequentialGuid.NewId(), TenantId = tenantId, Title = request.Title.Trim(),
                Description = request.Description, StartDate = request.StartDate, EndDate = request.EndDate,
                SourceType = CalendarEventSourceTypes.Manual, IsAllDay = request.IsAllDay, Timezone = organizerTimezone,
                Location = request.Location, MeetingLink = request.MeetingLink,
                Color = request.Color, Recurrence = request.Recurrence, RecurrenceRule = request.RecurrenceRule
            };
            await events.AddAsync(calendarEvent, innerCt);
            var ics = CalendarEventIcs.For(calendarEvent.Id, calendarEvent.EndDate, calendarEvent.RecurrenceRule, DateTimeOffset.UtcNow, calendarEvent.Timezone);

            if (request.ParticipantEmployeeIds.Count > 0)
            {
                var participants = request.ParticipantEmployeeIds.Select(employeeId => new CalendarEventParticipant
                {
                    Id = SequentialGuid.NewId(), TenantId = tenantId, EventId = calendarEvent.Id, EmployeeId = employeeId,
                    ResponseStatus = CalendarEventParticipantStatuses.Pending
                }).ToList();
                await events.AddParticipantsAsync(participants, innerCt);

                var callerEmployee = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, innerCt);
                var organizerName = callerEmployee is null ? "Someone" : $"{callerEmployee.FirstName} {callerEmployee.LastName}";
                await notifications.NotifyParticipantsAddedAsync(
                    tenantId, calendarEvent.Title, calendarEvent.StartDate, calendarEvent.Location,
                    request.ParticipantEmployeeIds, organizerName, innerCt, sendInviteEmail: !hasPendingMeeting, ics: ics);
                await notifications.QueueIncidentEvaluationAsync(tenantId, request.ParticipantEmployeeIds, innerCt);
            }

            if (guestEmails.Count > 0)
            {
                await events.AddGuestsAsync(guestEmails.Select(email => new CalendarEventGuest
                {
                    Id = SequentialGuid.NewId(), TenantId = tenantId, EventId = calendarEvent.Id, Email = email
                }).ToList(), innerCt);

                // Guests have no account, so there is no in-app fallback the way participants get one
                // above - when a meeting is about to be attached, skip inviting them now entirely and
                // let NotifyMeetingLinkAddedAsync send their one invite once the join link exists.
                if (!hasPendingMeeting)
                {
                    var organizer = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, innerCt);
                    var guestOrganizerName = organizer is null ? "Someone" : $"{organizer.FirstName} {organizer.LastName}";
                    await notifications.NotifyGuestsAsync(
                        tenantId, calendarEvent.Title, calendarEvent.StartDate, calendarEvent.Location,
                        guestEmails, guestOrganizerName, calendarEvent.MeetingLink, innerCt, ics);
                }
            }

            await unitOfWork.SaveChangesAsync(innerCt);

            return Result<CalendarEventItem>.Success(new CalendarEventItem(
                calendarEvent.Id, calendarEvent.Title, calendarEvent.Description, calendarEvent.StartDate,
                calendarEvent.EndDate, calendarEvent.SourceType, calendarEvent.Color, calendarEvent.Recurrence,
                calendarEvent.IsAllDay, calendarEvent.Timezone, calendarEvent.EventStatus, calendarEvent.IsPrivate,
                calendarEvent.Location, calendarEvent.MeetingLink, calendarEvent.ExternalSource, (calendarEvent.CreatedById ?? Guid.Empty)));
        }, ct);
    }
}
