using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Filters;
using ONEVO.Application.Features.DevPlatform.Audit.DTOs;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using ONEVO.Application.Features.DevPlatform.Tenancy.Commands.ExportTenantAuditLog;
using ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenantAuditLog;

namespace ONEVO.Api.Controllers.Admin.DevPlatform.Tenants;

[ApiController]
[Route("admin/v1/tenants/{tenantId:guid}/audit-log")]
[Authorize(Policy = "AdminPolicy")]
[RequirePlatformPermission(PlatformPermissionCatalog.AuditRead)]
public sealed class AdminTenantAuditLogController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminTenantAuditLogController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List(
        Guid tenantId,
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ListTenantAuditLogQuery(tenantId, page, pageSize, search, from, to), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// This tenant's audit log as a CSV file. Needs platform.audit.export as well as platform.audit.read, and writes
    /// an audit row for the download. 422 when more rows match than one file can hold.
    /// </summary>
    [HttpPost("export")]
    [RequirePlatformPermission(PlatformPermissionCatalog.AuditExport)]
    public async Task<IActionResult> Export(
        Guid tenantId, [FromBody] ExportTenantAuditLogRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ExportTenantAuditLogCommand(tenantId, request.Search, request.From, request.To), ct);

        return result.IsSuccess
            ? File(result.Value!.File.Content, result.Value.File.ContentType, result.Value.File.FileName)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
