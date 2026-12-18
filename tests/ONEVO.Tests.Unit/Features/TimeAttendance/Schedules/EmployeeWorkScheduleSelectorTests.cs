using FluentAssertions;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

public sealed class EmployeeWorkScheduleSelectorTests
{
    private static LegalEntity Entity() => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        WorkStartTime = new TimeOnly(9, 0),
        WorkEndTime = new TimeOnly(17, 0),
        BreakDurationMinutes = 60,
        StandardWorkingDays = "[1,2,3,4,5]",
    };

    private static EmployeeWorkSchedule Custom(DateOnly from) => new()
    {
        Id = Guid.NewGuid(),
        EffectiveFrom = from,
        UsesCompanyDefault = false,
        Start = new TimeOnly(10, 0),
        End = new TimeOnly(14, 0),
        BreakMinutes = 0,
        WorkingDays = "[1,2,3]",
    };

    private static EmployeeWorkSchedule Default(DateOnly from) => new()
    {
        Id = Guid.NewGuid(),
        EffectiveFrom = from,
        UsesCompanyDefault = true,
    };

    private static void AssertLegalEntity(EffectiveWorkSchedule s)
    {
        s.Source.Should().Be(EffectiveWorkSchedule.SourceLegalEntity);
        s.Start.Should().Be(new TimeOnly(9, 0));
        s.End.Should().Be(new TimeOnly(17, 0));
        s.BreakMinutes.Should().Be(60);
        s.WorkingDays.Should().BeEquivalentTo(new[] { 1, 2, 3, 4, 5 });
    }

    private static void AssertCustom(EffectiveWorkSchedule s)
    {
        s.Source.Should().Be(EffectiveWorkSchedule.SourceEmployee);
        s.Start.Should().Be(new TimeOnly(10, 0));
        s.End.Should().Be(new TimeOnly(14, 0));
        s.BreakMinutes.Should().Be(0);
        s.WorkingDays.Should().BeEquivalentTo(new[] { 1, 2, 3 });
    }

    [Fact]
    public void Pick_NoVersions_ReturnsLegalEntity() =>
        AssertLegalEntity(EmployeeWorkScheduleSelector.Pick([], Entity(), new DateOnly(2027, 1, 12)));

    [Fact]
    public void Pick_BeforeFirstVersion_ReturnsLegalEntity() =>
        AssertLegalEntity(EmployeeWorkScheduleSelector.Pick(
            [Custom(new DateOnly(2027, 1, 13))], Entity(), new DateOnly(2027, 1, 12)));

    [Theory]
    [InlineData(2027, 1, 13)]
    [InlineData(2027, 2, 1)]
    public void Pick_OnAndAfterVersionDate_ReturnsVersion(int y, int m, int d) =>
        AssertCustom(EmployeeWorkScheduleSelector.Pick(
            [Custom(new DateOnly(2027, 1, 13))], Entity(), new DateOnly(y, m, d)));

    [Fact]
    public void Pick_CompanyDefaultRowAfterCustom_ReturnsLegalEntity()
    {
        var versions = new[] { Custom(new DateOnly(2027, 1, 13)), Default(new DateOnly(2027, 1, 20)) };
        AssertCustom(EmployeeWorkScheduleSelector.Pick(versions, Entity(), new DateOnly(2027, 1, 19)));
        AssertLegalEntity(EmployeeWorkScheduleSelector.Pick(versions, Entity(), new DateOnly(2027, 1, 20)));
    }

    [Fact]
    public void Pick_UnorderedInput_UsesLatestApplicable()
    {
        var older = Custom(new DateOnly(2027, 1, 1));
        older.Start = new TimeOnly(6, 0);
        var versions = new[]
        {
            Default(new DateOnly(2027, 3, 1)),
            Custom(new DateOnly(2027, 1, 13)),
            older,
        };
        AssertCustom(EmployeeWorkScheduleSelector.Pick(versions, Entity(), new DateOnly(2027, 2, 1)));
    }

    [Fact]
    public void Pick_NullLegalEntityNoVersions_ReturnsUnconfigured()
    {
        var s = EmployeeWorkScheduleSelector.Pick([], null, new DateOnly(2027, 1, 12));
        s.Start.Should().BeNull();
        s.End.Should().BeNull();
        s.BreakMinutes.Should().BeNull();
        s.WorkingDays.Should().BeEquivalentTo(new[] { 1, 2, 3, 4, 5 });
        s.Source.Should().Be(EffectiveWorkSchedule.SourceLegalEntity);
    }
}
