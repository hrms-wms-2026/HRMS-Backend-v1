using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Contracts.Calendar;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Features.Calendar.Commands.AddCalendarEventGuests;
using ONEVO.Application.Features.Calendar.Commands.AddCalendarEventParticipants;
using ONEVO.Application.Features.Calendar.Commands.CancelRecurringOccurrence;
using ONEVO.Application.Features.Calendar.Commands.ConfirmEventMeetingCleanup;
using ONEVO.Application.Features.Calendar.Commands.CreateCalendarEvent;
using ONEVO.Application.Features.Calendar.Commands.CreateEventMeeting;
using ONEVO.Application.Features.Calendar.Commands.DeleteCalendarEvent;
using ONEVO.Application.Features.Calendar.Commands.DisconnectCalendarConnection;
using ONEVO.Application.Features.Calendar.Commands.EditRecurringOccurrence;
using ONEVO.Application.Features.Calendar.Commands.RemoveCalendarEventGuest;
using ONEVO.Application.Features.Calendar.Commands.RemoveCalendarEventParticipant;
using ONEVO.Application.Features.Calendar.Commands.RemoveEventMeeting;
using ONEVO.Application.Features.Calendar.Commands.RespondToCalendarEvent;
using ONEVO.Application.Features.Calendar.Commands.RetryEventMeeting;
using ONEVO.Application.Features.Calendar.Commands.StartCalendarConnection;
using ONEVO.Application.Features.Calendar.Commands.SyncHolidayCalendar;
using ONEVO.Application.Features.Calendar.Commands.TriggerCalendarSync;
using ONEVO.Application.Features.Calendar.Commands.UpdateCalendarConnection;
using ONEVO.Application.Features.Calendar.Commands.UpdateCalendarEvent;
using ONEVO.Application.Features.Calendar.Commands.UpdateHolidayCalendarSettings;
using ONEVO.Application.Features.Calendar.Queries.CheckCalendarConflicts;
using ONEVO.Application.Features.Calendar.Queries.GetCalendarEvents;
using ONEVO.Application.Features.Calendar.Queries.GetEligibleNominees;
using ONEVO.Application.Features.Calendar.Queries.GetEventMeeting;
using ONEVO.Application.Features.Calendar.Queries.GetEventMeetingAttendance;
using ONEVO.Application.Features.Calendar.Queries.GetHolidayCalendarSettings;
using ONEVO.Application.Features.Calendar.Queries.GetMyCalendarConnections;
using ONEVO.Application.Features.Calendar.Queries.GetMyEffectiveTimezone;

namespace ONEVO.Api.Controllers.Tenant.Calendar;

[ApiController]
[Route("api/v1/calendar")]
[Authorize(Policy = "TenantPolicy")]
public class CalendarController : ControllerBase
{
    private readonly IMediator _mediator;

