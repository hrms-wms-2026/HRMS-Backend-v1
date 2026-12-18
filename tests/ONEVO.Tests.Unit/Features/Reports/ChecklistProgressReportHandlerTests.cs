using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.ChecklistProgress;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class ChecklistProgressReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid PositionId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 14);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IPositionAssignmentRepository> _assignments = new();
    private readonly Mock<IPositionRepository> _positions = new();
    private readonly Mock<IChecklistProgressReadRepository> _checklists = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _inScope = [];
    private readonly List<ManagementCoverageRecord> _coverage = [];
    private readonly List<ChecklistProgressTask> _tasks = [];

    public ChecklistProgressReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-14T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _employees.Setup(e => e.ListPositionNamesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                ids.ToDictionary(id => id, _ => "Developer"));
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, true, _inScope.ToList()));
        _assignments.Setup(a => a.GetActivePrimaryAsync(TenantId, _actor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAssignment { EmployeeId = _actor.Id, PositionId = PositionId });
        _positions.Setup(p => p.ListCoverageByOwnerPositionAsync(TenantId, LegalEntityId, PositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _coverage);
        _checklists.Setup(c => c.ListAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _tasks);
    }

    private ChecklistProgressReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _assignments.Object, _positions.Object,
        _checklists.Object, _clock.Object);

    private static GetChecklistProgressReportQuery Query(Guid? department = null, string? search = null, string[]? states = null) =>
        new(department, search, states);

    private void CanOffboard() => _user.Setup(u => u.HasPermission("employees:offboard")).Returns(true);

    private sealed record Person(Guid Id, string Number, string Name, Guid Department);

    private Person NewPerson(string number, string name, Guid? department = null, bool inScope = true)
    {
        var person = new Person(Guid.NewGuid(), number, name, department ?? DeptA);
        if (inScope)
            _inScope.Add(person.Id);
        return person;
    }

    private void AddTask(Person p, string title, DateOnly due, bool done = false, bool bypassed = false,
        string lifecycle = "onboarding", Guid? record = null, int? sequence = null)
    {
        _tasks.Add(new ChecklistProgressTask(
            p.Id, p.Number, p.Name, p.Department, p.Department == DeptB ? "Beta" : "Alpha", new DateOnly(2026, 12, 1),
            lifecycle, record, record is null ? null : DateTimeOffset.Parse("2026-12-05T08:00:00Z"),
            record is null ? null : new DateOnly(2026, 12, 31), title, sequence, due, done, bypassed));
    }

    [Fact]
    public async Task Counts_done_skipped_open_and_overdue_tasks_and_picks_the_next_task()
    {
        var ann = NewPerson("E1", "Ann Able");
        AddTask(ann, "Sign contract", Today.AddDays(-5), done: true);
        AddTask(ann, "Laptop", Today.AddDays(-3), bypassed: true);
        AddTask(ann, "Badge", Today.AddDays(-1));                 // overdue
        AddTask(ann, "Buddy intro", Today);                       // due today: open, not overdue
        AddTask(ann, "Training", Today.AddDays(7));

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.Checklist.Should().Be("Onboarding");
        row.Position.Should().Be("Developer");
        row.StartDate.Should().Be(new DateOnly(2026, 12, 1));
        row.LastWorkingDay.Should().BeNull();
        (row.Tasks, row.Done, row.Skipped, row.Open, row.Overdue).Should().Be((5, 1, 1, 3, 1));
        row.PercentComplete.Should().Be(40.0m);
        row.NextTask.Should().Be("Badge");
        row.NextDueDate.Should().Be(Today.AddDays(-1));
        row.State.Should().Be("In progress");
    }

    [Fact]
    public async Task A_checklist_with_nothing_open_is_finished()
    {
        var ann = NewPerson("E1", "Ann Able");
        AddTask(ann, "Sign contract", Today.AddDays(-5), done: true);
        AddTask(ann, "Laptop", Today.AddDays(-30), bypassed: true);

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.StateKey.Should().Be("finished");
        row.PercentComplete.Should().Be(100m);
        row.Overdue.Should().Be(0);
        row.NextTask.Should().BeNull();
    }

    [Fact]
    public async Task Without_company_view_shows_onboarding_of_people_in_scope_only()
    {
        var ann = NewPerson("E1", "Ann Able");
        var hidden = NewPerson("E2", "Hal Hidden", inScope: false);
        AddTask(ann, "Badge", Today);
        AddTask(ann, "Return laptop", Today, lifecycle: "offboarding", record: Guid.NewGuid());
        AddTask(hidden, "Badge", Today);

        var report = (await Handler().Handle(Query(), default)).Value!;

        report.OffboardingIncluded.Should().BeFalse();
        report.Rows.Select(r => (r.Name, r.ChecklistKey)).Should().Equal(("Ann Able", "onboarding"));
        _authority.Verify(a => a.ResolveVisibilityAsync(
            It.Is<EmployeeAuthorityVisibilityRequest>(r =>
                r.RequiredPermission == EmployeeAuthorityVisibilityRequest.RelationshipOnly
                && r.IncludeSelf
                && r.Purpose == EmployeeAuthorityPurpose.EmployeeListRead),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Offboarders_see_every_checklist_in_the_legal_entity_grouped_by_offboarding_record()
    {
        CanOffboard();
        var ann = NewPerson("E1", "Ann Able", inScope: false);
        var ben = NewPerson("E2", "Ben Bold", inScope: false);
        var record = Guid.NewGuid();
        AddTask(ann, "Badge", Today, done: true);
        AddTask(ben, "Return laptop", Today.AddDays(-2), lifecycle: "offboarding", record: record);
        AddTask(ben, "Exit interview", Today.AddDays(3), lifecycle: "offboarding", record: record);
        AddTask(ben, "Old item", Today.AddDays(-90), lifecycle: "offboarding", record: null);

        var report = (await Handler().Handle(Query(), default)).Value!;

        report.OffboardingIncluded.Should().BeTrue();
        report.Rows.Select(r => r.ChecklistKey).Should().Equal("onboarding", "offboarding");
        var off = report.Rows.Single(r => r.ChecklistKey == "offboarding");
        off.Tasks.Should().Be(2);
        off.Overdue.Should().Be(1);
        off.StartDate.Should().Be(new DateOnly(2026, 12, 5));
        off.LastWorkingDay.Should().Be(new DateOnly(2026, 12, 31));
        _authority.Verify(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Company_wide_coverage_also_sees_offboarding()
    {
        _coverage.Add(new ManagementCoverageRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId, OwnerPositionId = PositionId,
            CoveredTargetType = ManagementCoverageRecord.TargetCompany, Status = ManagementCoverageRecord.StatusActive,
        });
        var ben = NewPerson("E2", "Ben Bold", inScope: false);
        AddTask(ben, "Return laptop", Today, lifecycle: "offboarding", record: Guid.NewGuid());

        var report = (await Handler().Handle(Query(), default)).Value!;

        report.OffboardingIncluded.Should().BeTrue();
        report.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task State_chips_keep_in_progress_finished_or_overdue_rows()
    {
        var ann = NewPerson("E1", "Ann Able");
        var ben = NewPerson("E2", "Ben Bold");
        var cal = NewPerson("E3", "Cal Calm");
        AddTask(ann, "Badge", Today.AddDays(-1));                // in progress, overdue
        AddTask(ben, "Badge", Today.AddDays(2));                 // in progress
        AddTask(cal, "Badge", Today.AddDays(-1), done: true);    // finished

        async Task<string[]> Names(params string[] states) =>
            (await Handler().Handle(Query(states: states), default)).Value!.Rows.Select(r => r.Name).ToArray();

        (await Names("in_progress")).Should().BeEquivalentTo("Ann Able", "Ben Bold");
        (await Names("overdue")).Should().Equal("Ann Able");
        (await Names("finished")).Should().Equal("Cal Calm");
        (await Names("Overdue", "finished")).Should().BeEquivalentTo("Ann Able", "Cal Calm");
        (await Names()).Should().HaveCount(3);
    }

    [Fact]
    public async Task Department_and_search_narrow_rows_and_search_matches_task_titles()
    {
        var ann = NewPerson("E1", "Ann Able");
        var ben = NewPerson("E2", "Ben Bold", DeptB);
        AddTask(ann, "Badge", Today);
        AddTask(ben, "Security training", Today);

        var report = (await Handler().Handle(Query(search: "security"), default)).Value!;
        report.Rows.Select(r => r.Name).Should().Equal("Ben Bold");
        report.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");

        (await Handler().Handle(Query(department: DeptA), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ann Able");
    }

    [Fact]
    public async Task Totals_count_checklists_and_tasks()
    {
        CanOffboard();
        var ann = NewPerson("E1", "Ann Able");
        var ben = NewPerson("E2", "Ben Bold");
        AddTask(ann, "Badge", Today.AddDays(-1));
        AddTask(ann, "Laptop", Today.AddDays(1));
        AddTask(ben, "Return laptop", Today, done: true, lifecycle: "offboarding", record: Guid.NewGuid());

        var totals = (await Handler().Handle(Query(), default)).Value!.Totals;

        totals.Should().Be(new ChecklistProgressReportTotals(2, 1, 1, 1, 1, 2, 1));
    }

    [Fact]
    public async Task Unknown_state_is_rejected_and_unauthenticated_is_refused()
    {
        (await Handler().Handle(Query(states: ["late"]), default)).StatusCode.Should().Be(400);
        _user.SetupGet(u => u.IsAuthenticated).Returns(false);
        (await Handler().Handle(Query(), default)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Nobody_in_scope_returns_an_empty_report_without_reading_checklists()
    {
        var report = (await Handler().Handle(Query(), default)).Value!;

        report.Rows.Should().BeEmpty();
        report.AsOf.Should().Be(Today);
        _checklists.Verify(c => c.ListAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Csv_export_writes_the_chosen_columns_plus_the_required_ones()
    {
        var ann = NewPerson("E1", "Ann Able");
        AddTask(ann, "Badge", Today.AddDays(-1));

        var file = (await Handler().Handle(
            new ExportChecklistProgressReportQuery(null, null, "csv", ["checklist", "overdue"]), default)).Value!;

        file.FileName.Should().Be("checklist-progress-2026-12-14.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Checklist,Overdue");
        lines[1].Should().Be("E1,Ann Able,Onboarding,1");
    }

    [Fact]
    public async Task Xlsx_export_has_the_rows_and_a_summary()
    {
        var ann = NewPerson("E1", "Ann Able");
        AddTask(ann, "Badge", Today);

        var file = (await Handler().Handle(new ExportChecklistProgressReportQuery(null, null, null), default)).Value!;

        using var book = new XLWorkbook(new MemoryStream(file.Content));
        book.Worksheets.Select(w => w.Name).Should().Contain("Checklist progress");
        book.Worksheet("Checklist progress").Cell(2, 2).GetString().Should().Be("Ann Able");
    }

    [Fact]
    public async Task Export_rejects_unknown_columns_and_formats()
    {
        (await Handler().Handle(new ExportChecklistProgressReportQuery(null, null, "pdf"), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportChecklistProgressReportQuery(null, null, "csv", ["salary"]), default))
            .StatusCode.Should().Be(400);
    }
}
