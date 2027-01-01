using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement.Common;

public class CallerIdentityResolverTests
{
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEntityAssetRepository> _entityAssets = new();
    private readonly CallerIdentityResolver _sut;

    public CallerIdentityResolverTests()
    {
        _entityAssets.Setup(r => r.GetPrimaryFileIdsByOwnerAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid>());
        _sut = new CallerIdentityResolver(_employees.Object, _entityAssets.Object);
    }

    [Fact]
    public async Task ResolveCallerEmployeeIdAsync_EmployeeExists_ReturnsEmployeeId()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var employee = new Employee { Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId };
        _employees.Setup(e => e.GetByUserIdAsync(tenantId, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(employee);

        var result = await _sut.ResolveCallerEmployeeIdAsync(tenantId, userId, CancellationToken.None);

        Assert.Equal(employee.Id, result);
    }

    [Fact]
    public async Task ResolveCallerEmployeeIdAsync_NoEmployeeRecord_ReturnsNull()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        _employees.Setup(e => e.GetByUserIdAsync(tenantId, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Employee?)null);

        var result = await _sut.ResolveCallerEmployeeIdAsync(tenantId, userId, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task ResolveDisplayNamesByEmployeeIdAsync_ExistingEmployees_ReturnsNameForEachId()
    {
        var tenantId = Guid.NewGuid();
        var employeeId1 = Guid.NewGuid();
        var employeeId2 = Guid.NewGuid();
        SetupEmployees(tenantId,
            new Employee { Id = employeeId1, TenantId = tenantId, FirstName = "Ada", LastName = "Lovelace" },
            new Employee { Id = employeeId2, TenantId = tenantId, FirstName = "Grace", LastName = "Hopper" });

        var result = await _sut.ResolveDisplayNamesByEmployeeIdAsync(tenantId, [employeeId1, employeeId2], CancellationToken.None);

        Assert.Equal("Ada Lovelace", result[employeeId1]);
        Assert.Equal("Grace Hopper", result[employeeId2]);
    }

    [Fact]
    public async Task ResolveDisplayNamesByEmployeeIdAsync_MissingEmployee_OmittedFromResult()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        SetupEmployees(tenantId);

        var result = await _sut.ResolveDisplayNamesByEmployeeIdAsync(tenantId, [employeeId], CancellationToken.None);

        Assert.False(result.ContainsKey(employeeId));
    }

    [Fact]
    public async Task Names_and_identities_load_every_employee_in_one_call()
    {
        var tenantId = Guid.NewGuid();
        var ada = new Employee { Id = Guid.NewGuid(), TenantId = tenantId, FirstName = "Ada", LastName = "Lovelace" };
        var grace = new Employee { Id = Guid.NewGuid(), TenantId = tenantId, FirstName = "Grace", LastName = "Hopper" };
        var missing = Guid.NewGuid();
        var avatar = Guid.NewGuid();
        SetupEmployees(tenantId, ada, grace);
        _entityAssets.Setup(r => r.GetPrimaryFileIdsByOwnerAsync(
                tenantId, It.IsAny<string>(), It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid> { [ada.Id] = avatar });
        Guid[] ids = [grace.Id, missing, ada.Id, grace.Id];

        var names = await _sut.ResolveDisplayNamesByEmployeeIdAsync(tenantId, ids, CancellationToken.None);
        var identities = await _sut.ResolveIdentitiesByEmployeeIdAsync(tenantId, ids, CancellationToken.None);

        // Same entries, in the order asked for, as the one-by-one lookup gave.
        Assert.Equal([(grace.Id, "Grace Hopper"), (ada.Id, "Ada Lovelace")], names.Select(n => (n.Key, n.Value)));
        Assert.Equal(new EmployeeIdentityDto("Ada Lovelace", avatar), identities[ada.Id]);
        Assert.Equal(new EmployeeIdentityDto("Grace Hopper", null), identities[grace.Id]);
        Assert.Equal(2, identities.Count);
        _employees.Verify(e => e.ListByIdsAsync(tenantId,
            It.Is<IReadOnlyCollection<Guid>>(c => c.Count == 3), It.IsAny<CancellationToken>()), Times.Exactly(2));
        _employees.Verify(e => e.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void SetupEmployees(Guid tenantId, params Employee[] found) =>
        _employees.Setup(e => e.ListByIdsAsync(tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(found.ToDictionary(e => e.Id));
}
