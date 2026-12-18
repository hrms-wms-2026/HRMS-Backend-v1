using FluentAssertions;
using ONEVO.Application.Features.Leave.Blackout.Helpers;
using ONEVO.Domain.Features.Leave.Blackout.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Blackout;

public class LeaveBlackoutRulesTests
{
    private static readonly Guid LegalEntity = Guid.NewGuid();
    private static readonly Guid OtherLegalEntity = Guid.NewGuid();
    private static readonly Guid Department = Guid.NewGuid();
    private static readonly Guid OtherDepartment = Guid.NewGuid();
    private static readonly Guid LeaveType = Guid.NewGuid();
    private static readonly Guid OtherLeaveType = Guid.NewGuid();

    // Blackout: 2026-12-24 .. 2026-12-31
    private static LeaveBlackoutPeriod YearEnd(Action<LeaveBlackoutPeriod>? change = null)
    {
        var blackout = new LeaveBlackoutPeriod
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Name = "Year-end closing",
            StartDate = new DateOnly(2026, 12, 24),
            EndDate = new DateOnly(2026, 12, 31),
            IsActive = true
        };
        change?.Invoke(blackout);
        return blackout;
    }

    private static IReadOnlyList<LeaveBlackoutPeriod> Match(
        LeaveBlackoutPeriod blackout, DateOnly start, DateOnly end,
        Guid? legalEntityId = null, Guid? departmentId = null, Guid? leaveTypeId = null)
        => LeaveBlackoutRules.Matching([blackout], legalEntityId ?? LegalEntity, departmentId ?? Department, leaveTypeId ?? LeaveType, start, end);

    [Theory]
    [InlineData("2026-12-20", "2026-12-24", true)]  // ends on the first blackout day
    [InlineData("2026-12-31", "2027-01-02", true)]  // starts on the last blackout day
    [InlineData("2026-12-27", "2026-12-27", true)]  // one day inside
    [InlineData("2026-12-20", "2027-01-05", true)]  // covers the whole blackout
    [InlineData("2026-12-20", "2026-12-23", false)] // the day before
    [InlineData("2027-01-01", "2027-01-03", false)] // the day after
    public void Overlap_IncludesBothEdges(string start, string end, bool expected)
    {
        Match(YearEnd(), DateOnly.Parse(start), DateOnly.Parse(end)).Any().Should().Be(expected);
    }

    [Fact]
    public void EmptyScopeLists_CoverEveryone()
    {
        Match(YearEnd(), new DateOnly(2026, 12, 27), new DateOnly(2026, 12, 27),
            OtherLegalEntity, OtherDepartment, OtherLeaveType).Should().ContainSingle();
    }

    [Fact]
    public void LegalEntityScope_MatchesOnlyListedEntities()
    {
        var blackout = YearEnd(b => b.LegalEntityIds = [LegalEntity]);
        var day = new DateOnly(2026, 12, 27);

        Match(blackout, day, day, legalEntityId: LegalEntity).Should().ContainSingle();
        Match(blackout, day, day, legalEntityId: OtherLegalEntity).Should().BeEmpty();
    }

    [Fact]
    public void DepartmentScope_MatchesOnlyListedDepartments_AndNotAnEmployeeWithoutDepartment()
    {
        var blackout = YearEnd(b => b.DepartmentIds = [Department]);
        var day = new DateOnly(2026, 12, 27);

        Match(blackout, day, day, departmentId: Department).Should().ContainSingle();
        Match(blackout, day, day, departmentId: OtherDepartment).Should().BeEmpty();
        LeaveBlackoutRules.Matching([blackout], LegalEntity, null, LeaveType, day, day).Should().BeEmpty();
    }

    [Fact]
    public void LeaveTypeScope_MatchesOnlyListedTypes_AndAnyTypeWhenNoneChosenYet()
    {
        var blackout = YearEnd(b => b.LeaveTypeIds = [LeaveType]);
        var day = new DateOnly(2026, 12, 27);

        Match(blackout, day, day, leaveTypeId: LeaveType).Should().ContainSingle();
        Match(blackout, day, day, leaveTypeId: OtherLeaveType).Should().BeEmpty();
        LeaveBlackoutRules.Matching([blackout], LegalEntity, Department, null, day, day).Should().ContainSingle();
    }

    [Fact]
    public void InactiveOrDeletedBlackouts_AreIgnored()
    {
        var day = new DateOnly(2026, 12, 27);

        Match(YearEnd(b => b.IsActive = false), day, day).Should().BeEmpty();
        Match(YearEnd(b => b.IsDeleted = true), day, day).Should().BeEmpty();
    }

    [Fact]
    public void Matches_AreEarliestFirst_AndBothNamedInTheWarning()
    {
        var audit = YearEnd(b => { b.Name = "Audit week"; b.StartDate = new DateOnly(2026, 12, 21); b.EndDate = new DateOnly(2026, 12, 25); });
        var yearEnd = YearEnd();

        var matches = LeaveBlackoutRules.Matching(
            [yearEnd, audit], LegalEntity, Department, LeaveType, new DateOnly(2026, 12, 23), new DateOnly(2026, 12, 26));

        matches.Select(m => m.Name).Should().Equal("Audit week", "Year-end closing");
        var message = LeaveBlackoutRules.EmployeeWarning(matches);
        message.Should().Contain("Audit week (2026-12-21 to 2026-12-25)")
            .And.Contain("Year-end closing (2026-12-24 to 2026-12-31)")
            .And.Contain("Your approver may reject this request.");
        LeaveBlackoutRules.ApproverWarning(matches).Should().Contain("company blackout period");
    }
}
