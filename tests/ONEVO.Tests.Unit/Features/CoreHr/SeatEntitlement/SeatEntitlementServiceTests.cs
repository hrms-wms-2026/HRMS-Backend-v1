using Microsoft.EntityFrameworkCore;
using MediatR;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.SharedPlatform.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Services.CoreHr.SeatEntitlement;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;

namespace ONEVO.Tests.Unit.Features.CoreHr.SeatEntitlement;

public sealed class SeatEntitlementServiceTests
{
    [Fact]
    public async Task EvaluateAsync_ReturnsUndetermined_WhenNoSubscriptionRecordExists()
    {
        await using var db = BuildInMemoryDb();
        var service = new SeatEntitlementService(db);

        var decision = await service.EvaluateAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(SeatDecisionStatus.Undetermined, decision.Status);
        Assert.Null(decision.PurchasedSeats);
        Assert.Null(decision.AvailableSeats);
        Assert.False(decision.RequestSeatIncreaseAvailable);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsUndetermined_WhenSubscriptionPolicyIsIncomplete()
    {
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new SeatEntitlementService(db);
        var decision = await service.EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(SeatDecisionStatus.Undetermined, decision.Status);
        Assert.Null(decision.PurchasedSeats);
        Assert.True(decision.RequestSeatIncreaseAvailable);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsApproved_WhenIncludedCapacityExists()
    {
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId, includedSeats: 2, overageAllowed: false));
        db.Employees.Add(NewEmployee(tenantId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var decision = await new SeatEntitlementService(db).EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(SeatDecisionStatus.Approved, decision.Status);
    }

    [Fact]
    public async Task EvaluateAsync_CountsActiveEmployeesForTheGivenTenantOnly()
    {
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        db.Employees.AddRange(NewEmployee(tenantId), NewEmployee(tenantId), NewEmployee(otherTenantId));
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var decision = await new SeatEntitlementService(db).EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(2, decision.ActiveEmployeeCount);
    }

    [Theory]
    [InlineData(EmploymentStatusIds.Active, true)]
    [InlineData(EmploymentStatusIds.OnLeave, true)]
    [InlineData(EmploymentStatusIds.Suspended, true)]
    [InlineData(EmploymentStatusIds.Terminated, false)]
    [InlineData(EmploymentStatusIds.Offboarding, true)]
    [InlineData(EmploymentStatusIds.Resigned, false)]
    public async Task EvaluateAsync_GivesTheSeatBack_OnlyWhenTheEmployeeHasLeft(int statusId, bool usesSeat)
    {
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        db.Employees.Add(NewEmployee(tenantId, statusId));
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId, includedSeats: 1, overageAllowed: false));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var decision = await new SeatEntitlementService(db).EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(usesSeat ? 1 : 0, decision.ActiveEmployeeCount);
        Assert.Equal(usesSeat ? SeatDecisionStatus.Blocked : SeatDecisionStatus.Approved, decision.Status);
    }

