using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.Calendar.Services;
using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Calendar.Commands.CancelRecurringOccurrence;

public sealed class CancelRecurringOccurrenceCommandHandler(
    ICurrentUser currentUser,
    ICalendarEventRepository events,
    ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository employees,
    ICalendarNotificationSender notifications,
    IUnitOfWork unitOfWork)
    : IRequestHandler<CancelRecurringOccurrenceCommand, Result>
{
    public async Task<Result> Handle(CancelRecurringOccurrenceCommand request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result.Forbidden();

        var tenantId = currentUser.TenantId;
        var master = await events.GetTrackedByIdForTenantAsync(tenantId, request.MasterId, ct);
        if (master is null)
            return Result.NotFound("Calendar event not found.");

        if (master.RecurrenceParentId != null || master.Recurrence == CalendarRecurrences.None)
            return Result.Failure("This event is not a recurring series.", 400);

        if (master.CreatedById != currentUser.UserId)
            return Result.Forbidden("Only the series creator can cancel an occurrence.");

        var child = await events.GetTrackedChildByOriginalStartAsync(tenantId, master.Id, request.OriginalStart, ct);
        if (child is null)
        {
            child = new CalendarEvent
            {
                Id = SequentialGuid.NewId(), TenantId = tenantId, RecurrenceParentId = master.Id,
                RecurrenceOriginalStart = request.OriginalStart, IsRecurrenceCancelled = true,
                Title = master.Title, StartDate = request.OriginalStart,
                EndDate = request.OriginalStart + (master.EndDate - master.StartDate),
                SourceType = master.SourceType, Recurrence = CalendarRecurrences.None
            };
            await events.AddAsync(child, ct);
        }
        else
        {
            child.IsRecurrenceCancelled = true;
            events.Update(child);
        }

        // The sender only stages outbox rows, so they must be staged before the save that writes them.
        var participantsByEvent = await events.GetParticipantsForEventsAsync(tenantId, [master.Id], ct);
        var participantEmployeeIds = participantsByEvent.TryGetValue(master.Id, out var p) ? p.Select(x => x.EmployeeId).ToList() : [];
        var guestEmails = await CalendarEventAudience.GuestEmailsAsync(events, tenantId, master.Id, ct);
        if (participantEmployeeIds.Count > 0 || guestEmails.Count > 0)
        {
            var callerEmployee = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
            var organizerName = callerEmployee is null ? "Someone" : $"{callerEmployee.FirstName} {callerEmployee.LastName}";
            if (participantEmployeeIds.Count > 0)
                await notifications.NotifyEventCancelledAsync(tenantId, master.Title, participantEmployeeIds, organizerName, ct);
            // Only that occurrence is cancelled in the recipients' calendars: the .ics addresses it by RECURRENCE-ID.
            var ics = CalendarEventIcs.For(master.Id, request.OriginalStart + (master.EndDate - master.StartDate), master.RecurrenceRule, DateTimeOffset.UtcNow, master.Timezone)
                with { RecurrenceId = request.OriginalStart };
            await notifications.EmailEventChangedAsync(tenantId, CalendarEventEmailKinds.Cancelled, ics, master.Title, request.OriginalStart,
                master.Location, null, participantEmployeeIds, guestEmails, organizerName, ct);
        }
        await notifications.QueueIncidentEvaluationAsync(tenantId, participantEmployeeIds, ct);

        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }
}
