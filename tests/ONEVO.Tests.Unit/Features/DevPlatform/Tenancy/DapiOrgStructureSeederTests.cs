using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeHierarchyClosure.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.SharedPlatform.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;
using ONEVO.Infrastructure.Persistence.Seeders;
using ONEVO.Infrastructure.Services.TimeAttendance;
using ONEVO.Tests.Unit.Features.Auth;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Tenancy;

/// <summary>
/// DapiOrgStructureSeeder on a SQLite in-memory database, after DevSmokeTestTenantSeeder has
/// seeded the dapi tenant, owner and legal entity (same harness as DevSmokeTestTenantSeederTests).
/// </summary>
public sealed class DapiOrgStructureSeederTests : IDisposable
{
    private static readonly Guid DapiTenantId = Guid.Parse("6b0874ab-71db-401f-859f-bdd50c1317fb");
    private static readonly Guid DapiOwnerUserId = Guid.Parse("cd49a0c2-e978-4055-b8be-7d46a3727e94");

    private readonly string _connectionString;
    private readonly SqliteConnection _masterConnection;
    private readonly TestClock _clock = new();

    public DapiOrgStructureSeederTests()
    {
        var databaseName = $"dapi_org_structure_seeder_tests_{Guid.NewGuid():N}";
        _connectionString = $"Data Source={databaseName};Mode=Memory;Cache=Shared;Foreign Keys=False";

        _masterConnection = new SqliteConnection(_connectionString);
        _masterConnection.Open();

        using var schemaContext = CreateContext();
        schemaContext.Database.EnsureCreated();
        schemaContext.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS global_email_directory (
                email TEXT NOT NULL,
                tenant_id TEXT NOT NULL,
                created_at TEXT NOT NULL DEFAULT '',
                PRIMARY KEY (email, tenant_id)
            );
            """);
    }

    public void Dispose()
    {
        _masterConnection.Dispose();
    }

    private ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new SqliteTestApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), _clock),
            new SoftDeleteInterceptor(_clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            new TenantContextAccessor());
    }

    private static async Task SeedPermissionsAsync(ApplicationDbContext db)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => db);
        var sp = services.BuildServiceProvider();
        var seeder = new PermissionSeeder(sp, NullLogger<PermissionSeeder>.Instance);
        var method = typeof(PermissionSeeder).GetMethod(
            "SeedPermissionsAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await (Task)method.Invoke(seeder, [db, CancellationToken.None])!;
    }

    private static async Task SeedLookupDataAsync(ApplicationDbContext db)
    {
        if (!await db.EmploymentTypes.AnyAsync())
        {
            db.EmploymentTypes.Add(new EmploymentType { Id = 1, Code = "full_time", Label = "Full-Time" });
        }
        if (!await db.EmploymentStatuses.AnyAsync())
        {
            db.EmploymentStatuses.Add(new EmploymentStatus { Id = 1, Code = "active", Label = "Active" });
        }
        await db.SaveChangesAsync();
    }

    private static readonly string[] CanonicalPhase1Modules =
    [
        "org_structure", "core_hr", "leave", "calendar", "time_attendance",
        "monitoring", "discrepancy_engine", "identity_verification",
        "exception_engine", "productivity_analytics", "desktop_agent_gateway",
        "worksync_foundation", "projects", "objectives_milestones", "tasks",
        "boards", "planning_sprints"
    ];

    private static async Task SeedSubscriptionPlanAsync(ApplicationDbContext db)
    {
        if (await db.SubscriptionPlans.AnyAsync(p => p.Code == "starter_51_200"))
        {
            return;
        }

        db.SubscriptionPlans.Add(new SubscriptionPlan
        {
            Id = Guid.NewGuid(),
            Name = "Starter",
            Code = "starter_51_200",
            Tier = "starter",
            CompanySizeRange = "51-200",
            IncludedModulesJson = System.Text.Json.JsonSerializer.Serialize(CanonicalPhase1Modules)
        });
        await db.SaveChangesAsync();
    }

    private static async Task RunDevSmokeSeederAsync(ApplicationDbContext db)
    {
        await SeedPermissionsAsync(db);
        await SeedLookupDataAsync(db);
        await SeedSubscriptionPlanAsync(db);

        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed-password");
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.UtcNow);

        await DevSmokeTestTenantSeeder.SeedAsync(
            db,
            new TenantContextAccessor(),
            hasher.Object,
            new Mock<IEncryptionService>().Object,
            new ConfigurationBuilder().Build(),
            new WorkModeSeeder(new EfWorkModeRepository(db), clock.Object),
            CancellationToken.None);
    }

    private static async Task RunOrgStructureSeederAsync(ApplicationDbContext db)
    {
        var closures = new Mock<IEmployeeHierarchyClosureRepository>();
        closures
            .Setup(c => c.RebuildAsync(DapiTenantId, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await DapiOrgStructureSeeder.SeedAsync(
            db, new TenantContextAccessor(), closures.Object, CancellationToken.None);
    }

    [Fact]
    public async Task SeedAsync_CreatesTheFiveDepartmentsAndNinePositionsWithReportingLines()
    {
        using (var db = CreateContext())
        {
            await RunDevSmokeSeederAsync(db);
            await RunOrgStructureSeederAsync(db);
        }

        using var verify = CreateContext();
        var departments = await verify.Departments
            .Where(d => d.TenantId == DapiTenantId)
            .ToListAsync();
        departments.Select(d => d.Name).Should().BeEquivalentTo(
        [
            "Admin department", "Executive department", "Engineering department",
            "HR department", "Marketing department"
        ]);

        var positions = await verify.Positions
            .Where(p => p.TenantId == DapiTenantId)
            .ToListAsync();
        positions.Should().HaveCount(9);

        string? ReportsTo(string name)
        {
            var parentId = positions.Single(p => p.Name == name).ReportsToPositionId;
            return parentId is null ? null : positions.Single(p => p.Id == parentId).Name;
        }

        ReportsTo("admin").Should().BeNull();
        ReportsTo("CEO").Should().Be("admin");
        ReportsTo("Manager").Should().Be("CEO");
        ReportsTo("HR").Should().Be("CEO");
        ReportsTo("Team lead").Should().Be("Manager");
        ReportsTo("Project coordinator").Should().Be("Manager");
        ReportsTo("Developer").Should().Be("Team lead");
        ReportsTo("Marketing lead").Should().Be("Manager");
        ReportsTo("Marketing executive").Should().Be("Marketing lead");

        positions.Single(p => p.Name == "CEO").MaxOccupancy.Should().Be(1);
        positions.Where(p => p.Name != "CEO").Should().OnlyContain(p => p.MaxOccupancy == 10);

        var departmentNameById = departments.ToDictionary(d => d.Id, d => d.Name);
        departmentNameById[positions.Single(p => p.Name == "Developer").DepartmentId!.Value]
            .Should().Be("Engineering department");
        departmentNameById[positions.Single(p => p.Name == "Marketing executive").DepartmentId!.Value]
            .Should().Be("Marketing department");
    }

    [Fact]
    public async Task SeedAsync_GivesEveryPositionItsDefaultSystemRole()
    {
        using (var db = CreateContext())
        {
            await RunDevSmokeSeederAsync(db);
            await RunOrgStructureSeederAsync(db);
        }

        using var verify = CreateContext();
        var positions = await verify.Positions.Where(p => p.TenantId == DapiTenantId).ToListAsync();
        var roles = await verify.Roles.Where(r => r.TenantId == DapiTenantId).ToListAsync();
        var templates = await verify.PositionAccessTemplates.Where(t => t.TenantId == DapiTenantId).ToListAsync();

        templates.Should().HaveCount(9);
        templates.Should().OnlyContain(t => t.IsActive && !t.RequiresApproval);

        string RoleOf(string positionName)
        {
            var positionId = positions.Single(p => p.Name == positionName).Id;
            var roleId = templates.Single(t => t.PositionId == positionId).RoleId;
            return roles.Single(r => r.Id == roleId).Name;
        }

        RoleOf("admin").Should().Be("General Manager");
        RoleOf("CEO").Should().Be("General Manager");
        RoleOf("Manager").Should().Be("Manager");
        RoleOf("HR").Should().Be("HR Manager");
        RoleOf("Team lead").Should().Be("Manager");
        RoleOf("Project coordinator").Should().Be("Manager");
        RoleOf("Developer").Should().Be("Employee");
        RoleOf("Marketing lead").Should().Be("Manager");
        RoleOf("Marketing executive").Should().Be("Employee");
    }

    [Fact]
    public async Task SeedAsync_PlacesOnlyTheOwnerInTheAdminPosition()
    {
        using (var db = CreateContext())
        {
            await RunDevSmokeSeederAsync(db);
            await RunOrgStructureSeederAsync(db);
        }

        using var verify = CreateContext();
        var owner = await verify.Employees.SingleAsync(e => e.TenantId == DapiTenantId && e.UserId == DapiOwnerUserId);
        var assignments = await verify.PositionAssignments
            .Where(a => a.TenantId == DapiTenantId && a.AssignmentStatus == PositionAssignmentStatus.Active)
            .ToListAsync();

        assignments.Should().ContainSingle();
        assignments[0].EmployeeId.Should().Be(owner.Id);
        var adminPosition = await verify.Positions.SingleAsync(p => p.TenantId == DapiTenantId && p.Name == "admin");
        assignments[0].PositionId.Should().Be(adminPosition.Id);
        owner.DepartmentId.Should().Be(adminPosition.DepartmentId);

        (await verify.Employees.CountAsync(e => e.TenantId == DapiTenantId)).Should().Be(1);
    }

    [Fact]
    public async Task SeedAsync_RunTwice_DoesNotDuplicateRows()
    {
        using (var db = CreateContext())
        {
            await RunDevSmokeSeederAsync(db);
            await RunOrgStructureSeederAsync(db);
        }
        using (var db = CreateContext())
        {
            await RunOrgStructureSeederAsync(db);
        }

        using var verify = CreateContext();
        (await verify.Departments.CountAsync(d => d.TenantId == DapiTenantId)).Should().Be(5);
        (await verify.Positions.CountAsync(p => p.TenantId == DapiTenantId)).Should().Be(9);
        (await verify.PositionAccessTemplates.CountAsync(t => t.TenantId == DapiTenantId)).Should().Be(9);
        (await verify.PositionAssignments.CountAsync(a => a.TenantId == DapiTenantId)).Should().Be(1);
        (await verify.Roles.CountAsync(r => r.TenantId == DapiTenantId && r.Name == "Manager")).Should().Be(1);
    }

    private sealed class TestClock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow.UtcDateTime);
    }
}
