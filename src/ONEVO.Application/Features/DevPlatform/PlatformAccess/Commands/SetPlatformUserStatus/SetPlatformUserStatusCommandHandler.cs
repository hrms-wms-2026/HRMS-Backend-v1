using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.ServiceInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.SetPlatformUserStatus;

/// <summary>
/// Deactivation keeps the account, its roles and its MFA enrollment, and ends every session: each
/// request also checks the status, so access stops at once. Reactivation restores the same account.
/// Only for people who accepted their invitation; a pending one is revoked or sent again instead.
/// </summary>
public sealed class SetPlatformUserStatusCommandHandler : IRequestHandler<SetPlatformUserStatusCommand, Result>
{
    private readonly IPlatformUserRepository _users;
    private readonly IPlatformUserSessionRepository _sessions;
    private readonly IPlatformAccessManagementService _access;
    private readonly ICurrentPlatformUserContext _currentUser;
    private readonly IUnitOfWork _uow;

    public SetPlatformUserStatusCommandHandler(
        IPlatformUserRepository users,
        IPlatformUserSessionRepository sessions,
        IPlatformAccessManagementService access,
        ICurrentPlatformUserContext currentUser,
        IUnitOfWork uow)
    {
        _users = users;
        _sessions = sessions;
        _access = access;
        _currentUser = currentUser;
        _uow = uow;
    }

    public async Task<Result> Handle(SetPlatformUserStatusCommand request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } callerId)
            return Result.Failure("Not authenticated.", 401);

        if (callerId == request.PlatformUserId)
            return Result.Forbidden("You cannot change the status of your own account. Ask another platform admin.");

        var user = await _users.GetByIdAsync(request.PlatformUserId, ct);
        if (user is null)
            return Result.NotFound($"Platform user '{request.PlatformUserId}' not found.");

        if (user.InviteStatus != PlatformUser.InviteAccepted)
            return Result.Conflict("This person has not accepted an invitation. Revoke the invitation or send a new one instead.");

        var wanted = request.Active ? PlatformUser.StatusActive : PlatformUser.StatusInactive;
        if (user.Status == wanted)
            return Result.Conflict($"This account is already {wanted}.");

        if (!request.Active)
        {
            // Without this user is the same as this user with no roles: someone must still manage access.
            await _access.ValidateUserRoleLockoutPreventionAsync(user.Id, [], ct);
            await _sessions.RevokeAllByUserIdAsync(user.Id, ct);
        }

        user.Status = wanted;
        _users.UpdateUser(user);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
