using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class EmployeeAttendancePeriodReaderScheduleTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _legalEntityId = Guid.NewGuid();
    // Mon 10 Aug .. Fri 14 Aug 2026, read a week later.
    private static readonly DateOnly Monday = new(2026, 8, 10), Wednesday = new(2026, 8, 12), Friday = new(2026, 8, 14);
    private static readonly EmployeePeriod Week = new(Monday, Friday);

    private readonly List<AttendanceRecord> _records = [];
    private readonly FakeWorkScheduleProvider _schedules = FakeWorkScheduleProvider.None();

    private EmployeeAttendancePeriodReader Reader()
    {
        var attendance = new Mock<IAttendanceReadRepository>();
        attendance.Setup(a => a.ListRecordsAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), Week.From, Week.To, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (_records.ToList(), _records.Count));
        attendance.Setup(a => a.ListBreaksAsync(_tenantId, _employeeId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<BreakRecord>());
        var leaves = new Mock<ILeaveRequestReadRepository>();
        leaves.Setup(l => l.ListApprovedCoveringAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), Week.From, Week.To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ONEVO.Domain.Features.Leave.Request.Entities.LeaveRequest>());
        var calendar = new Mock<ICalendarEventRepository>();
        calendar.Setup(c => c.ListHolidayDatesAsync(_tenantId, Week.From, Week.To, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<DateOnly>());
        var legalEntities = new Mock<ILegalEntityRepository>();
        legalEntities.Setup(l => l.GetByIdForTenantAsync(_tenantId, _legalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity
            {
                Id = _legalEntityId, TenantId = _tenantId, Timezone = "UTC", StandardWorkingDays = "[1,2,3,4,5]",
                WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(17, 0), BreakDurationMinutes = 60,
            });
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(e => e.GetByIdAsync(_tenantId, _employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = _employeeId, TenantId = _tenantId, LegalEntityId = _legalEntityId, HireDate = new DateOnly(2020, 1, 1) });
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(c => c.Today).Returns(new DateOnly(2026, 8, 21));
        clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-08-21T04:00:00+00:00"));

        return new(attendance.Object, leaves.Object, legalEntities.Object, clock.Object, employees.Object, calendar.Object, _schedules);
    }

    [Fact]
    public async Task Period_CrossingChangeDate_UsesBothSchedules()
    {
        // From Wednesday the employee works Wed and Thu only.
        _schedules.Add(_employeeId, Wednesday, new TimeOnly(10, 0), new TimeOnly(14, 0), 30, 3, 4);

        var data = await Reader().LoadAsync(_tenantId, _employeeId, _legalEntityId, Week);

        data.Workdays.ExpectedDates.Should().BeEquivalentTo(new[]
        {
            Monday, Monday.AddDays(1), Wednesday, Wednesday.AddDays(1),
        });
        _schedules.LoadCalls.Should().Be(1);
        _schedules.LastUpTo.Should().Be(Week.To);
    }

    [Fact]
    public async Task Period_NoOverride_UsesLegalEntityWeek()
    {
        var data = await Reader().LoadAsync(_tenantId, _employeeId, _legalEntityId, Week);

        data.Workdays.ExpectedDates.Should().HaveCount(5);
        data.BreakAllowanceMinutes.Should().Be(60);
    }

    [Fact]
    public async Task Period_OverBreak_UsesEachDaysAllowance()
    {
        // 30 break minutes on Tuesday (legal entity allowance 60) and on Wednesday (own allowance 15).
        _schedules.Add(_employeeId, Wednesday, new TimeOnly(10, 0), new TimeOnly(14, 0), 15, 3, 4);
        _records.Add(Record(Monday.AddDays(1), breakMinutes: 30));
        _records.Add(Record(Wednesday, breakMinutes: 30));

        var data = await Reader().LoadAsync(_tenantId, _employeeId, _legalEntityId, Week);

        AttendancePeriodCalculator.OverBreakDays(data).Should().ContainSingle()
            .Which.Should().Be(new OverBreakDay(Wednesday, 15));
    }

    private AttendanceRecord Record(DateOnly date, int breakMinutes) => new()
    {
        Id = Guid.NewGuid(), TenantId = _tenantId, EmployeeId = _employeeId, Date = date, ExpectedWorkingDay = true,
        ActualStart = new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero),
        ActualEnd = new DateTimeOffset(date.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero),
        BreakMinutes = breakMinutes,
    };
}
