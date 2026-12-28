using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MediatR;
using ONEVO.Api.Contracts.Attendance.Corrections;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.TimeAttendance.Commands.AttendanceCorrections;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.Queries.AttendanceCorrections;

namespace ONEVO.Api.Controllers.Tenant.Attendance;

[ApiController]
[Route("api/v1/attendance/corrections")]
[Authorize(Policy = "TenantPolicy")]
public sealed class AttendanceCorrectionsController(IMediator mediator) : ControllerBase
{
    [HttpPost("preview")]
    public async Task<IActionResult> Preview(
        [FromBody] RequestAttendanceCorrectionRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new PreviewAttendanceCorrectionCommand(
            request.WorkDate, request.CorrectionType, request.RequestedClockInAt,
            request.RequestedClockOutAt, ToInputBreaks(request.RequestedBreaks), request.Reason), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost]
    public async Task<IActionResult> RequestCorrection(
        [FromBody] RequestAttendanceCorrectionRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new RequestAttendanceCorrectionCommand(
            request.WorkDate, request.CorrectionType, request.RequestedClockInAt,
            request.RequestedClockOutAt, ToInputBreaks(request.RequestedBreaks), request.Reason), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>The caller's own clock-in and clock-out times to start a correction for <paramref name="workDate"/> with:
    /// the day's work hours, adjusted for approved leave.</summary>
    [HttpGet("suggested-times")]
    [ProducesResponseType<AttendanceCorrectionSuggestedTimesResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SuggestedTimes([FromQuery] DateOnly workDate, CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetSuggestedCorrectionTimesQuery(workDate), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("my")]
    public async Task<IActionResult> My(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status,
        [FromQuery] PagedRequest paging,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ListMyAttendanceCorrectionsQuery(from, to, status, paging), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("approvals")]
    [RequirePermission(PermissionCatalog.Attendance.Approve)]
    public async Task<IActionResult> Approvals(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ListAttendanceCorrectionApprovalsQuery(from, to, status), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Enters the clock-out a covered employee missed on an earlier day, without a request from them.</summary>
    [HttpPost("missed-clock-out")]
    [RequirePermission(PermissionCatalog.Attendance.Approve)]
    [ProducesResponseType<AttendanceCorrectionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> EnterMissedClockOut(
        [FromBody] EnterMissedClockOutRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new EnterMissedClockOutCommand(
            request.EmployeeId, request.WorkDate, request.ClockOutAt, request.Reason), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission(PermissionCatalog.Attendance.Approve)]
    public async Task<IActionResult> Approve(
        Guid id, [FromBody] ReviewAttendanceCorrectionRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new ApproveAttendanceCorrectionCommand(id, request.ReviewComment), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/reject")]
    [RequirePermission(PermissionCatalog.Attendance.Approve)]
    public async Task<IActionResult> Reject(
        Guid id, [FromBody] ReviewAttendanceCorrectionRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new RejectAttendanceCorrectionCommand(id, request.ReviewComment), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct = default)
    {
        var result = await mediator.Send(new CancelAttendanceCorrectionCommand(id), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    private static IReadOnlyList<AttendanceCorrectionInputBreak>? ToInputBreaks(
        IReadOnlyList<AttendanceCorrectionBreakRequest>? breaks)
        => breaks?.Select(x => new AttendanceCorrectionInputBreak(x.BreakStart, x.BreakEnd, x.BreakType)).ToArray();
}
