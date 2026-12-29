using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.Commands.BackfillPositionRoles;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Tests.Unit.Fakes;

namespace ONEVO.Tests.Unit.Features.Auth;

public sealed class BackfillPositionRolesCommandHandlerTests
{
    private readonly Guid _tenantA = Guid.NewGuid();
    private readonly Guid _tenantB = Guid.NewGuid();
    private readonly Guid _userA = Guid.NewGuid();
    private readonly Guid _userB = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private readonly Mock<IPositionRoleSyncRepository> _repository = new();
    private readonly Mock<IPositionRoleSync> _sync = new();
    private readonly Mock<IWritableTenantContext> _tenantContext = new();
    private readonly FakeUnitOfWork _unitOfWork = new();

    public BackfillPositionRolesCommandHandlerTests()
    {
        _repository
            .Setup(r => r.ListBackfillCandidatesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PositionRoleSyncCandidate(_tenantA, _userA), new PositionRoleSyncCandidate(_tenantB, _userB)]);
        _sync
            .Setup(s => s.ReconcileUsersAsync(_tenantA, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<PositionRoleSyncOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PositionRoleChange(_tenantA, _userA, _roleId, Guid.NewGuid(), PositionRoleChangeKind.Added)]);
        _sync
            .Setup(s => s.ReconcileUsersAsync(_tenantB, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<PositionRoleSyncOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _repository
            .Setup(r => r.DescribeAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                (IReadOnlyDictionary<Guid, string>)new Dictionary<Guid, string> { [_roleId] = "Project managers" },
                (IReadOnlyDictionary<Guid, string>)new Dictionary<Guid, string> { [_userA] = "dev@example.test" }));
    }

    private BackfillPositionRolesCommandHandler CreateHandler() =>
        new(_repository.Object, _sync.Object, _unitOfWork, _tenantContext.Object);

    [Fact]
    public async Task A_preview_reports_the_changes_and_saves_nothing()
    {
        var result = await CreateHandler().Handle(new BackfillPositionRolesCommand(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var report = result.Value!;
        Assert.False(report.Applied);
        Assert.Equal(2, report.UsersScanned);
        Assert.Equal(1, report.RolesAdded);
        var item = Assert.Single(report.Items);
        Assert.Equal("dev@example.test", item.UserEmail);
        Assert.Equal("Project managers", item.RoleName);
        Assert.Equal("added", item.Change);
        Assert.Equal(0, _unitOfWork.SaveCallCount);
        _tenantContext.Verify(t => t.SetAdminMode(), Times.Once);
        _sync.Verify(s => s.ReconcileUsersAsync(
            It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.Is<PositionRoleSyncOptions>(o => !o.Apply), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Apply_saves_once_per_tenant_that_changed()
    {
        var result = await CreateHandler().Handle(new BackfillPositionRolesCommand(Apply: true), CancellationToken.None);

        Assert.True(result.Value!.Applied);
        // Tenant B had nothing to change.
        Assert.Equal(1, _unitOfWork.SaveCallCount);
        _sync.Verify(s => s.ReconcileUsersAsync(
            _tenantA, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == _userA),
            It.Is<PositionRoleSyncOptions>(o => o.Apply && o.AssignedBy == Guid.Empty), It.IsAny<CancellationToken>()), Times.Once);
    }
}