    public CalendarController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> GetEvents([FromQuery] DateTimeOffset from, [FromQuery] DateTimeOffset to,
        [FromQuery] Guid? forEmployeeId, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetCalendarEventsQuery(from, to, forEmployeeId), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> Create([FromBody] CreateCalendarEventRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new CreateCalendarEventCommand(
            request.Title, request.Description, request.StartDate, request.EndDate, request.IsAllDay,
            request.Location, request.MeetingLink, request.Color, request.Recurrence,
            request.ParticipantEmployeeIds, request.RecurrenceRule, request.GuestEmails,
            request.PendingMeetingProvider), ct);

        return result.IsSuccess
            ? StatusCode(201, result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateCalendarEventRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new UpdateCalendarEventCommand(
            id, request.Title, request.Description, request.StartDate, request.EndDate, request.IsAllDay,
            request.Location, request.MeetingLink, request.Color, request.Recurrence), ct);

        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DeleteCalendarEventCommand(id), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPut("{id:guid}/occurrence")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> EditOccurrence(Guid id, [FromBody] EditRecurringOccurrenceRequest request, CancellationToken ct)
    {
        if (!Enum.TryParse<RecurrenceEditScope>(request.Scope, ignoreCase: true, out var scope))
            return Problem("Invalid scope. Expected 'ThisEventOnly' or 'AllEvents'.", statusCode: 400);

        var result = await _mediator.Send(new EditRecurringOccurrenceCommand(
            id, request.OriginalStart, scope, request.Title, request.Description, request.StartDate,
            request.EndDate, request.IsAllDay, request.Location, request.MeetingLink, request.Color), ct);

        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("{id:guid}/occurrence")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> CancelOccurrence(Guid id, [FromQuery] DateTimeOffset originalStart, CancellationToken ct)
    {
        var result = await _mediator.Send(new CancelRecurringOccurrenceCommand(id, originalStart), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/meeting")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> CreateMeeting(Guid id, [FromBody] CreateEventMeetingRequestModel request, CancellationToken ct)
    {
        var result = await _mediator.Send(new CreateEventMeetingCommand(id, request.Provider, request.InvitesHeldBack), ct);
        return result.IsSuccess
            ? Ok(new CreateEventMeetingResponseModel(result.Value!.JoinUrl))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("{id:guid}/meeting")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> RemoveMeeting(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new RemoveEventMeetingCommand(id), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{id:guid}/meeting")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> GetMeeting(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetEventMeetingQuery(id), ct);
        return result.IsSuccess
            ? Ok(new EventMeetingStatusViewModel(result.Value!.Status, result.Value.Provider, result.Value.JoinUrl, result.Value.FailureReason))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/meeting/retry")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> RetryMeeting(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new RetryEventMeetingCommand(id), ct);
        return result.IsSuccess
            ? Ok(new CreateEventMeetingResponseModel(result.Value!.JoinUrl))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/meeting/confirm-cleanup")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> ConfirmMeetingCleanup(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new ConfirmEventMeetingCleanupCommand(id), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{id:guid}/meeting/attendance")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> GetMeetingAttendance(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetEventMeetingAttendanceQuery(id), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/respond")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> Respond(Guid id, [FromBody] RespondToCalendarEventRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new RespondToCalendarEventCommand(id, request.ResponseStatus, request.Reason, request.NomineeEmployeeId), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/participants")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> AddParticipants(Guid id, [FromBody] AddCalendarEventParticipantsRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new AddCalendarEventParticipantsCommand(id, request.EmployeeIds), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("{id:guid}/participants/{employeeId:guid}")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> RemoveParticipant(Guid id, Guid employeeId, CancellationToken ct)
    {
        var result = await _mediator.Send(new RemoveCalendarEventParticipantCommand(id, employeeId), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/guests")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> AddGuests(Guid id, [FromBody] AddCalendarEventGuestsRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new AddCalendarEventGuestsCommand(id, request.Emails), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("{id:guid}/guests")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> RemoveGuest(Guid id, [FromQuery] string email, CancellationToken ct)
    {
        var result = await _mediator.Send(new RemoveCalendarEventGuestCommand(id, email), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{id:guid}/eligible-nominees")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> GetEligibleNominees(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetEligibleNomineesQuery(id), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("my-timezone")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> GetMyTimezone(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetMyEffectiveTimezoneQuery(), ct);
        return result.IsSuccess
            ? Ok(new MyEffectiveTimezoneViewModel(result.Value!.Timezone))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("check-conflicts")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> CheckConflicts([FromBody] CheckCalendarConflictsRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new CheckCalendarConflictsQuery(request.ParticipantEmployeeIds, request.StartDate, request.EndDate,
            request.IsAllDay, request.TimeZone, request.ExcludeMeetingSeriesId), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("connections")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> GetConnections(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetMyCalendarConnectionsQuery(), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("holiday-settings")]
    [RequirePermission(PermissionCatalog.Calendar.Admin)]
    public async Task<IActionResult> GetHolidaySettings(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetHolidayCalendarSettingsQuery(), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("connections/{provider}/connect")]
    [RequirePermission(PermissionCatalog.Calendar.Read)]
    public async Task<IActionResult> Connect(string provider, CancellationToken ct)
    {
        var result = await _mediator.Send(new StartCalendarConnectionCommand(provider), ct);
        return result.IsSuccess
            ? Ok(new StartCalendarConnectionResponseModel(result.Value!.AuthorizeUrl))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPut("connections/{id:guid}")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> UpdateConnection(Guid id, [FromBody] UpdateCalendarConnectionRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new UpdateCalendarConnectionCommand(id, request.SyncDirection), ct);
        return result.IsSuccess
            ? Ok(result.Value!.ToViewModel())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("connections/{id:guid}")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> DisconnectConnection(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DisconnectCalendarConnectionCommand(id), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPut("holiday-settings/{id:guid}")]
    [RequirePermission(PermissionCatalog.Calendar.Admin)]
    public async Task<IActionResult> UpdateHolidaySettings(Guid id, [FromBody] UpdateHolidayCalendarSettingsRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new UpdateHolidayCalendarSettingsCommand(id, request.OverrideCountryCode, request.HolidaySyncEnabled), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("connections/{id:guid}/sync")]
    [RequirePermission(PermissionCatalog.Calendar.Write)]
    public async Task<IActionResult> TriggerSync(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new TriggerCalendarSyncCommand(id), ct);
        return result.IsSuccess
            ? Ok()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("holiday-settings/{id:guid}/sync")]
    [RequirePermission(PermissionCatalog.Calendar.Admin)]
    public async Task<IActionResult> SyncHolidaySettings(Guid id, [FromQuery] int year, CancellationToken ct)
    {
        var result = await _mediator.Send(new SyncHolidayCalendarCommand(id, year), ct);
        return result.IsSuccess
            ? NoContent()
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
