using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Contracts.Leave.Requests;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Features.Leave.Cancellation.Commands;
using ONEVO.Application.Features.Leave.Request.Commands.SubmitLeaveRequest;
using ONEVO.Application.Features.Leave.Request.Commands.UploadLeaveDocument;
using ONEVO.Application.Features.Leave.Request.Queries.ListMyLeaveRequests;
using ONEVO.Application.Features.Leave.Request.Queries.PreviewSubmitLeaveRequest;

namespace ONEVO.Api.Controllers.Tenant.Leave;

[ApiController]
[Route("api/v1/leave/requests")]
[Authorize(Policy = "TenantPolicy")]
public sealed class LeaveRequestsController : ControllerBase
{
    private readonly IMediator _mediator;

    public LeaveRequestsController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    [RequirePermission(PermissionCatalog.Leave.ReadOwn)]
    public async Task<IActionResult> Submit([FromBody] SubmitLeaveRequestRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new SubmitLeaveRequestCommand(
            null,
            request.LeaveTypeId,
            request.StartAt,
            request.EndAt,
            request.Reason,
            request.FileRecordIds ?? [],
            false,
            request.Cover), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>The caller's tasks due in a period, the covers they gave, and who can't be picked to cover.</summary>
    [HttpGet("cover-options")]
    [RequirePermission(PermissionCatalog.Leave.ReadOwn)]
    [ProducesResponseType(typeof(ONEVO.Application.Features.Leave.Covering.TaskCoverOptionsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CoverOptions(
        [FromQuery] DateTimeOffset startAt, [FromQuery] DateTimeOffset endAt, [FromQuery] Guid? requestId, CancellationToken ct)
    {
        var result = await _mediator.Send(new ONEVO.Application.Features.Leave.Covering.GetTaskCoverOptionsQuery(startAt, endAt, requestId), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Picks cover for tasks nobody covers yet, on the caller's own request.</summary>
    [HttpPost("{requestId:guid}/cover")]
    [RequirePermission(PermissionCatalog.Leave.ReadOwn)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChooseCover(Guid requestId, [FromBody] ChooseTaskCoverRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new ONEVO.Application.Features.Leave.Covering.ChooseTaskCoverCommand(requestId, request.Picks, request.Replacements), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("documents")]
    [RequestSizeLimit(25_000_000)]
    public async Task<IActionResult> UploadDocument(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return Problem("A file is required.", statusCode: 400);

        await using var stream = file.OpenReadStream();
        var result = await _mediator.Send(new UploadLeaveDocumentCommand(file.FileName, file.ContentType, stream), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("preview")]
    [RequirePermission(PermissionCatalog.Leave.ReadOwn)]
    public async Task<IActionResult> Preview([FromBody] SubmitLeaveRequestRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new PreviewSubmitLeaveRequestQuery(
            null,
            request.LeaveTypeId,
            request.StartAt,
            request.EndAt,
            request.Reason,
            request.FileRecordIds ?? [],
            false), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("on-behalf")]
    [RequirePermission(PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> SubmitOnBehalf([FromBody] SubmitLeaveRequestOnBehalfRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new SubmitLeaveRequestCommand(
            request.EmployeeId,
            request.LeaveTypeId,
            request.StartAt,
            request.EndAt,
            request.Reason,
            request.FileRecordIds ?? [],
            true,
            request.Cover), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("my")]
    [RequirePermission(PermissionCatalog.Leave.ReadOwn)]
    public async Task<IActionResult> ListMine(
        [FromQuery] string? status,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        [FromQuery] Guid? leaveTypeId,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new ListMyLeaveRequestsQuery(status, fromDate, toDate, leaveTypeId), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{requestId:guid}/cancel")]
    [RequireAnyPermission(PermissionCatalog.Leave.ReadOwn, PermissionCatalog.Leave.Manage)]
    public async Task<IActionResult> Cancel(
        Guid requestId,
        [FromBody] CancelLeaveRequestRequest? request,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new CancelLeaveRequestCommand(
            requestId,
            request?.Reason,
            request?.EffectiveDate,
            request?.ExpectedVersion), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
