using FluentAssertions;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using static ONEVO.Tests.Unit.Features.TimeAttendance.Schedules.TestShifts;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Shifts;

/// <summary>Shift design section 3: what an assignment does to the plans that already exist.</summary>
public sealed class ShiftAssignmentPlannerTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly DateOnly Mon = new(2027, 1, 4);
    private static readonly int[] Weekdays = [1, 2, 3, 4, 5];
    private static readonly ShiftDefinition Morning = Create("Morning", new(6, 0), new(14, 0));
    private static readonly ShiftDefinition Evening = Create("Evening", new(14, 0), new(22, 0));
    private static readonly LegalEntity Company = new() { Timezone = "UTC", WorkStartTime = new(9, 0), WorkEndTime = new(17, 0), StandardWorkingDays = "[1,2,3,4,5]" };

    private static ShiftPersonRows Rows(EmployeeWorkSchedule[]? versions = null, params EmployeeShiftOverride[] overrides) => new(Id, versions ?? [], overrides);
    private static ShiftAssignmentTarget Ongoing(ShiftDefinition? shift = null) => new(shift ?? Evening, Weekdays, Mon, null);
    private static ShiftAssignmentTarget Until(DateOnly to) => new(Evening, Weekdays, Mon, to);
    private static ShiftAssignmentPlan Plan(ShiftPersonRows rows, ShiftAssignmentTarget target, params ShiftDayEdit[] edits) =>
        ShiftAssignmentPlanner.Plan(rows, target, edits, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch);

    private static string On(ShiftPersonRows rows, DateOnly date) => ShiftText.Name(EmployeeWorkScheduleSelector.Pick(
        rows.Versions, rows.Overrides, Company, date, new[] { Morning, Evening }.ToDictionary(s => s.Shift.Id)));

    [Fact]
    public void NoEndDate_ReplacesEveryLaterPlan_AndKeepsThePast()
    {
        var past = Regular(Id, Mon.AddDays(-30), Morning);
        var rows = Rows(
            [past, Regular(Id, Mon.AddDays(28), Morning)],
            Temporary(Id, Mon.AddDays(-7), Mon.AddDays(2), Morning), Temporary(Id, Mon.AddDays(14), Mon.AddDays(18), Morning),
            Day(Id, Mon.AddDays(-1), null), Day(Id, Mon.AddDays(2), null));

        var plan = Plan(rows, Ongoing());

        On(plan.After, Mon.AddDays(-1)).Should().Be("Off");
        On(plan.After, Mon.AddDays(-2)).Should().Be("Morning");
        foreach (var offset in new[] { 0, 2, 14, 28, 300 })
            On(plan.After, Mon.AddDays(offset)).Should().Be("Evening");
        plan.After.Versions.Should().Contain(past);
        plan.After.Overrides.Should().HaveCount(2).And.OnlyContain(o => o.EndsOn < Mon);
        plan.Replaced.Should().HaveCount(4);
    }

    [Fact]
    public void NoEndDate_OnADateThatAlreadyHasARow_ChangesThatRow()
    {
        var existing = Regular(Id, Mon, Morning);

        var plan = Plan(Rows([existing]), Ongoing());

        plan.Versions.Added.Should().BeEmpty();
        plan.Versions.Removed.Should().BeEmpty();
        plan.Versions.Updated.Should().ContainSingle().Which.Id.Should().Be(existing.Id);
        existing.ShiftId.Should().Be(Morning.Shift.Id, "the loaded row is not changed, so a preview has no side effects");
    }

    [Fact]
    public void WithEndDate_ReturnsToTheRegularShift_AndKeepsLaterPlans()
    {
        var rows = Rows([Regular(Id, Mon.AddDays(-30), Morning)], Day(Id, Mon.AddDays(3), null), Temporary(Id, Mon.AddDays(14), Mon.AddDays(18), Evening));

        var plan = Plan(rows, Until(Mon.AddDays(11)));

        On(plan.After, Mon.AddDays(3)).Should().Be("Evening");
        On(plan.After, Mon.AddDays(11)).Should().Be("Evening");
        On(plan.After, Mon.AddDays(12)).Should().Be("Morning");
        On(plan.After, Mon.AddDays(14)).Should().Be("Evening");
        plan.Replaced.Should().ContainSingle().Which.Kind.Should().Be("day");
        plan.Versions.Added.Concat(plan.Versions.Updated).Concat(plan.Versions.Removed).Should().BeEmpty();
    }

    [Fact]
    public void WithEndDate_InsideALongerTemporaryShift_SplitsIt()
    {
        var longer = Temporary(Id, Mon.AddDays(-7), Mon.AddDays(25), Morning);

        var plan = Plan(Rows(null, longer), Until(Mon.AddDays(4)));

        On(plan.After, Mon.AddDays(-3)).Should().Be("Morning");
        On(plan.After, Mon).Should().Be("Evening");
        On(plan.After, Mon.AddDays(7)).Should().Be("Morning");
        plan.After.Overrides.Select(o => o.Id).Should().OnlyHaveUniqueItems().And.HaveCount(3);
        ShiftText.Replaced(plan.Replaced.Single(), Mon, new Dictionary<Guid, ShiftDefinition> { [Morning.Shift.Id] = Morning })
            .Should().Be("28 Dec – 29 Jan · temporary Morning shift — Kept only 28 Dec – 3 Jan and 9–29 Jan");
    }

    [Fact]
    public void DayEdits_AreSavedOnTopOfTheAssignment()
    {
        var plan = Plan(Rows(), Ongoing(), new ShiftDayEdit(Mon.AddDays(1), Morning.Shift.Id), new ShiftDayEdit(Mon.AddDays(2), null));

        On(plan.After, Mon.AddDays(1)).Should().Be("Morning");
        On(plan.After, Mon.AddDays(2)).Should().Be("Off");
        On(plan.After, Mon.AddDays(3)).Should().Be("Evening");
    }

    [Fact]
    public void CompanyHours_TakesSomeoneOffShifts()
    {
        var target = new ShiftAssignmentTarget(null, [], Mon, null);
        var rows = Rows([Regular(Id, Mon.AddDays(-30), Morning)]);

        ShiftAssignmentPlanner.Suggest(rows, target).Should().Be("choose");
        On(Plan(rows, target).After, Mon).Should().Be("Company hours");
        ShiftAssignmentPlanner.Suggest(Rows(), target).Should().Be("already");
    }

    [Fact]
    public void Suggest_ChangeOnlyWhenNothingHrDecidedIsLost()
    {
        static EmployeeWorkSchedule Hours(DateOnly from, bool company) => new()
        {
            Id = Guid.NewGuid(), EmployeeId = Id, EffectiveFrom = from, UsesCompanyDefault = company,
            Start = company ? null : new(10, 0), End = company ? null : new(15, 0), WorkingDays = "[1,2]",
        };

        Suggest(Rows()).Should().Be("change");
        Suggest(Rows([Hours(Mon.AddDays(-5), company: true)])).Should().Be("change");
        Suggest(Rows([Hours(Mon.AddDays(-5), company: false)])).Should().Be("choose", "personal hours were set on purpose");
        Suggest(Rows([Regular(Id, Mon.AddDays(-5), Morning)])).Should().Be("choose");
        Suggest(Rows(null, Day(Id, Mon.AddDays(40), null))).Should().Be("choose");
        Suggest(Rows([Regular(Id, Mon.AddDays(40), Morning)])).Should().Be("choose");

        static string Suggest(ShiftPersonRows rows) => ShiftAssignmentPlanner.Suggest(rows, Ongoing());
    }

    [Fact]
    public void Suggest_AlreadyOnlyWhenNothingWouldChange()
    {
        var onEvening = Regular(Id, Mon.AddDays(-5), Evening);
        ShiftAssignmentPlanner.Suggest(Rows([onEvening]), Ongoing()).Should().Be("already");
        ShiftAssignmentPlanner.Suggest(Rows([onEvening]), Until(Mon.AddDays(4))).Should().Be("already");
        ShiftAssignmentPlanner.Suggest(Rows([onEvening], Day(Id, Mon.AddDays(9), null)), Ongoing()).Should().Be("choose");
        ShiftAssignmentPlanner.Suggest(Rows([onEvening], Day(Id, Mon.AddDays(9), null)), Until(Mon.AddDays(4))).Should().Be("already");
        ShiftAssignmentPlanner.Suggest(Rows([Regular(Id, Mon.AddDays(-5), Evening, 6, 7)]), Ongoing()).Should().Be("choose", "the days differ");

        var temporary = Temporary(Id, Mon.AddDays(-2), Mon.AddDays(10), Evening);
        ShiftAssignmentPlanner.Suggest(Rows(null, temporary), Until(Mon.AddDays(10))).Should().Be("already");
        ShiftAssignmentPlanner.Suggest(Rows(null, temporary), Until(Mon.AddDays(11))).Should().Be("choose");
        ShiftAssignmentPlanner.Suggest(Rows(null, temporary), Ongoing()).Should().Be("choose");
    }
}
