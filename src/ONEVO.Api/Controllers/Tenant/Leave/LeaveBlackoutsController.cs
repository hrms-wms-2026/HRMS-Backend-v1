using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Contracts.Leave.Blackouts;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Features.Leave.Blackout.Commands.CreateLeaveBlackout;
using ONEVO.Application.Features.Leave.Blackout.Commands.DeactivateLeaveBlackout;
using ONEVO.Application.Features.Leave.Blackout.Commands.UpdateLeaveBlackout;
using ONEVO.Application.Features.Leave.Blackout.Queries.GetLeaveBlackoutCalendar;
using ONEVO.Application.Features.Leave.Blackout.Queries.GetLeaveBlackoutImpact;
using ONEVO.Application.Features.Leave.Blackout.Queries.ListLeaveBlackouts;

namespace ONEVO.Api.Controllers.Tenant.Leave;

/// <summary>
/// Company blackout days (MTG-12): set once by HR, they warn employees and approvers but never block a request
/// (DEC-130). Managed with the same permission as leave policies (leave:manage); readable by anyone who can
/// request leave.
/// </summary>
[ApiController]
[Route("api/v1/leave/blackouts")]
[Authorize(Policy = "TenantPolicy")]
public class LeaveBlackoutsController : ControllerBase
{
    private readonly IMediator _mediator;

    public LeaveBlackoutsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>List blackouts. status = active (default) | inactive | all; inactive ones need leave:manage.</summary>
    [HttpGet]
    [RequireAnyPermission(PermissionCatalog.Leave.Read, PermissionCatalog.Leave.ReadOwn, PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> List([FromQuery] string? status = null, [FromQuery] bool upcoming = false, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ListLeaveBlackoutsQuery(status, upcoming), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Approved and pending requests a blackout with these dates and scope would overlap (DEC-131).</summary>
    [HttpGet("impact")]
    [RequirePermission(PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> Impact(
        [FromQuery] DateOnly start,
        [FromQuery] DateOnly end,
        [FromQuery] Guid[]? legalEntityIds = null,
        [FromQuery] Guid[]? departmentIds = null,
        [FromQuery] Guid[]? leaveTypeIds = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetLeaveBlackoutImpactQuery(start, end, legalEntityIds, departmentIds, leaveTypeIds), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Blackouts that apply to the signed-in employee between two dates, for the date picker.</summary>
    [HttpGet("calendar")]
    [RequireAnyPermission(PermissionCatalog.Leave.Read, PermissionCatalog.Leave.ReadOwn, PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> Calendar(
        [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? leaveTypeId = null, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetLeaveBlackoutCalendarQuery(from, to, leaveTypeId), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost]
    [RequirePermission(PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> Create([FromBody] SaveLeaveBlackoutRequest request, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CreateLeaveBlackoutCommand(
            request.Name, request.StartDate, request.EndDate, request.Reason,
            request.LegalEntityIds, request.DepartmentIds, request.LeaveTypeIds), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPut("{blackoutId:guid}")]
    [RequirePermission(PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> Update(Guid blackoutId, [FromBody] SaveLeaveBlackoutRequest request, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new UpdateLeaveBlackoutCommand(
            blackoutId, request.Name, request.StartDate, request.EndDate, request.Reason,
            request.LegalEntityIds, request.DepartmentIds, request.LeaveTypeIds), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Stops the blackout warning everywhere at once, including on requests already pending.</summary>
    [HttpPost("{blackoutId:guid}/deactivate")]
    [RequirePermission(PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> Deactivate(Guid blackoutId, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new DeactivateLeaveBlackoutCommand(blackoutId), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
