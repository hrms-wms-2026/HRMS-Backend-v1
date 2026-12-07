using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Roles.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.Commands.SetPositionAccess;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Tests.Unit.Fakes;

namespace ONEVO.Tests.Unit.Features.OrgStructure;

public sealed class SetPositionAccessCommandHandlerTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _legalEntityId = Guid.NewGuid();
    private readonly Guid _positionId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Guid _callerUserId = Guid.NewGuid();
    private readonly Mock<IPositionRepository> _positions = new();
    private readonly Mock<IRoleRepository> _roles = new();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IPermissionRepository> _permissions = new();
    private readonly Mock<IPositionRoleSync> _positionRoleSync = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly List<string> _calls = [];

    public SetPositionAccessCommandHandlerTests()
    {
        _currentUser.Setup(c => c.UserId).Returns(_callerUserId);
        GrantRolesManage(true);
        _positions
            .Setup(p => p.GetByIdForLegalEntityAsync(_tenantId, _legalEntityId, _positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.OrgStructure.Entities.Position { Id = _positionId, TenantId = _tenantId, LegalEntityId = _legalEntityId });
        _roles
            .Setup(r => r.GetByIdForTenantAsync(_tenantId, _roleId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Role { Id = _roleId, TenantId = _tenantId, Name = "Project managers" });
        _positions
            .Setup(p => p.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("save-template"))
            .ReturnsAsync(1);
        _positionRoleSync
            .Setup(s => s.ReconcilePositionHoldersAsync(_tenantId, _positionId, It.IsAny<PositionRoleSyncOptions>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("reconcile"))
            .ReturnsAsync([]);
    }

    private void GrantRolesManage(bool granted) =>
        _permissions
            .Setup(p => p.UserHasPermissionCodeAsync(_callerUserId, "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(granted);

    private SetPositionAccessCommandHandler CreateHandler() => new(
        _positions.Object,
        _roles.Object,
        Mock.Of<ITenantContext>(t => t.TenantId == _tenantId),
        Mock.Of<IDateTimeProvider>(c => c.UtcNow == DateTimeOffset.UtcNow),
        _currentUser.Object,
        _permissions.Object,
        _positionRoleSync.Object,
        _unitOfWork);

    private Task<ONEVO.Application.Common.Models.Result<ONEVO.Application.Features.OrgStructure.DTOs.Responses.PositionAccessTemplateResponse>> Send(bool requiresApproval) =>
        CreateHandler().Handle(new SetPositionAccessCommand(_legalEntityId, _positionId, _roleId, requiresApproval), CancellationToken.None);

    [Fact]
    public async Task Changing_the_positions_role_reaches_the_people_already_in_it_after_the_template_is_saved()
    {
        var template = new PositionAccessTemplate { Id = Guid.NewGuid(), TenantId = _tenantId, PositionId = _positionId, RoleId = Guid.NewGuid() };
        _positions
            .Setup(p => p.GetAccessTemplateByPositionIncludingInactiveAsync(_tenantId, _positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(template);

        var result = await Send(requiresApproval: false);

        Assert.True(result.IsSuccess);
        Assert.Equal(_roleId, template.RoleId);
        Assert.Equal(["save-template", "reconcile"], _calls);
        _positionRoleSync.Verify(s => s.ReconcilePositionHoldersAsync(
            _tenantId, _positionId,
            It.Is<PositionRoleSyncOptions>(o => o.Apply && o.AllowGrants && o.AssignedBy == _callerUserId),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(1, _unitOfWork.TransactionCallCount);
        Assert.Equal(1, _unitOfWork.SaveCallCount);
    }

    [Fact]
    public async Task A_new_access_template_is_added_and_its_holders_reconciled()
    {
        PositionAccessTemplate? added = null;
        _positions
            .Setup(p => p.AddAccessTemplateAsync(It.IsAny<PositionAccessTemplate>(), It.IsAny<CancellationToken>()))
            .Callback<PositionAccessTemplate, CancellationToken>((t, _) => added = t)
            .Returns(Task.CompletedTask);

        var result = await Send(requiresApproval: false);

        Assert.True(result.IsSuccess);
        Assert.NotNull(added);
        Assert.Equal(_roleId, added!.RoleId);
        Assert.Equal(["save-template", "reconcile"], _calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_roles_manage_the_holders_only_lose_the_old_role(bool requiresApproval)
    {
        // The endpoint needs only org:manage: it must not become a way to hand out roles.
        GrantRolesManage(false);

        await Send(requiresApproval);

        _positionRoleSync.Verify(s => s.ReconcilePositionHoldersAsync(
            _tenantId, _positionId, It.Is<PositionRoleSyncOptions>(o => !o.AllowGrants), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_role_needing_approval_is_handed_out_by_a_roles_manage_holder()
    {
        await Send(requiresApproval: true);

        _positionRoleSync.Verify(s => s.ReconcilePositionHoldersAsync(
            _tenantId, _positionId, It.Is<PositionRoleSyncOptions>(o => o.AllowGrants), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task An_unknown_role_changes_nothing()
    {
        _roles
            .Setup(r => r.GetByIdForTenantAsync(_tenantId, _roleId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Role?)null);

        var result = await Send(requiresApproval: false);

        Assert.Equal(422, result.StatusCode);
        Assert.Empty(_calls);
        Assert.Equal(0, _unitOfWork.TransactionCallCount);
    }
}
