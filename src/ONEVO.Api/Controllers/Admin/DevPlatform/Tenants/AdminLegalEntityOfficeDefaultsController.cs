using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Filters;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using ONEVO.Application.Features.OrgStructure.Commands.BackfillLegalEntityOfficeDefaults;

namespace ONEVO.Api.Controllers.Admin.DevPlatform.Tenants;

/// <summary>One-off MTG-03 backfill: office defaults + default clock-in policy for existing legal
/// entities. Call without <c>apply</c> first to read the report, then with <c>apply=true</c>.</summary>
[ApiController]
[Authorize(Policy = "AdminPolicy")]
[Route("admin/v1/maintenance/legal-entity-office-defaults")]
public sealed class AdminLegalEntityOfficeDefaultsController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminLegalEntityOfficeDefaultsController(IMediator mediator) => _mediator = mediator;

    [HttpPost("backfill")]
    [RequirePlatformPermission(PlatformPermissionCatalog.TenantsManage)]
    public async Task<IActionResult> Backfill([FromQuery] bool apply = false, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new BackfillLegalEntityOfficeDefaultsCommand(apply), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
