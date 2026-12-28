using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.JoinersLeavers;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Lookups;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class JoinersLeaversReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid PositionId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 10, 1), To = new(2026, 12, 31);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IPositionAssignmentRepository> _assignments = new();
    private readonly Mock<IPositionRepository> _positions = new();
    private readonly Mock<IEmployeeMovementReadRepository> _movements = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _inScope = [];
    private readonly List<ManagementCoverageRecord> _coverage = [];
    private readonly List<EmployeeMovementRecord> _records = [];

    public JoinersLeaversReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-11T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, true, _inScope.ToList()));
        _assignments.Setup(a => a.GetActivePrimaryAsync(TenantId, _actor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAssignment { EmployeeId = _actor.Id, PositionId = PositionId });
        _positions.Setup(p => p.ListCoverageByOwnerPositionAsync(TenantId, LegalEntityId, PositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _coverage);
        _movements.Setup(m => m.ListAsync(TenantId, LegalEntityId, From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _records);
    }

    private JoinersLeaversReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _assignments.Object, _positions.Object,
        _movements.Object, _clock.Object);

    private static GetJoinersLeaversReportQuery Query(Guid? department = null, string? search = null, string[]? movements = null) =>
        new(From, To, department, search, movements);

    private void CanOffboard() => _user.Setup(u => u.HasPermission("employees:offboard")).Returns(true);

    private void CompanyCoverage(string status = ManagementCoverageRecord.StatusActive) => _coverage.Add(new ManagementCoverageRecord
    {
        Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId, OwnerPositionId = PositionId,
        CoveredTargetType = ManagementCoverageRecord.TargetCompany, Status = status,
    });

    private EmployeeMovementRecord Person(
        string number, string name, DateOnly hired, int status = EmploymentStatusIds.Active, DateOnly? left = null,
        EmployeeMovementOffboarding? offboarding = null, Guid? department = null)
    {
        var record = new EmployeeMovementRecord(
            Guid.NewGuid(), number, name, department ?? DeptA, department == DeptB ? "Beta" : "Alpha", "Developer",
            "Full time", status, hired, left, offboarding);
        _records.Add(record);
        return record;
    }

    /// <summary>A joiner in range, a resigned leaver, one leaving, and two who stayed all quarter.</summary>
    private void Quarter()
    {
        Person("UT1", "Ann", new DateOnly(2026, 11, 2));
        Person("UT2", "Bob", new DateOnly(2022, 4, 1), EmploymentStatusIds.Resigned, new DateOnly(2026, 10, 31),
            new EmployeeMovementOffboarding("completed", "resignation", new DateOnly(2026, 10, 31), "eligible"));
        Person("UT3", "Cy", new DateOnly(2024, 1, 15), EmploymentStatusIds.Offboarding, null,
            new EmployeeMovementOffboarding("in_progress", "contract_end", new DateOnly(2026, 12, 20), "not_eligible"));
        Person("UT4", "Dee", new DateOnly(2020, 1, 1));
        Person("UT5", "Eve", new DateOnly(2021, 1, 1), department: DeptB);
    }

    [Fact]
    public async Task BadRangeOrUnknownMovement_BadRequest()
    {
        (await Handler().Handle(new GetJoinersLeaversReportQuery(To, From, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new GetJoinersLeaversReportQuery(From, From.AddDays(92), null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(movements: ["hired"]), CancellationToken.None)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Unauthenticated_Forbidden()
    {
        _user.SetupGet(u => u.IsAuthenticated).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task OffboardPermission_SeesEveryMovement_WithReasonsTenureAndTurnover()
    {
        CanOffboard();
        Quarter();

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.FormerStaffIncluded.Should().BeTrue();
        r.Rows.Select(x => (x.Name, x.Movement)).Should().Equal(("Bob", "Left"), ("Ann", "Joined"), ("Cy", "Leaving"));
        var bob = r.Rows[0];
        bob.Reason.Should().Be("Resignation");
        bob.RehireEligible.Should().Be("Eligible");
        bob.Status.Should().Be("Resigned");
        bob.TenureYears.Should().Be(4.6m);
        r.Rows[1].Reason.Should().BeNull();
        r.Rows[1].TenureYears.Should().BeNull();
        r.Rows[2].Reason.Should().Be("Contract end");

        r.Totals.Joined.Should().Be(1);
        r.Totals.Left.Should().Be(1);
        r.Totals.Leaving.Should().Be(1);
        r.Totals.NetChange.Should().Be(0);
        r.Totals.StartHeadcount.Should().Be(4); // Bob, Cy, Dee, Eve
        r.Totals.EndHeadcount.Should().Be(4);   // Ann, Cy, Dee, Eve
        r.Totals.TurnoverPercent.Should().Be(25m);
        _authority.Verify(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ActiveCompanyWideCoverage_AlsoSeesFormerStaff()
    {
        CompanyCoverage();
        Quarter();

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.FormerStaffIncluded.Should().BeTrue();
        r.Rows.Should().HaveCount(3);
    }

    [Fact]
    public async Task InactiveCompanyWideCoverage_GrantsNothing()
    {
        CompanyCoverage(ManagementCoverageRecord.StatusInactive);
        Quarter();
        _inScope.Add(_records[0].EmployeeId);

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.FormerStaffIncluded.Should().BeFalse();
        r.Rows.Select(x => x.Name).Should().Equal("Ann");
    }

    [Fact]
    public async Task TeamLead_SeesOnlyJoinersInScope_NoReasonsNoHeadcount()
    {
        Quarter();
        // The lead's relationship scope: active people only, so Bob (left) and Cy (offboarding) never appear in it.
        _inScope.AddRange([_records[0].EmployeeId, _records[3].EmployeeId]);

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.FormerStaffIncluded.Should().BeFalse();
        r.Rows.Select(x => (x.Name, x.Movement)).Should().Equal(("Ann", "Joined"));
        r.Totals.StartHeadcount.Should().BeNull();
        r.Totals.EndHeadcount.Should().BeNull();
        r.Totals.TurnoverPercent.Should().BeNull();
        r.Totals.Left.Should().Be(0);
    }

    [Fact]
    public async Task NobodyInScope_EmptyReport()
    {
        Quarter();
        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        r.Rows.Should().BeEmpty();
        _movements.Verify(m => m.ListAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MovementChips_DepartmentAndSearch_Narrow()
    {
        CanOffboard();
        Quarter();
        Person("UT6", "Fay", new DateOnly(2026, 12, 1), department: DeptB);

        (await Handler().Handle(Query(movements: ["left", "leaving"]), CancellationToken.None)).Value!.Rows
            .Select(x => x.Name).Should().Equal("Bob", "Cy");
        var beta = (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!;
        beta.Rows.Select(x => x.Name).Should().Equal("Fay");
        beta.Totals.StartHeadcount.Should().Be(1);
        beta.Totals.EndHeadcount.Should().Be(2);
        beta.Totals.TurnoverPercent.Should().Be(0m);
        beta.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        (await Handler().Handle(Query(search: "ut2"), CancellationToken.None)).Value!.Rows
            .Select(x => x.Name).Should().Equal("Bob");
    }

    [Fact]
    public async Task JoinedAndLeftInRange_TwoRows()
    {
        CanOffboard();
        Person("UT7", "Gus", new DateOnly(2026, 10, 5), EmploymentStatusIds.Terminated, new DateOnly(2026, 12, 5),
            new EmployeeMovementOffboarding("completed", "termination", new DateOnly(2026, 12, 5), null));

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;

        rows.Select(x => x.Movement).Should().Equal("Joined", "Left");
        rows[1].TenureYears.Should().Be(0.2m);
        rows[1].RehireEligible.Should().BeNull();
    }

    [Fact]
    public async Task Export_Csv_ChosenColumnsKeepIdentity()
    {
        CanOffboard();
        Quarter();

        var file = (await Handler().Handle(
            new ExportJoinersLeaversReportQuery(From, To, null, null, "csv", ["movement", "reason"]), CancellationToken.None)).Value!;

        file.FileName.Should().Be("joiners-leavers-2026-10-01-to-2026-12-31.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Movement,Reason");
        lines[1].Should().Be("UT2,Bob,Left,Resignation");
    }

    [Fact]
    public async Task Export_XlsxAndBadInput()
    {
        Quarter();
        _inScope.Add(_records[0].EmployeeId);

        var xlsx = (await Handler().Handle(
            new ExportJoinersLeaversReportQuery(From, To, null, null, null), CancellationToken.None)).Value!;
        using var book = new XLWorkbook(new MemoryStream(xlsx.Content));
        book.Worksheets.Select(w => w.Name).Should().Contain("Joiners and leavers");

        (await Handler().Handle(new ExportJoinersLeaversReportQuery(From, To, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportJoinersLeaversReportQuery(From, To, null, null, "csv", ["salary"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }
}
