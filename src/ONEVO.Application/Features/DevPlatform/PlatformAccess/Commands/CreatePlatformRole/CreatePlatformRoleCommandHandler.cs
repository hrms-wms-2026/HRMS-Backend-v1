using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Mappers;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.ServiceInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.CreatePlatformRole;

public sealed class CreatePlatformRoleCommandHandler
    : IRequestHandler<CreatePlatformRoleCommand, Result<PlatformRoleDetailResponse>>
{
    private readonly IPlatformRoleRepository _roles;
    private readonly ICurrentPlatformUserContext _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IUnitOfWork _uow;

    public CreatePlatformRoleCommandHandler(
        IPlatformRoleRepository roles,
        ICurrentPlatformUserContext currentUser,
        IDateTimeProvider clock,
        IUnitOfWork uow)
    {
        _roles = roles;
        _currentUser = currentUser;
        _clock = clock;
        _uow = uow;
    }

    public async Task<Result<PlatformRoleDetailResponse>> Handle(CreatePlatformRoleCommand request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } callerId)
            return Result<PlatformRoleDetailResponse>.Failure("Not authenticated.", 401);

        var name = request.Name.Trim();
        var existing = await _roles.ListRolesAsync(ct);
        if (existing.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            return Result<PlatformRoleDetailResponse>.Conflict($"A role named '{name}' already exists.");

        var now = _clock.UtcNow;
        var role = new PlatformRole
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsSystem = false,
            CreatedById = callerId,
            CreatedAt = now,
            UpdatedAt = now
        };
        var permissions = request.Permissions.Distinct(StringComparer.Ordinal).ToList();

        await _roles.AddAsync(role, ct);
        await _roles.ReplacePermissionsAsync(role.Id, permissions, ct);
        await _uow.SaveChangesAsync(ct);

        return Result<PlatformRoleDetailResponse>.Success(PlatformAccessMapper.MapDetail(role, permissions));
    }
}
