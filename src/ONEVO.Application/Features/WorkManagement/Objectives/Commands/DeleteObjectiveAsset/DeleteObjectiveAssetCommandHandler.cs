using MediatR;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Objectives.Services;

namespace ONEVO.Application.Features.WorkManagement.Objectives.Commands.DeleteObjectiveAsset;

public class DeleteObjectiveAssetCommandHandler : IRequestHandler<DeleteObjectiveAssetCommand, Result>
{
    private readonly ICurrentUser _currentUser;
    private readonly ICallerIdentityResolver _identity;
    private readonly IEntityAssetRepository _entityAssets;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMilestoneMembershipCoordinator _membership;

    public DeleteObjectiveAssetCommandHandler(
        ICurrentUser currentUser, ICallerIdentityResolver identity, IEntityAssetRepository entityAssets,
        IUnitOfWork unitOfWork, IMilestoneMembershipCoordinator membership)
    {
        _currentUser = currentUser;
        _identity = identity;
        _entityAssets = entityAssets;
        _unitOfWork = unitOfWork;
        _membership = membership;
    }

    public async Task<Result> Handle(DeleteObjectiveAssetCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");

        var tenantId = _currentUser.TenantId;
        var userId = _currentUser.UserId;
        if (tenantId == Guid.Empty)
            return Result.Forbidden("Tenant context missing.");

        var callerEmployeeId = await _identity.ResolveCallerEmployeeIdAsync(tenantId, userId, ct);
        if (callerEmployeeId is null)
            return Result.Forbidden("No employee record for the current user.");

        var asset = await _entityAssets.GetByIdForTenantAsync(tenantId, request.AssetId, ct);
        if (asset is null
            || asset.OwnerType != EntityAssetOwnerTypes.Objective
            || asset.OwnerId != request.ObjectiveId)
        {
            return Result.NotFound("Asset not found.");
        }

        if (!await _membership.IsEffectiveManagerAsync(tenantId, request.ObjectiveId, callerEmployeeId.Value, ct))
            return Result.Forbidden("Only this milestone's head can manage its attachments.");

        await _entityAssets.DeleteAsync(asset, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result.Success();
    }
}
