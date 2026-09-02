using MediatR;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Application.Features.WorkManagement.Objectives.Commands.DeleteObjectiveAsset;

public class DeleteObjectiveAssetCommandHandler : IRequestHandler<DeleteObjectiveAssetCommand, Result>
{
    private readonly ICurrentUser _currentUser;
    private readonly IEntityAssetRepository _entityAssets;
    private readonly IUnitOfWork _unitOfWork;

    public DeleteObjectiveAssetCommandHandler(
        ICurrentUser currentUser, IEntityAssetRepository entityAssets, IUnitOfWork unitOfWork)
    {
        _currentUser = currentUser;
        _entityAssets = entityAssets;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result> Handle(DeleteObjectiveAssetCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");

        var tenantId = _currentUser.TenantId;
        if (tenantId == Guid.Empty)
            return Result.Forbidden("Tenant context missing.");

        var asset = await _entityAssets.GetByIdForTenantAsync(tenantId, request.AssetId, ct);
        if (asset is null
            || asset.OwnerType != EntityAssetOwnerTypes.Objective
            || asset.OwnerId != request.ObjectiveId)
        {
            return Result.NotFound("Asset not found.");
        }

        await _entityAssets.DeleteAsync(asset, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result.Success();
    }
}
