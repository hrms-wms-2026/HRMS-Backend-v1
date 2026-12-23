using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Exemptions;

public sealed class ClockInExemptionServiceTests
{
    private static readonly Guid TenantId = Guid.NewGuid(), LegalEntityId = Guid.NewGuid(), EmployeeId = Guid.NewGuid(), Actor = Guid.NewGuid();
    // 20:00 UTC on the 20th is already the 21st in Colombo.
    private static readonly DateOnly Today = new(2026, 12, 21);

    private readonly List<ClockInExemption> _rows = [];
    private readonly Mock<IClockInExemptionRepository> _exemptions = new();
    private readonly Mock<IWorkModeRepository> _workModes = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    public ClockInExemptionServiceTests()
    {
        _clock.SetupGet(c => c.UtcNow).Returns(new DateTimeOffset(2026, 12, 20, 20, 0, 0, TimeSpan.Zero));
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = LegalEntityId, TenantId = TenantId, Timezone = "Asia/Colombo" });
        _exemptions.Setup(e => e.GetLatestTrackedAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _rows.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.StartsOn)!));
        _exemptions.Setup(e => e.Add(It.IsAny<ClockInExemption>())).Callback<ClockInExemption>(_rows.Add);
        _exemptions.Setup(e => e.Remove(It.IsAny<ClockInExemption>())).Callback<ClockInExemption>(r => _rows.Remove(r));
    }

    private Task ApplyAsync(bool required) =>
        new ClockInExemptionService(_exemptions.Object, _workModes.Object, _legalEntities.Object, _clock.Object)
            .ApplyWorkModeAsync(TenantId, EmployeeId, LegalEntityId, new WorkMode { ClockInRequired = required }, Actor, CancellationToken.None);

    private void Existing(DateOnly from, DateOnly? to) =>
        _rows.Add(new ClockInExemption { TenantId = TenantId, EmployeeId = EmployeeId, StartsOn = from, EndsOn = to });

    [Fact]
    public async Task NotRequired_StartsOnTheCompanysToday()
    {
        await ApplyAsync(required: false);

        _rows.Should().ContainSingle().Which.Should().Match<ClockInExemption>(
            r => r.StartsOn == Today && r.EndsOn == null && r.EmployeeId == EmployeeId && r.CreatedByUserId == Actor);
    }

    [Fact]
    public async Task RequiredAgain_KeepsTheHistoryAndTodayExempt()
    {
        Existing(new DateOnly(2026, 6, 1), null);

        await ApplyAsync(required: true);

        var lookup = new ClockInExemptionLookup(_rows);
        lookup.IsExempt(EmployeeId, new DateOnly(2026, 5, 31)).Should().BeFalse();
        lookup.IsExempt(EmployeeId, new DateOnly(2026, 6, 1)).Should().BeTrue();
        lookup.IsExempt(EmployeeId, Today).Should().BeTrue();
        lookup.IsExempt(EmployeeId, Today.AddDays(1)).Should().BeFalse();
    }

    [Fact]
    public async Task SwitchedOffAndOnTheSameDay_ReopensTheSameRow()
    {
        await ApplyAsync(required: false);
        await ApplyAsync(required: true);
        await ApplyAsync(required: false);

        _rows.Should().ContainSingle().Which.EndsOn.Should().BeNull();
    }

    [Fact]
    public async Task ExemptAgainLater_AddsASecondPeriod_LeavingTheGapRequired()
    {
        Existing(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

        await ApplyAsync(required: false);

        _rows.Should().HaveCount(2);
        new ClockInExemptionLookup(_rows).IsExempt(EmployeeId, new DateOnly(2026, 7, 1)).Should().BeFalse();
    }

    [Fact]
    public async Task RequiredBeforeTheFirstDay_RemovesTheFutureExemption()
    {
        Existing(Today.AddDays(10), null);

        await ApplyAsync(required: true);

        _rows.Should().BeEmpty();
    }

    [Fact]
    public async Task RequiredWithNothingOpen_ChangesNothing()
    {
        await ApplyAsync(required: true);

        _rows.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task NewEmployee_IsExemptFromTheHireDate_OnlyOnAModeWithoutClockIn(bool required, int expected)
    {
        var modeId = Guid.NewGuid();
        _workModes.Setup(w => w.GetByIdAsync(TenantId, modeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkMode { Id = modeId, ClockInRequired = required });
        var service = new ClockInExemptionService(_exemptions.Object, _workModes.Object, _legalEntities.Object, _clock.Object);

        await service.StartForNewEmployeeAsync(TenantId, EmployeeId, modeId, new DateOnly(2026, 12, 1), Actor, CancellationToken.None);

        _rows.Should().HaveCount(expected);
        _rows.Should().OnlyContain(r => r.StartsOn == new DateOnly(2026, 12, 1));
    }

    [Fact]
    public async Task ModeSwitchedOff_AppliesToEveryoneOnIt()
    {
        var mode = new WorkMode { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId, ClockInRequired = false };
        _exemptions.Setup(e => e.ListEmployeeIdsByWorkModeAsync(TenantId, mode.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Guid.NewGuid(), Guid.NewGuid()]);
        var service = new ClockInExemptionService(_exemptions.Object, _workModes.Object, _legalEntities.Object, _clock.Object);

        await service.ApplyToWorkModeEmployeesAsync(mode, Actor, CancellationToken.None);

        _rows.Should().HaveCount(2);
    }
}
