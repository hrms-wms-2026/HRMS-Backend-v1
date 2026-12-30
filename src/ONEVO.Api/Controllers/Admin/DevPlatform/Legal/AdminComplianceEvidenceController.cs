using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Audit.Common;
using ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportLegalAcceptances;
using ONEVO.Application.Features.DevPlatform.Compliance.Commands.ExportMonitoringConsents;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs;
using ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListLegalAcceptances;
using ONEVO.Application.Features.DevPlatform.Compliance.Queries.ListMonitoringConsents;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;

namespace ONEVO.Api.Controllers.Admin.DevPlatform.Legal;

/// <summary>
/// Evidence of what users agreed to, across all tenants: legal document acceptances and tray monitoring consents.
/// Read only. Each CSV export writes an audit row, and answers 422 when more rows match than one file can hold.
/// </summary>
[ApiController]
[Route("admin/v1/compliance")]
[Authorize(Policy = "AdminPolicy")]
[RequirePlatformPermission(PlatformPermissionCatalog.ComplianceRead)]
public sealed class AdminComplianceEvidenceController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminComplianceEvidenceController(IMediator mediator) => _mediator = mediator;

    /// <summary>Who accepted which version of a legal document, newest first.</summary>
    [HttpGet("acceptances")]
    public async Task<IActionResult> ListAcceptances(
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        [FromQuery(Name = "tenant_id")] Guid? tenantId = null,
        [FromQuery(Name = "document_type")] string? documentType = null,
        [FromQuery(Name = "document_version")] string? documentVersion = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new ListLegalAcceptancesQuery(page, pageSize, tenantId, documentType, documentVersion, search, from, to), ct);

        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("acceptances/export")]
    public async Task<IActionResult> ExportAcceptances(
        [FromBody] ExportLegalAcceptancesRequest request, CancellationToken ct)
        => Download(await _mediator.Send(
            new ExportLegalAcceptancesCommand(
                request.TenantId, request.DocumentType, request.DocumentVersion, request.Search, request.From, request.To),
            ct));

    /// <summary>Each time an employee agreed to tray monitoring and what they allowed, newest first.</summary>
    [HttpGet("monitoring-consents")]
    public async Task<IActionResult> ListMonitoringConsents(
        [FromQuery] int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 25,
        [FromQuery(Name = "tenant_id")] Guid? tenantId = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new ListMonitoringConsentsQuery(page, pageSize, tenantId, search, from, to), ct);

        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("monitoring-consents/export")]
    public async Task<IActionResult> ExportMonitoringConsents(
        [FromBody] ExportMonitoringConsentsRequest request, CancellationToken ct)
        => Download(await _mediator.Send(
            new ExportMonitoringConsentsCommand(request.TenantId, request.Search, request.From, request.To), ct));

    private IActionResult Download(Result<AuditLogExport> result)
        => result.IsSuccess
            ? File(result.Value!.File.Content, result.Value.File.ContentType, result.Value.File.FileName)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
}
