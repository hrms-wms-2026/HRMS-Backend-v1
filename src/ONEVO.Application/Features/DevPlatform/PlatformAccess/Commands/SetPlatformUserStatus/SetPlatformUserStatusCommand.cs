using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.SetPlatformUserStatus;

/// <summary>Turns a platform admin's access off or on again. The caller can never target themselves.</summary>
public sealed record SetPlatformUserStatusCommand(Guid PlatformUserId, bool Active)
    : IRequest<Result>, IAuditedCommand<Result>
{
    public AuditEntry DescribeAudit(Result? response) => AuditEntry.For(
        Active ? "platform_user.reactivated" : "platform_user.deactivated", "platform_user", PlatformUserId);
}
