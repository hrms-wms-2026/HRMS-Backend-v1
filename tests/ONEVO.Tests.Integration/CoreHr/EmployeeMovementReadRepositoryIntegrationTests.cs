using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.CoreHr;
using ONEVO.Tests.Integration.Support;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;

namespace ONEVO.Tests.Integration.CoreHr;

/// <summary>Runs the joiners &amp; leavers read query on SQL Server, so its LINQ is known to translate.</summary>
public sealed class EmployeeMovementReadRepositoryIntegrationTests : IAsyncLifetime
{
    private static readonly DateOnly From = new(2026, 10, 1), To = new(2026, 12, 31);

    private readonly SystemDateTimeProvider _clock = new();
    private string _connectionString = string.Empty;
    private Guid _tenantId;
    private Guid _legalEntityId;
    private Guid _departmentId;
    private Guid _oldPositionId;
    private Guid _newPositionId;

    public async Task InitializeAsync()
    {
        _connectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        await using var db = CreateContext();
        await EnsureLookupsAsync(db);

        _tenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _tenantId, Name = "Movement Tenant", Slug = "movement-tenant",
            CompanySizeRange = "51-200", Status = TenantStatus.Active,
        });
        _legalEntityId = Guid.NewGuid();
        db.LegalEntities.Add(new LegalEntity
        {
            Id = _legalEntityId, TenantId = _tenantId, Name = "Acme Co", CountryCode = "US", CurrencyCode = "USD",
        });
        _departmentId = Guid.NewGuid();
        db.Departments.Add(new Department
        {
            Id = _departmentId, TenantId = _tenantId, LegalEntityId = _legalEntityId,
            Name = "Engineering", Code = "ENG", IsActive = true,
        });
        _oldPositionId = Guid.NewGuid();
        _newPositionId = Guid.NewGuid();
        db.Positions.AddRange(
            new Position { Id = _oldPositionId, TenantId = _tenantId, LegalEntityId = _legalEntityId, Name = "Junior Developer" },
            new Position { Id = _newPositionId, TenantId = _tenantId, LegalEntityId = _legalEntityId, Name = "Developer" });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ListsPeopleEmployedInTheRange_WithLatestPositionAndOffboarding()
    {
        await using (var db = CreateContext())
        {
            var joiner = Seed(db, "UT1", new DateOnly(2026, 11, 2), EmploymentStatusIds.Active, null);
            Assign(db, joiner, _newPositionId, new DateOnly(2026, 11, 2), PositionAssignmentStatus.Active);

            var leaver = Seed(db, "UT2", new DateOnly(2022, 4, 1), EmploymentStatusIds.Resigned, new DateOnly(2026, 10, 31));
            Assign(db, leaver, _oldPositionId, new DateOnly(2022, 4, 1), PositionAssignmentStatus.Ended);
            Assign(db, leaver, _newPositionId, new DateOnly(2024, 6, 1), PositionAssignmentStatus.Ended);
            Offboard(db, leaver, "completed", "resignation", new DateOnly(2026, 10, 31), DateTimeOffset.Parse("2026-10-01T00:00:00Z"));
            Offboard(db, leaver, "cancelled", "resignation", new DateOnly(2026, 9, 30), DateTimeOffset.Parse("2026-09-01T00:00:00Z"));

            Seed(db, "UT3", new DateOnly(2020, 1, 1), EmploymentStatusIds.Terminated, new DateOnly(2026, 9, 30)); // left before
            Seed(db, "UT4", new DateOnly(2027, 1, 4), EmploymentStatusIds.Active, null);                          // joins after
            Seed(db, "UT5", new DateOnly(2021, 1, 1), EmploymentStatusIds.Active, null).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using var read = CreateContext();
        var rows = await new EfEmployeeMovementReadRepository(read).ListAsync(_tenantId, _legalEntityId, From, To);

        rows.Select(r => r.EmployeeNumber).Should().BeEquivalentTo(["UT1", "UT2"]);
        var joinerRow = rows.Single(r => r.EmployeeNumber == "UT1");
        joinerRow.Position.Should().Be("Developer");
        joinerRow.Department.Should().Be("Engineering");
        joinerRow.EmploymentType.Should().Be("Full-Time");
        joinerRow.Offboarding.Should().BeNull();

        var leaverRow = rows.Single(r => r.EmployeeNumber == "UT2");
        leaverRow.Position.Should().Be("Developer");
        leaverRow.TerminationDate.Should().Be(new DateOnly(2026, 10, 31));
        leaverRow.Offboarding!.Status.Should().Be("completed");
        leaverRow.Offboarding.Reason.Should().Be("resignation");
    }

    private EmployeeEntity Seed(ApplicationDbContext db, string number, DateOnly hired, int status, DateOnly? left)
    {
        var userId = Guid.NewGuid();
        var email = $"{number.ToLowerInvariant()}@movement.onevo.dev";
        db.Users.Add(new User
        {
            Id = userId, TenantId = _tenantId, Email = email, PasswordHash = "not-a-real-hash",
            FirstName = number, LastName = "Person", IsActive = true,
        });
        var employee = new EmployeeEntity
        {
            Id = Guid.NewGuid(), TenantId = _tenantId, UserId = userId, EmployeeNumber = number,
            FirstName = number, LastName = "Person", Email = email,
            LegalEntityId = _legalEntityId, DepartmentId = _departmentId,
            EmploymentStatusId = status, EmploymentTypeId = 1, HireDate = hired, TerminationDate = left,
        };
        db.Employees.Add(employee);
        return employee;
    }

    private void Assign(ApplicationDbContext db, EmployeeEntity employee, Guid positionId, DateOnly from, string status) =>
        db.PositionAssignments.Add(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment
        {
            Id = Guid.NewGuid(), TenantId = _tenantId, EmployeeId = employee.Id, PositionId = positionId,
            AssignmentKind = PositionAssignmentKind.PrimaryEmployment, AssignmentStatus = status, EffectiveFrom = from,
        });

    private void Offboard(
        ApplicationDbContext db, EmployeeEntity employee, string status, string reason, DateOnly lastDay, DateTimeOffset created) =>
        db.OffboardingRecords.Add(new OffboardingRecord
        {
            Id = Guid.NewGuid(), TenantId = _tenantId, EmployeeId = employee.Id, Reason = reason,
            LastWorkingDate = lastDay, KnowledgeRiskLevel = "low", Status = status,
            InitiatedById = employee.UserId, CreatedAt = created,
        });

    private ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseTestSqlServer(_connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        return new ApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), _clock),
            new SoftDeleteInterceptor(_clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            new TenantContextAccessor());
    }

    private static async Task EnsureLookupsAsync(ApplicationDbContext db)
    {
        foreach (var (id, code, label) in new[]
                 {
                     (EmploymentStatusIds.Active, "active", "Active"),
                     (EmploymentStatusIds.Terminated, "terminated", "Terminated"),
                     (EmploymentStatusIds.Offboarding, "offboarding", "Offboarding"),
                     (EmploymentStatusIds.Resigned, "resigned", "Resigned"),
                 })
        {
            if (!await db.EmploymentStatuses.AnyAsync(x => x.Id == id))
                db.EmploymentStatuses.Add(new EmploymentStatus { Id = id, Code = code, Label = label });
        }
        if (!await db.EmploymentTypes.AnyAsync(x => x.Id == 1))
            db.EmploymentTypes.Add(new EmploymentType { Id = 1, Code = "full_time", Label = "Full-Time" });
        await db.SaveChangesAsync();
    }
}
