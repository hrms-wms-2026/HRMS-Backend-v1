using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Filters;
using ONEVO.Application.Features.DevPlatform.Audit.Commands.ExportPlatformAuditLogs;
using ONEVO.Application.Features.DevPlatform.Audit.DTOs;
using ONEVO.Application.Features.DevPlatform.Audit.Queries.ListPlatformAuditLogs;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.ExportSignInEvents;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Queries.ListSignInEvents;

namespace ONEVO.Api.Controllers.Admin.DevPlatform.Audit;

/// <summary>
/// Read-only view of the privileged-action audit trail (platform_audit_logs) and of the platform admin
/// sign-in events (platform_auth_events). There is no write, update or delete endpoint: audit rows are
/// written only by AuditingBehavior, sign-in events only by the sign-in flow.
/// </summary>
[ApiController]
[Route("admin/v1/audit-logs")]
[Authorize(Policy = "AdminPolicy")]
[RequirePlatformPermission(PlatformPermissionCatalog.AuditRead)]
public sealed class PlatformAuditLogsController : ControllerBase
{
    private readonly IMediator _mediator;

    public PlatformAuditLogsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        [FromQuery(Name = "actor_id")] Guid? actorId = null,
        [FromQuery(Name = "action")] string? auditAction = null,
        [FromQuery(Name = "target_type")] string? targetType = null,
        [FromQuery(Name = "target_id")] string? targetId = null,
        [FromQuery(Name = "tenant_id")] Guid? tenantId = null,
        [FromQuery] string? outcome = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new ListPlatformAuditLogsQuery(page, pageSize, actorId, auditAction, targetType, targetId, tenantId, outcome, from, to),
            ct);

        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The admin action log as a CSV file. Needs platform.audit.export as well as platform.audit.read, and writes
    /// an audit row for the download. 422 when more rows match than one file can hold.
    /// </summary>
    [HttpPost("export")]
    [RequirePlatformPermission(PlatformPermissionCatalog.AuditExport)]
    public async Task<IActionResult> Export([FromBody] ExportPlatformAuditLogsRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ExportPlatformAuditLogsCommand(
                request.ActorId, request.Action, request.TargetType, request.TargetId, request.TenantId,
                request.Outcome, request.From, request.To),
            ct);

        return result.IsSuccess
            ? File(result.Value!.File.Content, result.Value.File.ContentType, result.Value.File.FileName)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>The sign-in events as a CSV file. Same rules as the admin action log export.</summary>
    [HttpPost("sign-in-events/export")]
    [RequirePlatformPermission(PlatformPermissionCatalog.AuditExport)]
    public async Task<IActionResult> ExportSignInEvents([FromBody] ExportSignInEventsRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ExportSignInEventsCommand(request.EventType, request.Search, request.From, request.To), ct);

        return result.IsSuccess
            ? File(result.Value!.File.Content, result.Value.File.ContentType, result.Value.File.FileName)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Platform admin sign-in and access events, newest first, filtered and paged on the server.</summary>
    [HttpGet("sign-in-events")]
    public async Task<IActionResult> ListSignInEvents(
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        [FromQuery(Name = "event_type")] string? eventType = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ListSignInEventsQuery(page, pageSize, eventType, search, from, to), ct);

        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
