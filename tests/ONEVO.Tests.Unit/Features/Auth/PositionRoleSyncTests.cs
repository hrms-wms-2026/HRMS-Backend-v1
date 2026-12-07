using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.Services;
using ONEVO.Domain.Features.Auth.Entities;

namespace ONEVO.Tests.Unit.Features.Auth;

public sealed class PositionRoleSyncTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _actingUserId = Guid.NewGuid();
    private readonly Mock<IPositionRoleSyncRepository> _repository = new();
    private readonly List<PositionRoleGrant> _grants = [];
    private readonly List<UserRole> _rows = [];
    private readonly List<(Guid UserId, Guid PositionId)> _planned = [];
    private readonly List<UserRole> _added = [];
    private readonly List<UserRole> _removed = [];

    public PositionRoleSyncTests()
    {
        _repository
            .Setup(r => r.ListGrantsForUsersAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _grants);
        _repository
            .Setup(r => r.ListPlannedPositionsForUsersAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _planned);
        _repository
            .Setup(r => r.ListUserRolesTrackedAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _rows);
        _repository
            .Setup(r => r.AddAsync(It.IsAny<UserRole>(), It.IsAny<CancellationToken>()))
            .Callback<UserRole, CancellationToken>((row, _) => _added.Add(row))
            .Returns(Task.CompletedTask);
        _repository
            .Setup(r => r.Remove(It.IsAny<UserRole>()))
            .Callback<UserRole>(row => _removed.Add(row));
    }

    private PositionRoleSync CreateSut() =>
        new(_repository.Object, Mock.Of<IDateTimeProvider>(c => c.UtcNow == Now));

    private Task<IReadOnlyList<PositionRoleChange>> Reconcile(PositionRoleSyncOptions? options = null) =>
        CreateSut().ReconcileUsersAsync(_tenantId, [_userId], options ?? new PositionRoleSyncOptions(_actingUserId));

    private UserRole Row(Guid roleId, Guid? positionId = null, Guid? templateId = null) => new()
    {
        TenantId = _tenantId,
        UserId = _userId,
        RoleId = roleId,
        SourcePositionId = positionId,
        SourcePositionAccessTemplateId = positionId is null ? null : templateId ?? Guid.NewGuid(),
    };

    [Fact]
    public async Task Adds_the_positions_role_when_the_user_does_not_have_it()
    {
        var grant = new PositionRoleGrant(_userId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _grants.Add(grant);

        var changes = await Reconcile();

        var change = Assert.Single(changes);
        Assert.Equal(PositionRoleChangeKind.Added, change.Kind);
        var added = Assert.Single(_added);
        Assert.Equal(_tenantId, added.TenantId);
        Assert.Equal(_userId, added.UserId);
        Assert.Equal(grant.RoleId, added.RoleId);
        Assert.Equal(grant.PositionId, added.SourcePositionId);
        Assert.Equal(grant.AccessTemplateId, added.SourcePositionAccessTemplateId);
        Assert.Equal(_actingUserId, added.AssignedBy);
        Assert.Equal(Now, added.AssignedAt);
    }

    [Fact]
    public async Task Leaves_a_directly_assigned_role_alone_when_the_position_grants_it_too()
    {
        var roleId = Guid.NewGuid();
        var direct = Row(roleId);
        _rows.Add(direct);
        _grants.Add(new PositionRoleGrant(_userId, roleId, Guid.NewGuid(), Guid.NewGuid()));

        var changes = await Reconcile();

        Assert.Empty(changes);
        Assert.Empty(_added);
        Assert.Null(direct.SourcePositionId);
    }

    [Fact]
    public async Task Removes_a_position_role_no_position_grants_any_more()
    {
        var stale = Row(Guid.NewGuid(), positionId: Guid.NewGuid());
        _rows.Add(stale);

        var changes = await Reconcile();

        Assert.Equal(PositionRoleChangeKind.Removed, Assert.Single(changes).Kind);
        Assert.Same(stale, Assert.Single(_removed));
    }

    [Fact]
    public async Task Keeps_the_role_of_an_invited_employee_whose_seat_is_still_planned()
    {
        var positionId = Guid.NewGuid();
        _planned.Add((_userId, positionId));
        _rows.Add(Row(Guid.NewGuid(), positionId: positionId));

        var changes = await Reconcile();

        Assert.Empty(changes);
        Assert.Empty(_removed);
    }

    [Fact]
    public async Task A_planned_seat_grants_nothing_until_it_is_active()
    {
        // A position change waiting for approval: the new seat is planned and the position has a
        // role, but the grant only comes from active seats, which the repository returns.
        _planned.Add((_userId, Guid.NewGuid()));

        var changes = await Reconcile();

        Assert.Empty(changes);
        Assert.Empty(_added);
    }

    [Fact]
    public async Task Never_removes_a_directly_assigned_role()
    {
        _rows.Add(Row(Guid.NewGuid()));

        var changes = await Reconcile();

        Assert.Empty(changes);
        Assert.Empty(_removed);
    }

    [Fact]
    public async Task Moving_to_a_position_with_another_role_swaps_the_roles()
    {
        var oldRole = Row(Guid.NewGuid(), positionId: Guid.NewGuid());
        _rows.Add(oldRole);
        var newGrant = new PositionRoleGrant(_userId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _grants.Add(newGrant);

        var changes = await Reconcile();

        Assert.Equal(2, changes.Count);
        Assert.Same(oldRole, Assert.Single(_removed));
        Assert.Equal(newGrant.RoleId, Assert.Single(_added).RoleId);
    }

    [Fact]
    public async Task Moving_to_a_position_with_the_same_role_repoints_the_row_without_a_gap()
    {
        var roleId = Guid.NewGuid();
        var row = Row(roleId, positionId: Guid.NewGuid());
        _rows.Add(row);
        var grant = new PositionRoleGrant(_userId, roleId, Guid.NewGuid(), Guid.NewGuid());
        _grants.Add(grant);

        var changes = await Reconcile();

        Assert.Equal(PositionRoleChangeKind.Repointed, Assert.Single(changes).Kind);
        Assert.Empty(_removed);
        Assert.Empty(_added);
        Assert.Equal(grant.PositionId, row.SourcePositionId);
        Assert.Equal(grant.AccessTemplateId, row.SourcePositionAccessTemplateId);
    }

    [Fact]
    public async Task An_up_to_date_user_needs_no_change()
    {
        var grant = new PositionRoleGrant(_userId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _grants.Add(grant);
        _rows.Add(Row(grant.RoleId, grant.PositionId, grant.AccessTemplateId));

        Assert.Empty(await Reconcile());
    }

    [Fact]
    public async Task Without_grants_allowed_it_only_removes()
    {
        var stale = Row(Guid.NewGuid(), positionId: Guid.NewGuid());
        _rows.Add(stale);
        _grants.Add(new PositionRoleGrant(_userId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

        var changes = await Reconcile(new PositionRoleSyncOptions(_actingUserId, AllowGrants: false));

        Assert.Equal(PositionRoleChangeKind.Removed, Assert.Single(changes).Kind);
        Assert.Empty(_added);
        Assert.Same(stale, Assert.Single(_removed));
    }

    [Fact]
    public async Task A_preview_reports_the_changes_without_making_them()
    {
        var roleId = Guid.NewGuid();
        var moved = Row(roleId, positionId: Guid.NewGuid());
        var stale = Row(Guid.NewGuid(), positionId: Guid.NewGuid());
        _rows.AddRange([moved, stale]);
        var originalSource = moved.SourcePositionId;
        _grants.Add(new PositionRoleGrant(_userId, roleId, Guid.NewGuid(), Guid.NewGuid()));
        _grants.Add(new PositionRoleGrant(_userId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));

        var changes = await Reconcile(new PositionRoleSyncOptions(Guid.Empty, Apply: false));

        Assert.Equal(3, changes.Count);
        Assert.Empty(_added);
        Assert.Empty(_removed);
        Assert.Equal(originalSource, moved.SourcePositionId);
    }

    [Fact]
    public async Task Two_positions_granting_one_role_add_a_single_row()
    {
        var roleId = Guid.NewGuid();
        _grants.Add(new PositionRoleGrant(_userId, roleId, Guid.NewGuid(), Guid.NewGuid()));
        _grants.Add(new PositionRoleGrant(_userId, roleId, Guid.NewGuid(), Guid.NewGuid()));

        await Reconcile();

        Assert.Single(_added);
    }

    [Fact]
    public async Task Users_without_a_login_are_skipped()
    {
        var changes = await CreateSut().ReconcileUsersAsync(
            _tenantId, [Guid.Empty], new PositionRoleSyncOptions(_actingUserId));

        Assert.Empty(changes);
        _repository.Verify(r => r.ListGrantsForUsersAsync(
            It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Position_holders_are_reconciled()
    {
        var positionId = Guid.NewGuid();
        _repository
            .Setup(r => r.ListHolderUserIdsAsync(_tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([_userId]);
        _grants.Add(new PositionRoleGrant(_userId, Guid.NewGuid(), positionId, Guid.NewGuid()));

        var changes = await CreateSut().ReconcilePositionHoldersAsync(
            _tenantId, positionId, new PositionRoleSyncOptions(_actingUserId));

        Assert.Equal(PositionRoleChangeKind.Added, Assert.Single(changes).Kind);
    }
}
