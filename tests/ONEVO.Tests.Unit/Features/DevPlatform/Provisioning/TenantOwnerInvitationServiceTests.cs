using FluentAssertions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Invite.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Roles.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Requests;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Infrastructure.Services.DevPlatform.Provisioning;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Provisioning;

public sealed class TenantOwnerInvitationServiceTests
{
    private const string Email = "owner@acme.test";
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    private readonly Role _owner = new() { Id = Guid.NewGuid(), TenantId = TenantId, Name = "Owner" };
    private readonly Role _viewer = new() { Id = Guid.NewGuid(), TenantId = TenantId, Name = "Viewer" };

    private readonly Mock<ITenantRepository> _tenants = new();
    private readonly Mock<IInvitationTokenRepository> _invitations = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IRoleRepository> _roles = new();
    private readonly Mock<IUserRoleRepository> _userRoles = new();
    private readonly Mock<IOutboxWriter> _outbox = new();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly List<User> _addedUsers = [];
    private readonly List<UserRole> _addedRoles = [];
    private readonly List<UserRole> _removedRoles = [];
    private readonly List<InvitationToken> _addedInvitations = [];

    public TenantOwnerInvitationServiceTests()
    {
        _clock.Setup(c => c.UtcNow).Returns(Now);
        foreach (var role in new[] { _owner, _viewer })
            _roles.Setup(r => r.GetByIdForTenantAsync(TenantId, role.Id, It.IsAny<CancellationToken>())).ReturnsAsync(role);
        _users.Setup(u => u.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => _addedUsers.Add(u)).Returns(Task.CompletedTask);
        _userRoles.Setup(r => r.AddAsync(It.IsAny<UserRole>(), It.IsAny<CancellationToken>()))
            .Callback<UserRole, CancellationToken>((r, _) => _addedRoles.Add(r)).Returns(Task.CompletedTask);
        _userRoles.Setup(r => r.Remove(It.IsAny<UserRole>())).Callback<UserRole>(_removedRoles.Add);
        _invitations.Setup(i => i.AddAsync(It.IsAny<InvitationToken>(), It.IsAny<CancellationToken>()))
            .Callback<InvitationToken, CancellationToken>((i, _) => _addedInvitations.Add(i)).Returns(Task.CompletedTask);
        TenantIs(TenantStatus.Provisioning);
    }

    [Fact]
    public async Task ExpiredInvitation_SameEmail_RenewsTheSameUser()
    {
        var user = InvitedUser();
        HasRole(user, _owner);
        HasInvitations(user, Expired(user));

        var result = await InviteAsync(_owner);

        result.IsSuccess.Should().BeTrue();
        result.Value!.UserId.Should().Be(user.Id);
        _addedUsers.Should().BeEmpty();
        _addedRoles.Should().BeEmpty();
        _removedRoles.Should().BeEmpty();
        var invitation = _addedInvitations.Should().ContainSingle().Subject;
        invitation.UserId.Should().Be(user.Id);
        invitation.ExpiresAt.Should().Be(Now.AddHours(72));
        user.TemporaryPasswordExpiresAt.Should().Be(Now.AddHours(72));
        user.IsActive.Should().BeFalse();
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExpiredInvitation_WithAnotherRole_ReplacesTheOldRole()
    {
        TenantIs(TenantStatus.Active);
        var user = InvitedUser();
        HasRole(user, _owner);
        HasInvitations(user, Expired(user));

        var result = await InviteAsync(_viewer);

        result.IsSuccess.Should().BeTrue();
        _removedRoles.Should().ContainSingle(r => r.RoleId == _owner.Id);
        _addedRoles.Should().ContainSingle(r => r.RoleId == _viewer.Id);
    }

    [Fact]
    public async Task InvitationStillActive_IsConflict()
    {
        var user = InvitedUser();
        _invitations.Setup(i => i.GetActiveByEmailAsync(TenantId, Email, Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Expired(user));

        var result = await InviteAsync(_owner);

        result.StatusCode.Should().Be(409);
        _addedInvitations.Should().BeEmpty();
    }

    [Theory]
    [InlineData("active")]
    [InlineData("has password")]
    [InlineData("accepted before")]
    [InlineData("employee joiner")]
    [InlineData("no invitation")]
    public async Task ExistingRealUser_IsNeverReInvited(string kind)
    {
        TenantIs(TenantStatus.Active);
        var user = InvitedUser();
        var invitation = Expired(user);
        switch (kind)
        {
            case "active": user.IsActive = true; break;
            case "has password": user.PasswordHash = "hash"; break;
            case "accepted before": invitation.UsedAt = Now.AddDays(-9); break;
            case "employee joiner": invitation.Purpose = InvitationToken.EmployeeOnboardingPurpose; break;
        }
        HasInvitations(user, kind == "no invitation" ? [] : [invitation]);

        var result = await InviteAsync(_owner);

        result.StatusCode.Should().Be(409);
        _addedInvitations.Should().BeEmpty();
        _addedRoles.Should().BeEmpty();
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SecondAdmin_OnALiveTenant_GetsTheChosenRole()
    {
        TenantIs(TenantStatus.Active);

        var result = await InviteAsync(_viewer);

        result.IsSuccess.Should().BeTrue();
        _addedUsers.Should().ContainSingle(u => u.Email == Email && !u.IsActive);
        _addedRoles.Should().ContainSingle(r => r.RoleId == _viewer.Id);
        _addedInvitations.Should().ContainSingle(i => i.RoleId == _viewer.Id);
    }

    [Fact]
    public async Task ProvisioningTenant_RefusesARoleOtherThanOwner()
    {
        var result = await InviteAsync(_viewer);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        _addedUsers.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownRole_IsRefused()
    {
        var result = await InviteAsync(new Role { Id = Guid.NewGuid(), Name = "Owner" });

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        _addedUsers.Should().BeEmpty();
    }

    private Task<ONEVO.Application.Common.Models.Result<ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Responses.TenantInvitationDto>> InviteAsync(Role role)
        => new TenantOwnerInvitationService(
                _tenants.Object, _invitations.Object, _users.Object, _roles.Object, _userRoles.Object,
                _outbox.Object, _currentUser.Object, _uow.Object, _clock.Object)
            .InviteAdminAsync(
                TenantId, role.Id, new TenantOwnerInviteRequest(Email, "Ada", "Owner", null, null, null), CancellationToken.None);

    private void TenantIs(TenantStatus status) =>
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = TenantId, Name = "Acme", Slug = "acme", Status = status });

    private User InvitedUser()
    {
        var user = new User { Id = Guid.NewGuid(), TenantId = TenantId, Email = Email, PasswordHash = string.Empty, IsActive = false };
        _users.Setup(u => u.GetByTenantAndEmailAsync(TenantId, Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return user;
    }

    private void HasRole(User user, Role role) =>
        _userRoles.Setup(r => r.ListActiveByUserIdAsync(user.Id, Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new UserRole { TenantId = TenantId, UserId = user.Id, RoleId = role.Id }]);

    private void HasInvitations(User user, params InvitationToken[] invitations) =>
        _invitations.Setup(i => i.ListByUserIdAsync(TenantId, user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invitations);

    private static InvitationToken Expired(User user) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = TenantId,
        UserId = user.Id,
        InvitedEmail = Email,
        ExpiresAt = Now.AddHours(-1),
    };
}
