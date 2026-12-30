using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Roles.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.DTOs.Responses;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.OrgStructure.Commands.SetPositionAccess;

public class SetPositionAccessCommandHandler : IRequestHandler<SetPositionAccessCommand, Result<PositionAccessTemplateResponse>>
{
    private readonly IPositionRepository _repository;
    private readonly IRoleRepository _roleRepository;
    private readonly ITenantContext _tenantContext;
    private readonly IDateTimeProvider _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IPermissionRepository _permissions;
    private readonly IPositionRoleSync _positionRoleSync;
    private readonly IUnitOfWork _unitOfWork;

    public SetPositionAccessCommandHandler(
        IPositionRepository repository,
        IRoleRepository roleRepository,
        ITenantContext tenantContext,
        IDateTimeProvider clock,
        ICurrentUser currentUser,
        IPermissionRepository permissions,
        IPositionRoleSync positionRoleSync,
        IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _roleRepository = roleRepository;
        _tenantContext = tenantContext;
        _clock = clock;
        _currentUser = currentUser;
        _permissions = permissions;
        _positionRoleSync = positionRoleSync;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<PositionAccessTemplateResponse>> Handle(SetPositionAccessCommand request, CancellationToken ct)
    {
        var tenantId = _tenantContext.TenantId;
        var position = await _repository.GetByIdForLegalEntityAsync(tenantId, request.LegalEntityId, request.PositionId, ct);
        if (position is null)
            return Result<PositionAccessTemplateResponse>.Failure("Position not found or does not belong to this Company.", 404);

        var role = await _roleRepository.GetByIdForTenantAsync(tenantId, request.RoleId, ct);
        if (role is null)
            return Result<PositionAccessTemplateResponse>.Failure("Selected System Access Role does not exist.", 422);

        var now = _clock.UtcNow;

        // The people already in the position take its new role. This endpoint needs only
        // org:manage, so the role is handed out only when the caller could assign roles anyway
        // (roles:manage); otherwise the holders only lose the position's old role, and someone with
        // roles:manage saves the position again (or runs the backfill) to grant the new one.
        var allowGrants = await _permissions.UserHasPermissionCodeAsync(
            _currentUser.UserId, PermissionCatalog.Roles.Manage, now, ct);

        var template = await _unitOfWork.ExecuteInTransactionAsync(async txnCt =>
        {
            var template = await _repository.GetAccessTemplateByPositionIncludingInactiveAsync(tenantId, request.PositionId, txnCt);

            if (template is null)
            {
                template = new PositionAccessTemplate
                {
                    Id = SequentialGuid.NewId(),
                    TenantId = tenantId,
                    PositionId = request.PositionId,
                    RoleId = request.RoleId,
                    RequiresApproval = request.RequiresApproval,
                    IsActive = true,
                    CreatedAt = now
                };
                await _repository.AddAccessTemplateAsync(template, txnCt);
            }
            else
            {
                template.RoleId = request.RoleId;
                template.RequiresApproval = request.RequiresApproval;
                template.IsActive = true;
                template.UpdatedAt = now;
                _repository.UpdateAccessTemplate(template);
            }

            // Saved first: the holders' grants are read from the database.
            await _repository.SaveChangesAsync(txnCt);

            await _positionRoleSync.ReconcilePositionHoldersAsync(
                tenantId, request.PositionId, new PositionRoleSyncOptions(_currentUser.UserId, AllowGrants: allowGrants), txnCt);
            await _unitOfWork.SaveChangesAsync(txnCt);

            return template;
        }, ct);

        return Result<PositionAccessTemplateResponse>.Success(new PositionAccessTemplateResponse(
            template.PositionId, template.RoleId, role.Name, template.RequiresApproval, template.IsActive));
    }
}
