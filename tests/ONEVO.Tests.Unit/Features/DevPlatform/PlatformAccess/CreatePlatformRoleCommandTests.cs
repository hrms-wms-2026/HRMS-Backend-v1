using FluentAssertions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.CreatePlatformRole;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.ServiceInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;

namespace ONEVO.Tests.Unit.Features.DevPlatform.PlatformAccess;

public sealed class CreatePlatformRoleCommandTests
{
    private readonly Mock<IPlatformRoleRepository> _roles = new();
    private readonly Mock<ICurrentPlatformUserContext> _currentUser = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Guid _callerId = Guid.NewGuid();

    public CreatePlatformRoleCommandTests()
    {
        _currentUser.Setup(c => c.UserId).Returns(_callerId);
        _roles.Setup(r => r.ListRolesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PlatformRole { Id = Guid.NewGuid(), Name = "Billing Manager", IsSystem = true }]);
    }

    private CreatePlatformRoleCommandHandler Handler() =>
        new(_roles.Object, _currentUser.Object, _clock.Object, _uow.Object);

    [Fact]
    public async Task Create_AddsACustomRole_WithEachPermissionOnce()
    {
        PlatformRole? added = null;
        _roles.Setup(r => r.AddAsync(It.IsAny<PlatformRole>(), It.IsAny<CancellationToken>()))
            .Callback<PlatformRole, CancellationToken>((r, _) => added = r)
            .Returns(Task.CompletedTask);

        var result = await Handler().Handle(new CreatePlatformRoleCommand(
            "  Support Lead ", " ", [PlatformPermissionCatalog.AccountsRead, PlatformPermissionCatalog.AccountsRead]), default);

        result.IsSuccess.Should().BeTrue();
        added!.Name.Should().Be("Support Lead");
        added.Description.Should().BeNull();
        added.IsSystem.Should().BeFalse();
        added.CreatedById.Should().Be(_callerId);
        result.Value!.Id.Should().Be(added.Id);
        _roles.Verify(r => r.ReplacePermissionsAsync(
            added.Id,
            It.Is<IEnumerable<string>>(p => p.SequenceEqual(new[] { PlatformPermissionCatalog.AccountsRead })),
            It.IsAny<CancellationToken>()), Times.Once);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_NameInUse_IgnoringCase_IsConflict()
    {
        var result = await Handler().Handle(
            new CreatePlatformRoleCommand("billing manager", null, [PlatformPermissionCatalog.AccountsRead]), default);

        result.StatusCode.Should().Be(409);
        _roles.Verify(r => r.AddAsync(It.IsAny<PlatformRole>(), It.IsAny<CancellationToken>()), Times.Never);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("Support Lead", PlatformPermissionCatalog.AccountsRead, true)]
    [InlineData(" ", PlatformPermissionCatalog.AccountsRead, false)]
    [InlineData("Support Lead", "platform.not.a.permission", false)]
    [InlineData("Support Lead", null, false)]
    public void Validator_NeedsANameAndKnownPermissions(string name, string? permission, bool valid)
    {
        string[] permissions = permission is null ? [] : [permission];

        new CreatePlatformRoleCommandValidator()
            .Validate(new CreatePlatformRoleCommand(name, null, permissions)).IsValid.Should().Be(valid);
    }

    [Fact]
    public void Validator_LimitsNameAndDescription()
    {
        string[] permissions = [PlatformPermissionCatalog.AccountsRead];
        var validator = new CreatePlatformRoleCommandValidator();

        validator.Validate(new CreatePlatformRoleCommand(new string('a', 101), null, permissions)).IsValid.Should().BeFalse();
        validator.Validate(new CreatePlatformRoleCommand("Ok", new string('a', 501), permissions)).IsValid.Should().BeFalse();
        validator.Validate(new CreatePlatformRoleCommand("Ok", null, null!)).IsValid.Should().BeFalse();
    }
}
