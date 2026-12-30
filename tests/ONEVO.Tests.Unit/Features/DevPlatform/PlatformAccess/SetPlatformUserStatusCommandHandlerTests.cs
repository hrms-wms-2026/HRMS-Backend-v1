using FluentAssertions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Commands.SetPlatformUserStatus;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.ServiceInterfaces;
using ONEVO.Domain.Errors;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;

namespace ONEVO.Tests.Unit.Features.DevPlatform.PlatformAccess;

public sealed class SetPlatformUserStatusCommandHandlerTests
{
    private readonly Mock<IPlatformUserRepository> _users = new();
    private readonly Mock<IPlatformUserSessionRepository> _sessions = new();
    private readonly Mock<IPlatformAccessManagementService> _access = new();
    private readonly Mock<ICurrentPlatformUserContext> _currentUser = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Guid _callerId = Guid.NewGuid();

    public SetPlatformUserStatusCommandHandlerTests() => _currentUser.Setup(c => c.UserId).Returns(_callerId);

    private SetPlatformUserStatusCommandHandler Handler() =>
        new(_users.Object, _sessions.Object, _access.Object, _currentUser.Object, _uow.Object);

    private PlatformUser Target(string status, string inviteStatus = PlatformUser.InviteAccepted, Guid? id = null)
    {
        var user = new PlatformUser
        {
            Id = id ?? Guid.NewGuid(),
            Status = status,
            InviteStatus = inviteStatus,
            MfaStatus = PlatformUser.MfaEnrolled
        };
        _users.Setup(u => u.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return user;
    }

    private void VerifyNothingSaved() =>
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

    [Fact]
    public async Task Deactivate_SetsInactive_EndsSessions_AndKeepsMfa()
    {
        var user = Target(PlatformUser.StatusActive);

        var result = await Handler().Handle(new SetPlatformUserStatusCommand(user.Id, Active: false), default);

        result.IsSuccess.Should().BeTrue();
        user.Status.Should().Be(PlatformUser.StatusInactive);
        user.MfaStatus.Should().Be(PlatformUser.MfaEnrolled);
        user.InviteStatus.Should().Be(PlatformUser.InviteAccepted);
        _sessions.Verify(s => s.RevokeAllByUserIdAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reactivate_SetsActive_WithoutTheLockoutCheck()
    {
        var user = Target(PlatformUser.StatusInactive);

        var result = await Handler().Handle(new SetPlatformUserStatusCommand(user.Id, Active: true), default);

        result.IsSuccess.Should().BeTrue();
        user.Status.Should().Be(PlatformUser.StatusActive);
        _access.VerifyNoOtherCalls();
        _sessions.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OwnAccount_IsForbidden(bool active)
    {
        Target(PlatformUser.StatusActive, id: _callerId);

        var result = await Handler().Handle(new SetPlatformUserStatusCommand(_callerId, active), default);

        result.StatusCode.Should().Be(403);
        VerifyNothingSaved();
    }

    [Fact]
    public async Task Deactivate_LastAccessManager_IsRefused_AndNothingChanges()
    {
        var user = Target(PlatformUser.StatusActive);
        _access
            .Setup(a => a.ValidateUserRoleLockoutPreventionAsync(
                user.Id, It.Is<IReadOnlyList<Guid>>(r => r.Count == 0), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DomainException("last one"));

        var act = () => Handler().Handle(new SetPlatformUserStatusCommand(user.Id, Active: false), default);

        await act.Should().ThrowAsync<DomainException>();
        user.Status.Should().Be(PlatformUser.StatusActive);
        _sessions.VerifyNoOtherCalls();
        VerifyNothingSaved();
    }

    [Theory]
    [InlineData(PlatformUser.StatusPending, PlatformUser.InvitePending)]
    [InlineData(PlatformUser.StatusInactive, PlatformUser.InviteRevoked)]
    public async Task InvitationNeverAccepted_IsConflict(string status, string inviteStatus)
    {
        var user = Target(status, inviteStatus);

        var result = await Handler().Handle(new SetPlatformUserStatusCommand(user.Id, Active: true), default);

        result.StatusCode.Should().Be(409);
        user.Status.Should().Be(status);
        VerifyNothingSaved();
    }

    [Theory]
    [InlineData(PlatformUser.StatusActive, true)]
    [InlineData(PlatformUser.StatusInactive, false)]
    public async Task AlreadyInThatStatus_IsConflict(string status, bool active)
    {
        var user = Target(status);

        var result = await Handler().Handle(new SetPlatformUserStatusCommand(user.Id, active), default);

        result.StatusCode.Should().Be(409);
        VerifyNothingSaved();
    }

    [Fact]
    public async Task UnknownUser_IsNotFound() =>
        (await Handler().Handle(new SetPlatformUserStatusCommand(Guid.NewGuid(), false), default)).StatusCode.Should().Be(404);

    [Fact]
    public void Audit_NamesTheDirection()
    {
        new SetPlatformUserStatusCommand(Guid.NewGuid(), false).DescribeAudit(null).Action.Should().Be("platform_user.deactivated");
        new SetPlatformUserStatusCommand(Guid.NewGuid(), true).DescribeAudit(null).Action.Should().Be("platform_user.reactivated");
    }
}
