using Moq;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;
using Xunit;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class AttendanceTodayStateServiceTests
{
    [Fact]
    public async Task ResolveContextAsync_WithExplicitIdentity_IgnoresCurrentUser()
    {
        var explicitTenantId = Guid.NewGuid();
        var explicitUserId = Guid.NewGuid();
        var currentUserTenantId = Guid.NewGuid();
        var currentUserUserId = Guid.NewGuid();

        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(c => c.IsAuthenticated).Returns(true);
        currentUser.Setup(c => c.TenantId).Returns(currentUserTenantId);
        currentUser.Setup(c => c.UserId).Returns(currentUserUserId);

        var employees = new Mock<IEmployeeRepository>();
        var expectedEmployee = new Employee
        {
            Id = Guid.NewGuid(),
            TenantId = explicitTenantId,
            UserId = explicitUserId,
            LegalEntityId = Guid.NewGuid()
        };
        employees.Setup(e => e.GetDefaultForUserAsync(explicitTenantId, explicitUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedEmployee);
        // GetDefaultForUserAsync for the currentUser ids is deliberately not set up — if the
        // implementation wrongly falls back to ICurrentUser, Moq's default (null) makes
        // ResolveContextAsync return NotFound and the assertion below fails.

        var sut = CreateSut(currentUser.Object, employees.Object);

        var result = await sut.ResolveContextAsync(explicitTenantId, explicitUserId, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedEmployee.Id, result.Value!.Employee.Id);
    }

    [Fact]
    public async Task ResolveContextAsync_Parameterless_StillDelegatesToCurrentUser()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(c => c.IsAuthenticated).Returns(true);
        currentUser.Setup(c => c.TenantId).Returns(tenantId);
        currentUser.Setup(c => c.UserId).Returns(userId);

        var employees = new Mock<IEmployeeRepository>();
        var expectedEmployee = new Employee
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = userId,
            LegalEntityId = Guid.NewGuid()
        };
        employees.Setup(e => e.GetDefaultForUserAsync(tenantId, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedEmployee);

        var sut = CreateSut(currentUser.Object, employees.Object);

        var result = await sut.ResolveContextAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedEmployee.Id, result.Value!.Employee.Id);
    }

    [Fact]
    public async Task ResolveContextAsync_Parameterless_NotAuthenticated_ReturnsForbidden()
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(c => c.IsAuthenticated).Returns(false);
        var employees = new Mock<IEmployeeRepository>();

        var sut = CreateSut(currentUser.Object, employees.Object);

        var result = await sut.ResolveContextAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
    }

    // 2026-08-21T10:00Z is Friday 21 Aug, 15:30 in Asia/Colombo.
    private static readonly DateOnly FridayAug21 = new(2026, 8, 21);

    private static (Mock<ICurrentUser> User, Mock<IEmployeeRepository> Employees, Employee Employee) TodayIdentity()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var currentUser = new Mock<ICurrentUser>();
        currentUser.Setup(c => c.IsAuthenticated).Returns(true);
        currentUser.Setup(c => c.TenantId).Returns(tenantId);
        currentUser.Setup(c => c.UserId).Returns(userId);
        var employee = new Employee { Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, LegalEntityId = Guid.NewGuid() };
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(e => e.GetDefaultForUserAsync(tenantId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        return (currentUser, employees, employee);
    }

    [Fact]
    public async Task Today_UsesEmployeeOverride()
    {
        var (user, employees, employee) = TodayIdentity();
        var schedules = FakeWorkScheduleProvider.None()
            .Add(employee.Id, FridayAug21.AddDays(-10), new TimeOnly(10, 0), new TimeOnly(14, 0), 30, 1, 3, 5);

        var result = await CreateSut(user.Object, employees.Object, schedules).GetTodayAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        var today = result.Value!;
        Assert.Equal("10:00", today.ScheduledStartTime);
        Assert.Equal("14:00", today.ScheduledEndTime);
        Assert.Equal(210, today.RequiredWorkMinutes); // 4h shift less the 30-minute break
        Assert.Equal(30, today.BreakAllowanceMinutes);
        Assert.True(today.IsWorkingDay);
        Assert.Equal(new[] { 1, 3, 5 }, today.WorkingDays);
        Assert.Equal(1, schedules.LoadCalls);
        Assert.True(schedules.LastUpTo >= FridayAug21);
    }

    [Fact]
    public async Task Today_NoOverride_Unchanged()
    {
        var (user, employees, _) = TodayIdentity();

        var result = await CreateSut(user.Object, employees.Object, FakeWorkScheduleProvider.None())
            .GetTodayAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        var today = result.Value!;
        Assert.Equal("09:00", today.ScheduledStartTime);
        Assert.Equal("17:30", today.ScheduledEndTime);
        Assert.Equal(450, today.RequiredWorkMinutes); // 8h30m shift less the 60-minute break
        Assert.Equal(60, today.BreakAllowanceMinutes);
        Assert.True(today.IsWorkingDay);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, today.WorkingDays);
    }

    [Fact]
    public async Task Today_OverrideStartingTomorrow_StillUsesLegalEntityToday()
    {
        var (user, employees, employee) = TodayIdentity();
        var schedules = FakeWorkScheduleProvider.None()
            .Add(employee.Id, FridayAug21.AddDays(1), new TimeOnly(10, 0), new TimeOnly(14, 0), 30, 6);

        var today = (await CreateSut(user.Object, employees.Object, schedules).GetTodayAsync(CancellationToken.None)).Value!;

        Assert.Equal("09:00", today.ScheduledStartTime);
        Assert.Equal(60, today.BreakAllowanceMinutes);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, today.WorkingDays);
    }

    [Fact]
    public async Task Today_DayOff_IsNotAWorkingDay_AndKeepsTheRestOfTheWeek()
    {
        var (user, employees, employee) = TodayIdentity();
        var schedules = FakeWorkScheduleProvider.None().AddDay(employee.Id, FridayAug21, null);

        var today = (await CreateSut(user.Object, employees.Object, schedules).GetTodayAsync(CancellationToken.None)).Value!;

        Assert.False(today.IsWorkingDay);
        Assert.Null(today.ShiftName);
        Assert.Equal(new[] { 1, 2, 3, 4 }, today.WorkingDays);
    }

    [Fact]
    public async Task Today_OneDayShift_ShowsItsNameAndTimes()
    {
        var (user, employees, employee) = TodayIdentity();
        var schedules = FakeWorkScheduleProvider.None();
        schedules.AddDay(employee.Id, FridayAug21, schedules.AddShift("Morning", new(6, 0), new(14, 0), 30));

        var today = (await CreateSut(user.Object, employees.Object, schedules).GetTodayAsync(CancellationToken.None)).Value!;

        Assert.Equal("Morning", today.ShiftName);
        Assert.Equal("06:00", today.ScheduledStartTime);
        Assert.Equal(450, today.RequiredWorkMinutes);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, today.WorkingDays);
    }

    private static AttendanceTodayStateService CreateSut(
        ICurrentUser currentUser,
        IEmployeeRepository employees,
        IEmployeeWorkScheduleProvider? workSchedules = null)
    {
        var legalEntity = new ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Timezone = "Asia/Colombo",
            StandardWorkingDays = "[1,2,3,4,5]",
            WorkStartTime = new(9, 0),
            WorkEndTime = new(17, 30),
            BreakDurationMinutes = 60
        };
        var legalEntities = new Mock<ILegalEntityRepository>();
        legalEntities.Setup(x => x.GetByIdForTenantAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid tenantId, Guid legalEntityId, CancellationToken _) =>
                legalEntityId == legalEntity.Id ? legalEntity : null);

        var policies = new Mock<IClockInPolicyRepository>();
        policies.Setup(x => x.ListByLegalEntityAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var attendance = new Mock<IAttendanceReadRepository>();
        attendance.Setup(x => x.ListBreaksAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<BreakRecord>());

        var authority = new Mock<IEmployeeAuthorityResolver>();
        authority.Setup(x => x.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeAuthorityVisibilityScope(Guid.Empty, legalEntity.Id, true, []));

        var expectedWorkAreas = new Mock<IExpectedWorkAreaResolver>();
        expectedWorkAreas
            .Setup(x => x.ResolveAsync(It.IsAny<Employee>(), It.IsAny<ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExpectedWorkAreaResolution>.Success(
                new ExpectedWorkAreaResolution(Guid.NewGuid(), "remote", legalEntity.Timezone!, "active_employee_work_mode", false, false)));

        var dateTime = new Mock<IDateTimeProvider>();
        dateTime.Setup(x => x.UtcNow).Returns(DateTimeOffset.Parse("2026-08-21T10:00:00+00:00"));

        // GetDefaultForUserAsync resolves an employee whose LegalEntityId matches our fixture legal entity
        // for any employee it returns without a preset LegalEntityId — but tests above set it explicitly
        // via the returned Employee, so wire the legal entity lookup to always resolve for that id too.
        legalEntities.Setup(x => x.GetByIdForTenantAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(legalEntity);

        var workModes = new Mock<IWorkModeRepository>();
        var toggles = new Mock<IMonitoringToggleResolver>();

        return new AttendanceTodayStateService(
            currentUser,
            dateTime.Object,
            employees,
            legalEntities.Object,
            policies.Object,
            attendance.Object,
            authority.Object,
            expectedWorkAreas.Object,
            workModes.Object,
            toggles.Object,
            workSchedules ?? FakeWorkScheduleProvider.None());
    }
}
