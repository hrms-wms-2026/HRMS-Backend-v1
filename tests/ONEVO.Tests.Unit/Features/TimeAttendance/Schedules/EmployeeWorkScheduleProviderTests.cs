using FluentAssertions;
using Moq;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

public sealed class EmployeeWorkScheduleProviderTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    [Fact]
    public async Task LoadAsync_QueriesOnceForAllEmployees()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var repo = new Mock<IEmployeeWorkScheduleRepository>();
        repo.Setup(r => r.ListForEmployeesAsync(Tenant, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmployeeWorkSchedule>
            {
                new() { EmployeeId = a, EffectiveFrom = new(2026, 1, 1), Start = new(10, 0), End = new(14, 0), WorkingDays = "[6]" },
            });

        var shifts = new Mock<IShiftRepository>();
        shifts.Setup(s => s.ListOverridesAsync(Tenant, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var lookup = await new EmployeeWorkScheduleProvider(repo.Object, shifts.Object)
            .LoadAsync(Tenant, [a, b], new DateOnly(2026, 12, 12), CancellationToken.None);

        repo.Verify(r => r.ListForEmployeesAsync(Tenant, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
        lookup.For(a, null, new DateOnly(2026, 12, 12)).Source.Should().Be(EffectiveWorkSchedule.SourceEmployee);
        lookup.For(b, null, new DateOnly(2026, 12, 12)).Source.Should().Be(EffectiveWorkSchedule.SourceLegalEntity);
    }

    [Fact]
    public void For_EmployeeWithoutVersions_FallsBackToLegalEntity()
    {
        var le = new LegalEntity { WorkStartTime = new(9, 0), WorkEndTime = new(17, 0), StandardWorkingDays = "[1,2]" };
        var s = EmployeeWorkScheduleLookup.Empty.For(Guid.NewGuid(), le, new DateOnly(2026, 12, 12));
        s.Source.Should().Be(EffectiveWorkSchedule.SourceLegalEntity);
        s.Start.Should().Be(new TimeOnly(9, 0));
        s.WorkingDays.Should().BeEquivalentTo(new[] { 1, 2 });
    }
}
