using FluentAssertions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Balance.Queries.GetMyLeaveWorkWindow;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Balance;

public class GetMyLeaveWorkWindowQueryHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    private static IDateTimeProvider Clock()
    {
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(x => x.UtcNow).Returns(Now);
        clock.SetupGet(x => x.Today).Returns(DateOnly.FromDateTime(Now.UtcDateTime));
        return clock.Object;
    }

    private static IEmployeeWorkScheduleProvider NoSchedules()
    {
        var provider = new Mock<IEmployeeWorkScheduleProvider>();
        provider.Setup(x => x.LoadAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(EmployeeWorkScheduleLookup.Empty);
        return provider.Object;
    }

    [Fact]
    public async Task Handle_WhenOverrideInForce_ReturnsOverrideWindow()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var legalEntityId = Guid.NewGuid();
        var employee = new Employee
        {
            Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, LegalEntityId = legalEntityId,
            FirstName = "Priya", LastName = "Nair", EmployeeNumber = "E1", HireDate = new DateOnly(2024, 1, 1)
        };
        var legalEntity = new LegalEntity
        {
            Id = legalEntityId, TenantId = tenantId, Name = "Acme",
            WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(18, 0), BreakDurationMinutes = 60,
            Timezone = "UTC"
        };
        var today = new DateOnly(2026, 12, 9);
        var inForce = new EmployeeWorkSchedule
        {
            Id = Guid.NewGuid(), TenantId = tenantId, EmployeeId = employee.Id, EffectiveFrom = today.AddDays(-3),
            Start = new TimeOnly(7, 0), End = new TimeOnly(15, 0), BreakMinutes = 30, WorkingDays = "[1,2,3,4,5]"
        };
        var later = new EmployeeWorkSchedule
        {
            Id = Guid.NewGuid(), TenantId = tenantId, EmployeeId = employee.Id, EffectiveFrom = today.AddDays(5),
            Start = new TimeOnly(12, 0), End = new TimeOnly(20, 0), BreakMinutes = 0, WorkingDays = "[1,2,3,4,5]"
        };

        var currentUser = new Mock<ICurrentUser>();
        var employees = new Mock<IEmployeeRepository>();
        var legalEntities = new Mock<ILegalEntityRepository>();
        var schedules = new Mock<IEmployeeWorkScheduleProvider>();
        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.TenantId).Returns(tenantId);
        currentUser.SetupGet(x => x.UserId).Returns(userId);
        employees.Setup(x => x.GetByUserIdAsync(tenantId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        legalEntities.Setup(x => x.GetByIdForTenantAsync(tenantId, legalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(legalEntity);
        schedules.Setup(x => x.LoadAsync(tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeWorkScheduleLookup(new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>>
            {
                [employee.Id] = [inForce, later]
            }));

        var handler = new GetMyLeaveWorkWindowQueryHandler(
            currentUser.Object, employees.Object, legalEntities.Object, schedules.Object, Clock());
        var result = await handler.Handle(new GetMyLeaveWorkWindowQuery(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WorkStartTime.Should().Be(new TimeOnly(7, 0));
        result.Value.WorkEndTime.Should().Be(new TimeOnly(15, 0));
        result.Value.BreakDurationMinutes.Should().Be(30);
        result.Value.Timezone.Should().Be("UTC");
    }

    [Fact]
    public async Task Handle_ReturnsWorkWindowFromEmployeeLegalEntity()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var legalEntityId = Guid.NewGuid();
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = userId,
            LegalEntityId = legalEntityId,
            FirstName = "Priya",
            LastName = "Nair",
            EmployeeNumber = "E1",
            HireDate = new DateOnly(2024, 1, 1)
        };
        var legalEntity = new LegalEntity
        {
            Id = legalEntityId,
            TenantId = tenantId,
            Name = "Acme",
            WorkStartTime = new TimeOnly(9, 0),
            WorkEndTime = new TimeOnly(18, 0),
            BreakDurationMinutes = 60,
            Timezone = "Asia/Colombo"
        };

        var currentUser = new Mock<ICurrentUser>();
        var employees = new Mock<IEmployeeRepository>();
        var legalEntities = new Mock<ILegalEntityRepository>();
        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.TenantId).Returns(tenantId);
        currentUser.SetupGet(x => x.UserId).Returns(userId);
        employees.Setup(x => x.GetByUserIdAsync(tenantId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        legalEntities.Setup(x => x.GetByIdForTenantAsync(tenantId, legalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(legalEntity);

        var handler = new GetMyLeaveWorkWindowQueryHandler(currentUser.Object, employees.Object, legalEntities.Object, NoSchedules(), Clock());
        var result = await handler.Handle(new GetMyLeaveWorkWindowQuery(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WorkStartTime.Should().Be(new TimeOnly(9, 0));
        result.Value.WorkEndTime.Should().Be(new TimeOnly(18, 0));
        result.Value.BreakDurationMinutes.Should().Be(60);
        result.Value.Timezone.Should().Be("Asia/Colombo");
    }

    [Fact]
    public async Task Handle_WhenLegalEntityUnset_ReturnsEmptyWindow()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = userId,
            LegalEntityId = null,
            FirstName = "Priya",
            LastName = "Nair",
            EmployeeNumber = "E1",
            HireDate = new DateOnly(2024, 1, 1)
        };

        var currentUser = new Mock<ICurrentUser>();
        var employees = new Mock<IEmployeeRepository>();
        var legalEntities = new Mock<ILegalEntityRepository>();
        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.TenantId).Returns(tenantId);
        currentUser.SetupGet(x => x.UserId).Returns(userId);
        employees.Setup(x => x.GetByUserIdAsync(tenantId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);

        var handler = new GetMyLeaveWorkWindowQueryHandler(currentUser.Object, employees.Object, legalEntities.Object, NoSchedules(), Clock());
        var result = await handler.Handle(new GetMyLeaveWorkWindowQuery(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WorkStartTime.Should().BeNull();
        result.Value.WorkEndTime.Should().BeNull();
        legalEntities.Verify(
            x => x.GetByIdForTenantAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
