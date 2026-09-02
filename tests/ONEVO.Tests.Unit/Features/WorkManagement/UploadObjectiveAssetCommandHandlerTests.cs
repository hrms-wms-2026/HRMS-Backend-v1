using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Storage.File.DTOs.Responses;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.Storage.File.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Objectives.Commands.UploadObjectiveAsset;
using ONEVO.Application.Features.WorkManagement.Objectives.RepositoryInterfaces;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;
using ONEVO.Domain.Features.WorkManagement.Objectives.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement;

public class UploadObjectiveAssetCommandHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid ObjectiveId = Guid.NewGuid();

    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IObjectiveRepository> _objectives = new();
    private readonly Mock<IEntityAssetRepository> _entityAssets = new();
    private readonly Mock<IFileStorageService> _fileStorage = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();

    private UploadObjectiveAssetCommandHandler BuildHandler()
    {
        _currentUser.SetupGet(c => c.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(c => c.TenantId).Returns(TenantId);
        _currentUser.SetupGet(c => c.UserId).Returns(UserId);
        return new UploadObjectiveAssetCommandHandler(
            _currentUser.Object, _objectives.Object, _entityAssets.Object, _fileStorage.Object, _unitOfWork.Object);
    }

    private static Objective ActiveObjective() => new()
    {
        Id = ObjectiveId, TenantId = TenantId, IsActive = true, Title = "Sub",
        StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2026, 3, 1), CreatedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task Handle_ValidUpload_UploadsAddsAssetAndReturnsSignedUrl()
    {
        var handler = BuildHandler();
        _objectives.Setup(r => r.GetByIdForTenantAsync(TenantId, ObjectiveId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ActiveObjective());
        var fileRecordId = Guid.NewGuid();
        using var content = new MemoryStream(new byte[] { 1, 2, 3 });
        _fileStorage.Setup(f => f.UploadAsync(
                TenantId, UserId, "plan.pdf", "application/pdf", UploadPurposeCatalog.ObjectiveAsset, content, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FileRecordDto>.Success(new FileRecordDto(
                fileRecordId, TenantId, "key", "plan.pdf", "plan.pdf", "application/pdf", 3, new string('a', 64), "PendingScan", DateTimeOffset.UtcNow)));
        _fileStorage.Setup(f => f.GetSignedUrlAsync(TenantId, fileRecordId, It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<string>.Success("https://signed.example/plan.pdf"));

        var result = await handler.Handle(
            new UploadObjectiveAssetCommand(ObjectiveId, "plan.pdf", "application/pdf", content), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.FileName.Should().Be("plan.pdf");
        result.Value.DownloadUrl.Should().Be("https://signed.example/plan.pdf");
        _entityAssets.Verify(r => r.AddAsync(
            It.Is<EntityAsset>(a =>
                a.TenantId == TenantId &&
                a.OwnerType == EntityAssetOwnerTypes.Objective &&
                a.OwnerId == ObjectiveId &&
                a.FileRecordId == fileRecordId &&
                !a.IsPrimary),
            It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ObjectiveNotFound_ReturnsNotFound_AndNeverUploads()
    {
        var handler = BuildHandler();
        _objectives.Setup(r => r.GetByIdForTenantAsync(TenantId, ObjectiveId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Objective?)null);
        using var content = new MemoryStream(new byte[] { 1 });

        var result = await handler.Handle(
            new UploadObjectiveAssetCommand(ObjectiveId, "plan.pdf", "application/pdf", content), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(404);
        _fileStorage.Verify(f => f.UploadAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_UploadRejected_ReturnsUploadFailure_AndNeverAddsAsset()
    {
        var handler = BuildHandler();
        _objectives.Setup(r => r.GetByIdForTenantAsync(TenantId, ObjectiveId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ActiveObjective());
        using var content = new MemoryStream(new byte[] { 1 });
        _fileStorage.Setup(f => f.UploadAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<FileRecordDto>.Failure("File exceeds the maximum allowed size.", 400));

        var result = await handler.Handle(
            new UploadObjectiveAssetCommand(ObjectiveId, "huge.zip", "application/zip", content), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        _entityAssets.Verify(r => r.AddAsync(It.IsAny<EntityAsset>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
