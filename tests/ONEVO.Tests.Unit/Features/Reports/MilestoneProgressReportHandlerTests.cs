using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.MilestoneProgress;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Sprints.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.WorkManagement.Sprints.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class MilestoneProgressReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid CallerId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid Apollo = Guid.NewGuid(), Hermes = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 31);
    /// <summary>15:30 on 14 December in Asia/Kolkata, so today is 2026-12-14.</summary>
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-14T10:00:00Z");
    private static readonly DateOnly Today = new(2026, 12, 14);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<ICallerIdentityResolver> _identity = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IMilestoneProgressReadRepository> _milestones = new();
    private readonly Mock<ITaskHoursReadRepository> _taskHours = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly List<MilestoneProgressItem> _items = [];
    private readonly List<TaskHoursSession> _sessions = [];

    public MilestoneProgressReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _identity.Setup(i => i.ResolveCallerEmployeeIdAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(CallerId);
        _identity.Setup(i => i.ResolveDisplayNamesByEmployeeIdAsync(TenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyList<Guid> ids, CancellationToken _) => ids.ToDictionary(id => id, id => id == CallerId ? "Maya Lead" : "Someone"));
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Employee>
            {
                [CallerId] = new() { Id = CallerId, TenantId = TenantId, LegalEntityId = LegalEntityId },
            });
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = LegalEntityId, TenantId = TenantId, Name = "Co", Timezone = "Asia/Kolkata" });
        _milestones.Setup(m => m.ListForMemberAsync(TenantId, CallerId, From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _items);
        _taskHours.Setup(t => t.ListSessionsForTasksAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _sessions);
    }

    private MilestoneProgressReportHandler Handler() => new(
        _user.Object, _identity.Object, _employees.Object, _legalEntities.Object, _milestones.Object, _taskHours.Object,
        _clock.Object);

    private static GetMilestoneProgressReportQuery Query(string[]? statuses = null, Guid? project = null, string? search = null) =>
        new(From, To, project, search, statuses);

    private MilestoneProgressItem Milestone(string name, string status, DateOnly? start = null, DateOnly? end = null,
        Guid? project = null, IReadOnlyList<MilestoneTaskFact>? tasks = null, DateTimeOffset? completedAt = null,
        DateTimeOffset? startedAt = null, IReadOnlyList<MilestoneTasksAdded>? added = null, string? goal = null)
    {
        var item = new MilestoneProgressItem(
            Guid.NewGuid(), project ?? Apollo, project == Hermes ? "Hermes" : "Apollo", name, goal, status, start, end,
            status == SprintStatuses.Complete ? completedAt : null, status == SprintStatuses.Achieved ? completedAt : null,
            CallerId, startedAt, tasks ?? [], added ?? []);
        _items.Add(item);
        return item;
    }

    private static MilestoneTaskFact Task(bool complete, DateOnly? due = null) => new(Guid.NewGuid(), complete, due);

    [Fact]
    public async Task Rejects_a_bad_range_an_unknown_status_and_a_caller_without_an_employee()
    {
        (await Handler().Handle(new GetMilestoneProgressReportQuery(To, From, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new GetMilestoneProgressReportQuery(From, From.AddDays(92), null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(["active", "late"]), CancellationToken.None)).StatusCode.Should().Be(400);

        _identity.Setup(i => i.ResolveCallerEmployeeIdAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync((Guid?)null);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task An_active_milestone_shows_progress_overdue_tasks_days_left_and_hours()
    {
        var done = Task(true);
        var open = Task(false, Today.AddDays(-1));
        Milestone("Sprint 7", SprintStatuses.Active, Today.AddDays(-10), Today.AddDays(4),
            tasks: [done, open, Task(false, Today), Task(false)], goal: "  Ship login  ");
        _sessions.Add(new TaskHoursSession(done.TaskId, Now.AddHours(-5), Now.AddHours(-3)));
        _sessions.Add(new TaskHoursSession(open.TaskId, Now.AddMinutes(-30), null));
        _sessions.Add(new TaskHoursSession(Guid.NewGuid(), Now.AddHours(-9), Now));

        var report = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        var row = report.Rows.Single();
        row.Status.Should().Be("Active");
        row.TasksDone.Should().Be(1);
        row.TasksTotal.Should().Be(4);
        row.PercentDone.Should().Be(25m);
        row.OverdueTasks.Should().Be(1);
        row.DaysLeft.Should().Be(4);
        row.RunningLate.Should().BeFalse();
        row.HoursLogged.Should().Be(2.5m);
        row.FinishedOn.Should().BeNull();
        row.Goal.Should().Be("Ship login");
        row.CreatedBy.Should().Be("Maya Lead");
        report.Timezone.Should().Be("Asia/Kolkata");
    }

    [Fact]
    public async Task An_active_milestone_past_its_end_is_running_late_and_the_chip_keeps_only_those()
    {
        Milestone("Late one", SprintStatuses.Active, Today.AddDays(-20), Today.AddDays(-3));
        Milestone("On track", SprintStatuses.Active, Today.AddDays(-2), Today.AddDays(5));
        Milestone("Done", SprintStatuses.Complete, Today.AddDays(-20), Today.AddDays(-3), completedAt: Now.AddDays(-4));

        var all = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        all.Rows.Single(r => r.Milestone == "Late one").DaysLeft.Should().Be(-3);
        all.Totals.RunningLate.Should().Be(1);

        var late = (await Handler().Handle(Query(["active", "complete", "running_late"]), CancellationToken.None)).Value!;
        late.Rows.Should().ContainSingle().Which.Milestone.Should().Be("Late one");
    }

    [Fact]
    public async Task A_finished_milestone_says_when_and_whether_it_was_on_time_in_the_companys_timezone()
    {
        // 19:00 UTC on 10 Dec is 00:30 on 11 Dec in Kolkata: one day after the end date.
        Milestone("Late", SprintStatuses.Complete, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10),
            completedAt: DateTimeOffset.Parse("2026-12-10T19:00:00Z"));
        Milestone("Early", SprintStatuses.Achieved, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10),
            completedAt: DateTimeOffset.Parse("2026-12-09T10:00:00Z"));

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;

        var late = rows.Single(r => r.Milestone == "Late");
        late.FinishedOn.Should().Be(new DateOnly(2026, 12, 11));
        late.Delivery.Should().Be("Late");
        late.DaysLeft.Should().BeNull();
        rows.Single(r => r.Milestone == "Early").Delivery.Should().Be("On time");
    }

    [Fact]
    public async Task Counts_tasks_added_after_the_start_that_are_still_in_the_milestone()
    {
        var before = Task(false);
        var after = Task(false);
        var movedOut = Guid.NewGuid();
        var started = Now.AddDays(-5);
        Milestone("Sprint 8", SprintStatuses.Active, Today.AddDays(-5), Today.AddDays(5), tasks: [before, after],
            startedAt: started,
            added:
            [
                new MilestoneTasksAdded(started.AddDays(-1), $$"""{"taskIds":["{{before.TaskId}}"]}"""),
                new MilestoneTasksAdded(started.AddDays(1), $$"""{"taskIds":["{{after.TaskId}}","{{movedOut}}"]}"""),
                new MilestoneTasksAdded(started.AddDays(2), $$"""{"TaskIds":["{{after.TaskId}}"]}"""),
                new MilestoneTasksAdded(started.AddDays(3), "not json"),
            ]);
        Milestone("Draft", SprintStatuses.Draft, tasks: [Task(false)]);

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;

        rows.Single(r => r.Milestone == "Sprint 8").TasksAddedAfterStart.Should().Be(1);
        rows.Single(r => r.Milestone == "Draft").TasksAddedAfterStart.Should().BeNull();
    }

    [Fact]
    public async Task Filters_by_status_project_and_search_lists_drafts_last_and_totals_the_rows()
    {
        Milestone("Backlog ideas", SprintStatuses.Draft, tasks: [Task(false)]);
        Milestone("Sprint 2", SprintStatuses.Active, new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 20),
            tasks: [Task(true), Task(true), Task(false)]);
        Milestone("Sprint 1", SprintStatuses.Achieved, new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 5),
            tasks: [Task(true)], completedAt: Now.AddDays(-9));
        Milestone("Launch", SprintStatuses.Active, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), project: Hermes);

        var report = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        report.Rows.Select(r => r.Milestone).Should().Equal("Sprint 1", "Sprint 2", "Backlog ideas", "Launch");
        report.Totals.Should().Be(new MilestoneProgressReportTotals(4, 1, 2, 0, 1, 0, 3, 5, 60m, 0m));
        report.Projects.Select(p => p.Name).Should().Equal("Apollo", "Hermes");
        report.Rows.Single(r => r.Milestone == "Launch").PercentDone.Should().BeNull();

        (await Handler().Handle(Query(["active"]), CancellationToken.None)).Value!.Rows.Should().HaveCount(2);
        (await Handler().Handle(Query(project: Hermes), CancellationToken.None)).Value!.Rows.Should().ContainSingle();
        (await Handler().Handle(Query(search: "sprint"), CancellationToken.None)).Value!.Rows.Should().HaveCount(2);
        (await Handler().Handle(Query(search: "hermes"), CancellationToken.None)).Value!.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task Exports_the_chosen_columns_as_csv_and_rejects_unknown_columns_and_formats()
    {
        Milestone("Sprint 7", SprintStatuses.Active, Today.AddDays(-3), Today.AddDays(3), tasks: [Task(true)]);

        var file = await Handler().Handle(new ExportMilestoneProgressReportQuery(
            From, To, null, null, "csv", ["status", "percentDone"]), CancellationToken.None);
        file.IsSuccess.Should().BeTrue();
        file.Value!.FileName.Should().Be("milestone-progress-2026-12-01-to-2026-12-31.csv");
        Encoding.UTF8.GetString(file.Value.Content).Should().Contain("Project,Milestone,Status,% done");

        var xlsx = await Handler().Handle(new ExportMilestoneProgressReportQuery(From, To, null, null, null), CancellationToken.None);
        using var workbook = new XLWorkbook(new MemoryStream(xlsx.Value!.Content));
        workbook.Worksheet(1).Cell(1, 8).GetString().Should().Be("% done");
        workbook.Worksheets.Should().HaveCount(2);

        (await Handler().Handle(new ExportMilestoneProgressReportQuery(From, To, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportMilestoneProgressReportQuery(From, To, null, null, "csv", ["budget"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }
}
