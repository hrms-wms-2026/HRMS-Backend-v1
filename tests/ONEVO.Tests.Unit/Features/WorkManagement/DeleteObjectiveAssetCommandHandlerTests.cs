using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Objectives.Commands.DeleteObjectiveAsset;
using ONEVO.Application.Features.WorkManagement.Objectives.Services;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement;

public class DeleteObjectiveAssetCommandHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid EmployeeId = Guid.NewGuid();
    private static readonly Guid ObjectiveId = Guid.NewGuid();
    private static readonly Guid AssetId = Guid.NewGuid();

    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<ICallerIdentityResolver> _identity = new();
    private readonly Mock<IEntityAssetRepository> _entityAssets = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IMilestoneMembershipCoordinator> _membership = new();

    private DeleteObjectiveAssetCommandHandler BuildHandler(bool callerIsEffectiveManager = true)
    {
        _currentUser.SetupGet(c => c.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(c => c.TenantId).Returns(TenantId);
        _currentUser.SetupGet(c => c.UserId).Returns(UserId);
        _identity.Setup(x => x.ResolveCallerEmployeeIdAsync(TenantId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EmployeeId);
        _membership.Setup(x => x.IsEffectiveManagerAsync(TenantId, ObjectiveId, EmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(callerIsEffectiveManager);
        return new DeleteObjectiveAssetCommandHandler(
            _currentUser.Object, _identity.Object, _entityAssets.Object, _unitOfWork.Object, _membership.Object);
    }

    private static EntityAsset MatchingAsset() => new()
    {
        Id = AssetId, TenantId = TenantId, OwnerType = EntityAssetOwnerTypes.Objective, OwnerId = ObjectiveId,
        AssetPurpose = "objective_asset", FileRecordId = Guid.NewGuid(), CreatedByType = "user",
        CreatedById = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task Handle_MatchingAsset_DeletesAndSaves()
    {
        var handler = BuildHandler();
        var asset = MatchingAsset();
        _entityAssets.Setup(r => r.GetByIdForTenantAsync(TenantId, AssetId, It.IsAny<CancellationToken>())).ReturnsAsync(asset);

        var result = await handler.Handle(new DeleteObjectiveAssetCommand(ObjectiveId, AssetId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _entityAssets.Verify(r => r.DeleteAsync(asset, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_AssetNotFound_ReturnsNotFound()
    {
        var handler = BuildHandler();
        _entityAssets.Setup(r => r.GetByIdForTenantAsync(TenantId, AssetId, It.IsAny<CancellationToken>())).ReturnsAsync((EntityAsset?)null);

        var result = await handler.Handle(new DeleteObjectiveAssetCommand(ObjectiveId, AssetId), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task Handle_AssetBelongsToDifferentObjective_ReturnsNotFound_AndDoesNotDelete()
    {
        var handler = BuildHandler();
        var asset = MatchingAsset();
        _entityAssets.Setup(r => r.GetByIdForTenantAsync(TenantId, AssetId, It.IsAny<CancellationToken>())).ReturnsAsync(asset);

        var result = await handler.Handle(new DeleteObjectiveAssetCommand(Guid.NewGuid(), AssetId), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(404);
        _entityAssets.Verify(r => r.DeleteAsync(It.IsAny<EntityAsset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_CallerNotEffectiveManager_ReturnsForbidden_AndDoesNotDelete()
    {
        var handler = BuildHandler(callerIsEffectiveManager: false);
        var asset = MatchingAsset();
        _entityAssets.Setup(r => r.GetByIdForTenantAsync(TenantId, AssetId, It.IsAny<CancellationToken>())).ReturnsAsync(asset);

        var result = await handler.Handle(new DeleteObjectiveAssetCommand(ObjectiveId, AssetId), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(403);
        _entityAssets.Verify(r => r.DeleteAsync(It.IsAny<EntityAsset>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
