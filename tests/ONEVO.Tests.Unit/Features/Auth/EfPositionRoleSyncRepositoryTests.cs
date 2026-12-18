using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;

namespace ONEVO.Tests.Unit.Features.Auth;

public sealed class EfPositionRoleSyncRepositoryTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task ListGrantsForUsersAsync_returns_the_role_of_the_users_active_primary_position()
    {
        await using var db = BuildInMemoryDb();
        var role = AddRole(db);
        var (userId, employeeId) = AddEmployee(db);
        var positionId = Guid.NewGuid();
        AddAssignment(db, employeeId, positionId);
        var template = AddTemplate(db, positionId, role.Id);
        await db.SaveChangesAsync();

        var grants = await new EfPositionRoleSyncRepository(db).ListGrantsForUsersAsync(_tenantId, [userId]);

        Assert.Equal(new PositionRoleGrant(userId, role.Id, positionId, template.Id), Assert.Single(grants));
    }

    [Theory]
    [InlineData(PositionAssignmentKind.PrimaryEmployment, PositionAssignmentStatus.Ended, true, false)]
    [InlineData(PositionAssignmentKind.PrimaryEmployment, PositionAssignmentStatus.Planned, true, false)]
    [InlineData(PositionAssignmentKind.AdditionalAuthority, PositionAssignmentStatus.Active, true, false)]
    [InlineData(PositionAssignmentKind.PrimaryEmployment, PositionAssignmentStatus.Active, false, false)]
    [InlineData(PositionAssignmentKind.PrimaryEmployment, PositionAssignmentStatus.Active, true, true)]
    public async Task ListGrantsForUsersAsync_ignores_ended_planned_and_additional_assignments_inactive_templates_and_deleted_roles(
        string kind, string status, bool templateActive, bool roleDeleted)
    {
        await using var db = BuildInMemoryDb();
        var role = AddRole(db, deleted: roleDeleted);
        var (userId, employeeId) = AddEmployee(db);
        var positionId = Guid.NewGuid();
        AddAssignment(db, employeeId, positionId, kind, status);
        AddTemplate(db, positionId, role.Id, templateActive);
        await db.SaveChangesAsync();

        var grants = await new EfPositionRoleSyncRepository(db).ListGrantsForUsersAsync(_tenantId, [userId]);

        Assert.Empty(grants);
    }

    [Fact]
    public async Task ListPlannedPositionsForUsersAsync_returns_only_planned_primary_seats()
    {
        await using var db = BuildInMemoryDb();
        var (userId, employeeId) = AddEmployee(db);
        var plannedPositionId = Guid.NewGuid();
        AddAssignment(db, employeeId, plannedPositionId, status: PositionAssignmentStatus.Planned);
        AddAssignment(db, employeeId, Guid.NewGuid());
        AddAssignment(db, employeeId, Guid.NewGuid(), status: PositionAssignmentStatus.Cancelled);
        await db.SaveChangesAsync();

        var planned = await new EfPositionRoleSyncRepository(db).ListPlannedPositionsForUsersAsync(_tenantId, [userId]);

        Assert.Equal((userId, plannedPositionId), Assert.Single(planned));
    }

    [Fact]
    public async Task ListHolderUserIdsAsync_returns_active_primary_holders_with_a_login()
    {
        await using var db = BuildInMemoryDb();
        var positionId = Guid.NewGuid();
        var (holderUserId, holderEmployeeId) = AddEmployee(db);
        var (_, endedEmployeeId) = AddEmployee(db);
        var (_, noLoginEmployeeId) = AddEmployee(db, userId: Guid.Empty);
        AddAssignment(db, holderEmployeeId, positionId);
        AddAssignment(db, endedEmployeeId, positionId, status: PositionAssignmentStatus.Ended);
        AddAssignment(db, noLoginEmployeeId, positionId);
        await db.SaveChangesAsync();

        var holders = await new EfPositionRoleSyncRepository(db).ListHolderUserIdsAsync(_tenantId, positionId);

        Assert.Equal(holderUserId, Assert.Single(holders));
    }

    [Fact]
    public async Task ListBackfillCandidatesAsync_includes_holders_and_users_with_position_sourced_rows_once()
    {
        await using var db = BuildInMemoryDb();
        var role = AddRole(db);
        var positionId = Guid.NewGuid();
        var (holderUserId, holderEmployeeId) = AddEmployee(db);
        AddAssignment(db, holderEmployeeId, positionId);
        AddTemplate(db, positionId, role.Id);
        // The holder also has a position-sourced row: still listed once.
        db.UserRoles.Add(new UserRole { TenantId = _tenantId, UserId = holderUserId, RoleId = role.Id, SourcePositionId = positionId });
        var movedAwayUserId = Guid.NewGuid();
        db.UserRoles.Add(new UserRole { TenantId = _tenantId, UserId = movedAwayUserId, RoleId = role.Id, SourcePositionId = Guid.NewGuid() });
        var directUserId = Guid.NewGuid();
        db.UserRoles.Add(new UserRole { TenantId = _tenantId, UserId = directUserId, RoleId = role.Id });
        await db.SaveChangesAsync();

        var candidates = await new EfPositionRoleSyncRepository(db).ListBackfillCandidatesAsync();

        Assert.Equal(
            new[] { holderUserId, movedAwayUserId }.OrderBy(id => id),
            candidates.Select(c => c.UserId).OrderBy(id => id));
        Assert.All(candidates, c => Assert.Equal(_tenantId, c.TenantId));
    }

    [Fact]
    public async Task Remove_deletes_the_row_on_save()
    {
        await using var db = BuildInMemoryDb();
        var role = AddRole(db);
        var userId = Guid.NewGuid();
        db.UserRoles.Add(new UserRole { TenantId = _tenantId, UserId = userId, RoleId = role.Id, SourcePositionId = Guid.NewGuid() });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new EfPositionRoleSyncRepository(db);
        var rows = await repository.ListUserRolesTrackedAsync(_tenantId, [userId]);
        repository.Remove(Assert.Single(rows));
        await db.SaveChangesAsync();

        Assert.Empty(await db.UserRoles.ToListAsync());
    }

    private Role AddRole(ApplicationDbContext db, bool deleted = false)
    {
        var role = new Role { Id = Guid.NewGuid(), TenantId = _tenantId, Name = "Project managers", IsDeleted = deleted };
        db.Roles.Add(role);
        return role;
    }

    private (Guid UserId, Guid EmployeeId) AddEmployee(ApplicationDbContext db, Guid? userId = null)
    {
        var employee = new EmployeeEntity
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            UserId = userId ?? Guid.NewGuid(),
            FirstName = "Ada",
            LastName = "Lovelace",
        };
        db.Employees.Add(employee);
        return (employee.UserId, employee.Id);
    }

    private void AddAssignment(
        ApplicationDbContext db,
        Guid employeeId,
        Guid positionId,
        string kind = PositionAssignmentKind.PrimaryEmployment,
        string status = PositionAssignmentStatus.Active)
    {
        db.PositionAssignments.Add(new PositionAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            EmployeeId = employeeId,
            PositionId = positionId,
            AssignmentKind = kind,
            AssignmentStatus = status,
            EffectiveFrom = new DateOnly(2026, 1, 1),
        });
    }

    private PositionAccessTemplate AddTemplate(ApplicationDbContext db, Guid positionId, Guid roleId, bool isActive = true)
    {
        var template = new PositionAccessTemplate
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            PositionId = positionId,
            RoleId = roleId,
            IsActive = isActive,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.PositionAccessTemplates.Add(template);
        return template;
    }

    private static ApplicationDbContext BuildInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var dateTimeProvider = new Mock<IDateTimeProvider>();
        return new ApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new Mock<ICurrentUser>().Object, dateTimeProvider.Object),
            new SoftDeleteInterceptor(dateTimeProvider.Object),
            new DomainEventDispatchInterceptor(new Mock<IPublisher>().Object),
            new Mock<ITenantContext>().Object);
    }
}
