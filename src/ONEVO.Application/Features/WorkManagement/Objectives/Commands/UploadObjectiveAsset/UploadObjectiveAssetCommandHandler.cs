using MediatR;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.Storage.File.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Objectives.DTOs.Responses;
using ONEVO.Application.Features.WorkManagement.Objectives.RepositoryInterfaces;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;

namespace ONEVO.Application.Features.WorkManagement.Objectives.Commands.UploadObjectiveAsset;

public class UploadObjectiveAssetCommandHandler : IRequestHandler<UploadObjectiveAssetCommand, Result<ObjectiveAssetResponse>>
{
    private readonly ICurrentUser _currentUser;
    private readonly IObjectiveRepository _objectives;
    private readonly IEntityAssetRepository _entityAssets;
    private readonly IFileStorageService _fileStorage;
    private readonly IUnitOfWork _unitOfWork;

    public UploadObjectiveAssetCommandHandler(
        ICurrentUser currentUser, IObjectiveRepository objectives, IEntityAssetRepository entityAssets,
        IFileStorageService fileStorage, IUnitOfWork unitOfWork)
    {
        _currentUser = currentUser;
        _objectives = objectives;
        _entityAssets = entityAssets;
        _fileStorage = fileStorage;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<ObjectiveAssetResponse>> Handle(UploadObjectiveAssetCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<ObjectiveAssetResponse>.Forbidden("Authentication required.");

        var tenantId = _currentUser.TenantId;
        var userId = _currentUser.UserId;
        if (tenantId == Guid.Empty)
            return Result<ObjectiveAssetResponse>.Forbidden("Tenant context missing.");

        var objective = await _objectives.GetByIdForTenantAsync(tenantId, request.ObjectiveId, ct);
        if (objective is null || !objective.IsActive)
            return Result<ObjectiveAssetResponse>.NotFound("Objective not found.");

        var uploadResult = await _fileStorage.UploadAsync(
            tenantId, userId, request.FileName, request.ContentType,
            UploadPurposeCatalog.ObjectiveAsset, request.Content, ct);

        if (!uploadResult.IsSuccess)
            return Result<ObjectiveAssetResponse>.Failure(uploadResult.Error!, uploadResult.StatusCode ?? 400);

        var uploadedFile = uploadResult.Value!;
        var now = DateTimeOffset.UtcNow;

        var asset = new EntityAsset
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OwnerType = EntityAssetOwnerTypes.Objective,
            OwnerId = objective.Id,
            AssetPurpose = UploadPurposeCatalog.ObjectiveAsset,
            FileRecordId = uploadedFile.Id,
            IsPrimary = false,
            CreatedByType = "user",
            CreatedById = userId,
            CreatedAt = now
        };

        await _entityAssets.AddAsync(asset, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        var urlResult = await _fileStorage.GetSignedUrlAsync(tenantId, uploadedFile.Id, TimeSpan.FromMinutes(15), ct);

        return Result<ObjectiveAssetResponse>.Success(new ObjectiveAssetResponse(
            asset.Id, uploadedFile.OriginalFileName, uploadedFile.FileSizeBytes, uploadedFile.ContentType,
            asset.CreatedAt, urlResult.IsSuccess ? urlResult.Value! : string.Empty));
    }
}