    [Fact]
    public async Task GetUsageAsync_MatchesEvaluateAsync_ForEveryTenantOnThePage()
    {
        await using var db = BuildInMemoryDb();
        var mixed = Guid.NewGuid();
        var noSubscription = Guid.NewGuid();
        var empty = Guid.NewGuid();
        db.Employees.AddRange(Enumerable.Range(1, 6).Select(statusId => NewEmployee(mixed, statusId)));
        db.Employees.Add(NewEmployee(noSubscription));
        db.Set<TenantSubscription>().AddRange(NewSubscription(mixed, includedSeats: 20), NewSubscription(empty));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new SeatEntitlementService(db);

        var usage = await service.GetUsageAsync([mixed, noSubscription, empty], CancellationToken.None);

        Assert.Equal(new SeatUsage(4, 20), usage[mixed]);
        Assert.Equal(new SeatUsage(1, null), usage[noSubscription]);
        Assert.Equal(new SeatUsage(0, null), usage[empty]);
        foreach (var (tenantId, seats) in usage)
            Assert.Equal((await service.EvaluateAsync(tenantId, CancellationToken.None)).ActiveEmployeeCount, seats.UsedSeats);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsBlocked_WhenCapacityIsExhaustedAndOverageIsDisabled()
    {
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        db.Employees.Add(NewEmployee(tenantId));
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId, includedSeats: 1, overageAllowed: false));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var decision = await new SeatEntitlementService(db).EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(SeatDecisionStatus.Blocked, decision.Status);
        Assert.Equal(0, decision.PendingReservedSeats);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsApproved_ForDevSmokeTenantSeatPolicy_WhenEmployeeCountIsBelowIncludedSeats()
    {
        // Mirrors the local-dev seat policy DevSmokeTestTenantSeeder now stamps onto the
        // Acme/Dapi subscriptions (IncludedSeats: 25, OverageAllowed: false) with a handful of
        // employees, well under capacity.
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        db.Employees.AddRange(NewEmployee(tenantId), NewEmployee(tenantId), NewEmployee(tenantId));
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId, includedSeats: 25, overageAllowed: false));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var decision = await new SeatEntitlementService(db).EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(SeatDecisionStatus.Approved, decision.Status);
        Assert.Equal(22, decision.AvailableSeats);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsApproved_WhenCapacityIsExhaustedAndOverageIsAllowed()
    {
        await using var db = BuildInMemoryDb();
        var tenantId = Guid.NewGuid();
        db.Employees.Add(NewEmployee(tenantId));
        db.Set<TenantSubscription>().Add(NewSubscription(tenantId, includedSeats: 1, overageAllowed: true));
        await db.SaveChangesAsync();

        var decision = await new SeatEntitlementService(db).EvaluateAsync(tenantId, CancellationToken.None);

        Assert.Equal(SeatDecisionStatus.Approved, decision.Status);
        Assert.True(decision.OverageAllowed);
    }

    private static TenantSubscription NewSubscription(Guid tenantId, int? includedSeats = null, bool? overageAllowed = null) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        PlanId = Guid.NewGuid(),
        CurrentPeriodStart = DateOnly.FromDateTime(DateTime.UtcNow),
        CurrentPeriodEnd = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)),
        ContractStartDate = DateOnly.FromDateTime(DateTime.UtcNow),
        CompanySizeRange = "51-200",
        IncludedSeats = includedSeats,
        OverageAllowed = overageAllowed,
    };

    private static EmployeeEntity NewEmployee(Guid tenantId, int statusId = EmploymentStatusIds.Active) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        UserId = Guid.NewGuid(),
        EmployeeNumber = Guid.NewGuid().ToString("N")[..8],
        FirstName = "Test",
        LastName = "Employee",
        Email = $"{Guid.NewGuid():N}@test.dev",
        HireDate = DateOnly.FromDateTime(DateTime.UtcNow),
        EmploymentStatusId = statusId,
    };

    private static OnboardingDraft NewDraft(Guid tenantId, string status) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        FirstName = "Pending",
        LastName = "Hire",
        WorkEmail = $"{Guid.NewGuid():N}@test.dev",
        LegalEntityId = Guid.NewGuid(),
        EmploymentType = "full_time",
        WorkModeId = Guid.NewGuid(),
        StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
        Status = status,
        StartedById = Guid.NewGuid(),
    };

    private static ApplicationDbContext BuildInMemoryDb()
    {
        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString());

        var currentUser = new Mock<ICurrentUser>();
        var dateTimeProvider = new Mock<IDateTimeProvider>();
        var publisher = new Mock<IPublisher>();
        var tenantContext = new Mock<ITenantContext>();

        var auditInterceptor = new AuditableEntityInterceptor(currentUser.Object, dateTimeProvider.Object);
        var softDeleteInterceptor = new SoftDeleteInterceptor(dateTimeProvider.Object);
        var domainEventInterceptor = new DomainEventDispatchInterceptor(publisher.Object);

        return new ApplicationDbContext(
            optionsBuilder.Options,
            auditInterceptor,
            softDeleteInterceptor,
            domainEventInterceptor,
            tenantContext.Object);
    }
}
