using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.CreatePlatformRole;

public sealed record CreatePlatformRoleCommand(string Name, string? Description, IReadOnlyList<string> Permissions)
    : IRequest<Result<PlatformRoleDetailResponse>>, IAuditedCommand<Result<PlatformRoleDetailResponse>>
{
    public AuditEntry DescribeAudit(Result<PlatformRoleDetailResponse>? response) => AuditEntry.For(
        "platform_role.created", "platform_role", response?.Value?.Id, null, new { Name, Permissions });
}
