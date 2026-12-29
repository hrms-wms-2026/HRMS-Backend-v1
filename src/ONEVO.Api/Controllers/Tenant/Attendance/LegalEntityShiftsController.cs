using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Contracts.Attendance.Shifts;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Application.Features.TimeAttendance.Shifts.Commands;
using ONEVO.Application.Features.TimeAttendance.Shifts.Queries;

namespace ONEVO.Api.Controllers.Tenant.Attendance;

/// <summary>Shifts of one company. Who may do what depends on company-wide coverage, not only on a permission code, so the
/// handlers check it (IShiftAccess): HR manages, managers see the people they manage.</summary>
[ApiController]
[Route("api/v1/attendance/legal-entities/{legalEntityId:guid}/shifts")]
[Authorize(Policy = "TenantPolicy")]
public class LegalEntityShiftsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid legalEntityId, CancellationToken ct) =>
        Reply(await mediator.Send(new ListShiftsQuery(legalEntityId), ct));

    [HttpPost]
    public async Task<IActionResult> Create(Guid legalEntityId, [FromBody] CreateShiftRequest request, CancellationToken ct) =>
        Reply(await mediator.Send(new CreateShiftCommand(
            legalEntityId, request.Name, request.Colour,
            new ShiftHoursInput(request.Start, request.End, request.BreakMinutes), request.IsActive), ct));

    [HttpPut("{shiftId:guid}")]
    public async Task<IActionResult> Update(
        Guid legalEntityId, Guid shiftId, [FromBody] UpdateShiftRequest request, CancellationToken ct) =>
        Reply(await mediator.Send(new UpdateShiftCommand(
            legalEntityId, shiftId, request.Name, request.Colour, request.IsActive,
            request.Hours is { } h ? new ShiftHoursChange(h.From, h.Start, h.End, h.BreakMinutes) : null), ct));

    [HttpPost("{shiftId:guid}/activate")]
    public async Task<IActionResult> Activate(Guid legalEntityId, Guid shiftId, CancellationToken ct) =>
        Reply(await mediator.Send(new SetShiftActiveCommand(legalEntityId, shiftId, true), ct));

    [HttpPost("{shiftId:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid legalEntityId, Guid shiftId, CancellationToken ct) =>
        Reply(await mediator.Send(new SetShiftActiveCommand(legalEntityId, shiftId, false), ct));

    /// <summary>The days from..to (at most 31; this week when left out), one page of people.</summary>
    [HttpGet("week")]
    public async Task<IActionResult> Week(
        Guid legalEntityId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? search, [FromQuery] Guid? departmentId,
        [FromQuery] Guid? shiftId, [FromQuery] bool companyHours = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetShiftWeekQuery(legalEntityId, from, to, search, departmentId, page, pageSize, shiftId, companyHours), ct));

    [HttpGet("people")]
    public async Task<IActionResult> People(Guid legalEntityId, CancellationToken ct) =>
        Reply(await mediator.Send(new ListShiftPeopleQuery(legalEntityId), ct));

    [HttpPost("assignments/preview")]
    public async Task<IActionResult> Preview(
        Guid legalEntityId, [FromBody] PreviewShiftAssignmentRequest request, CancellationToken ct) =>
        Reply(await mediator.Send(new PreviewShiftAssignmentCommand(
            legalEntityId, request.ShiftId, request.WorkingDays ?? [], request.StartsOn, request.EndsOn, request.EmployeeIds ?? []), ct));

    /// <summary>409 with the ids of the people whose schedule changed since the preview; nothing is saved then.</summary>
    [HttpPost("assignments")]
    public async Task<IActionResult> Assign(Guid legalEntityId, [FromBody] AssignShiftRequest request, CancellationToken ct)
    {
        var result = await mediator.Send(new AssignShiftCommand(
            legalEntityId, request.ShiftId, request.WorkingDays ?? [], request.StartsOn, request.EndsOn,
            (request.Employees ?? []).Select(e => new ShiftAssignmentRow(
                e.EmployeeId, e.Version, e.Change,
                (e.Days ?? []).Select(d => new ShiftDayEdit(d.Date, d.ShiftId)).ToList())).ToList()), ct);
        return result is { IsSuccess: true, Value.Saved: false } ? Conflict(result.Value) : Reply(result);
    }

    [HttpPut("employees/{employeeId:guid}/days/{date}")]
    public async Task<IActionResult> SetDay(
        Guid legalEntityId, Guid employeeId, DateOnly date, [FromBody] SetShiftDayRequest request, CancellationToken ct) =>
        Reply(await mediator.Send(new SetShiftDayCommand(legalEntityId, employeeId, date, request.ShiftId), ct));

    [HttpDelete("employees/{employeeId:guid}/days/{date}")]
    public async Task<IActionResult> ClearDay(Guid legalEntityId, Guid employeeId, DateOnly date, CancellationToken ct) =>
        Reply(await mediator.Send(new ClearShiftDayCommand(legalEntityId, employeeId, date), ct));

    [HttpGet("employees/{employeeId:guid}/history")]
    public async Task<IActionResult> History(Guid legalEntityId, Guid employeeId, CancellationToken ct) =>
        Reply(await mediator.Send(new GetShiftHistoryQuery(legalEntityId, employeeId), ct));

    private IActionResult Reply<T>(Result<T> result) =>
        !result.IsSuccess ? Problem(result.Error, statusCode: result.StatusCode ?? 400)
        : result.Value is Unit ? NoContent()
        : Ok(result.Value);
}
