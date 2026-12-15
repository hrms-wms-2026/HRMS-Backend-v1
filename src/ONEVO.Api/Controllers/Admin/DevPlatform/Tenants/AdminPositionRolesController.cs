using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Filters;
using ONEVO.Application.Features.Auth.Permission.Commands.BackfillPositionRoles;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;

namespace ONEVO.Api.Controllers.Admin.DevPlatform.Tenants;

/// <summary>One-off backfill: gives people their position's access role (and removes a role their
/// position no longer grants). Call without <c>apply</c> first to read the report, then with
/// <c>apply=true</c>.</summary>
[ApiController]
[Authorize(Policy = "AdminPolicy")]
[Route("admin/v1/maintenance/position-roles")]
public sealed class AdminPositionRolesController : ControllerBase
{
    private readonly IMediator _mediator;

    public AdminPositionRolesController(IMediator mediator) => _mediator = mediator;

    [HttpPost("backfill")]
    [RequirePlatformPermission(PlatformPermissionCatalog.TenantsManage)]
    public async Task<IActionResult> Backfill([FromQuery] bool apply = false, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new BackfillPositionRolesCommand(apply), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
