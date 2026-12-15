using FluentAssertions;
using ONEVO.Application.Features.TimeAttendance.Schedules.Commands.AddEmployeeWorkSchedule;
using ONEVO.Application.Features.TimeAttendance.Schedules.Commands.UpdateEmployeeWorkSchedule;
using Xunit;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

public class EmployeeWorkScheduleValidatorTests
{
    private static readonly DateOnly Date = new(2026, 12, 10);
    private readonly AddEmployeeWorkScheduleCommandValidator _add = new();
    private readonly UpdateEmployeeWorkScheduleCommandValidator _update = new();

    private static AddEmployeeWorkScheduleCommand Add(
        TimeOnly? start, TimeOnly? end, int? breakMinutes, IReadOnlyList<int> days, bool companyDefault = false) =>
        new(Guid.NewGuid(), Date, companyDefault, start, end, breakMinutes, days);

    [Fact]
    public void ValidSchedule_Passes()
    {
        _add.Validate(Add(new TimeOnly(9, 0), new TimeOnly(17, 0), 60, [1, 2, 3, 4, 5])).IsValid.Should().BeTrue();
    }

    [Fact]
    public void MissingStartAndEnd_FailOnStartAndEnd()
    {
        var result = _add.Validate(Add(null, null, null, [1]));

        result.Errors.Select(e => e.PropertyName).Should().Contain(["Start", "End"]);
    }

    [Theory]
    [InlineData(17, 9)]
    [InlineData(9, 9)]
    public void StartNotBeforeEnd_Fails(int startHour, int endHour)
    {
        var result = _add.Validate(Add(new TimeOnly(startHour, 0), new TimeOnly(endHour, 0), null, [1]));

        result.Errors.Should().Contain(e => e.ErrorMessage == "Start time must be before end time.");
    }

    [Theory]
    [InlineData(480)]
    [InlineData(500)]
    public void BreakNotShorterThanShift_Fails(int breakMinutes)
    {
        var result = _add.Validate(Add(new TimeOnly(9, 0), new TimeOnly(17, 0), breakMinutes, [1]));

        result.Errors.Should().Contain(e => e.PropertyName == "BreakMinutes");
    }

    [Fact]
    public void NegativeBreak_Fails()
    {
        _add.Validate(Add(new TimeOnly(9, 0), new TimeOnly(17, 0), -5, [1])).Errors
            .Should().Contain(e => e.PropertyName == "BreakMinutes");
    }

    [Fact]
    public void NullBreak_Passes()
    {
        _add.Validate(Add(new TimeOnly(9, 0), new TimeOnly(17, 0), null, [1])).IsValid.Should().BeTrue();
    }

    [Fact]
    public void EmptyWorkingDays_Fails()
    {
        _add.Validate(Add(new TimeOnly(9, 0), new TimeOnly(17, 0), null, [])).Errors
            .Should().Contain(e => e.PropertyName == "WorkingDays");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void WorkingDayOutOfRange_Fails(int day)
    {
        _add.Validate(Add(new TimeOnly(9, 0), new TimeOnly(17, 0), null, [1, day])).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CompanyDefault_IgnoresTimeFieldsAndDays()
    {
        _add.Validate(Add(new TimeOnly(17, 0), new TimeOnly(9, 0), 9999, [], companyDefault: true)).IsValid.Should().BeTrue();
        _add.Validate(Add(null, null, null, [], companyDefault: true)).IsValid.Should().BeTrue();
    }

    [Fact]
    public void MissingEffectiveFrom_Fails()
    {
        _add.Validate(new AddEmployeeWorkScheduleCommand(Guid.NewGuid(), default, true, null, null, null, []))
            .Errors.Should().Contain(e => e.PropertyName == "EffectiveFrom");
    }

    [Fact]
    public void Update_UsesTheSameRules()
    {
        var bad = new UpdateEmployeeWorkScheduleCommand(Guid.NewGuid(), Guid.NewGuid(), Date, false,
            new TimeOnly(17, 0), new TimeOnly(9, 0), null, [1]);

        _update.Validate(bad).Errors.Should().Contain(e => e.ErrorMessage == "Start time must be before end time.");

        var missingVersion = new UpdateEmployeeWorkScheduleCommand(Guid.NewGuid(), Guid.Empty, Date, true, null, null, null, []);
        _update.Validate(missingVersion).Errors.Should().Contain(e => e.PropertyName == "VersionId");
    }
}
