using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.ProjectHours;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class ProjectHoursReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly Guid ProjectX = Guid.NewGuid(), ProjectY = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 11, 2), To = new(2026, 11, 4);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-10T10:00:00+00:00");

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<ITeamTimeReadRepository> _teamTime = new();
    private readonly Mock<ITaskHoursReadRepository> _taskHours = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly Dictionary<Guid, string> _zones = [];
    private readonly List<TeamSessionRow> _sessions = [];
    private readonly List<TaskHoursSession> _allSessions = [];
    private readonly Dictionary<Guid, TaskHoursDetail> _tasks = [];
    private IReadOnlyCollection<Guid>? _countedPeople;

    public ProjectHoursReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _identities);
        _teamTime.Setup(t => t.GetTimezonesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _zones);
        _teamTime.Setup(t => t.ListSessionsForEmployeesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, DateTimeOffset from, DateTimeOffset to, CancellationToken _) =>
            {
                _countedPeople = ids;
                return _sessions.Where(s => ids.Contains(s.EmployeeId) && s.ClockIn < to && (s.ClockOut ?? Now) > from).ToList();
            });
        _taskHours.Setup(t => t.GetTasksAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _tasks.Where(t => ids.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value));
        _taskHours.Setup(t => t.ListSessionsForTasksAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _allSessions.Where(s => ids.Contains(s.TaskId)).ToList());
    }

    private ProjectHoursReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _attendance.Object, _teamTime.Object, _taskHours.Object, _clock.Object);

    private Guid Member(string name, Guid? department = null, string zone = "UTC")
    {
        var id = Guid.NewGuid();
        _covered.Add(id);
        _identities[id] = new AttendanceHistoryEmployee(id, name, "UT" + name, null, department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null, null);
        _people[id] = new Employee { Id = id, TenantId = TenantId, DepartmentId = department };
        _zones[id] = zone;
        return id;
    }

    private Guid Task(string shortId, string title, decimal? estimate, Guid? project = null, Guid? assignee = null)
    {
        var id = Guid.NewGuid();
        var projectId = project ?? ProjectX;
        _tasks[id] = new TaskHoursDetail(id, shortId, title, projectId, projectId == ProjectX ? "Payroll revamp" : "Mobile app",
            "Sprint 4", "In progress", false, new DateOnly(2026, 11, 20), null, estimate, assignee);
        return id;
    }

    /// <summary>A session by a visible person: counted in range and in the task's all-time total.</summary>
    private void Session(Guid employee, Guid task, string clockIn, string? clockOut)
    {
        var (start, end) = (DateTimeOffset.Parse(clockIn), clockOut is null ? (DateTimeOffset?)null : DateTimeOffset.Parse(clockOut));
        _sessions.Add(new TeamSessionRow(employee, task, start, end));
        _allSessions.Add(new TaskHoursSession(task, start, end));
    }

    /// <summary>Time on the task outside the range or by someone else: only in the all-time total.</summary>
    private void Earlier(Guid task, double hours) =>
        _allSessions.Add(new TaskHoursSession(task, DateTimeOffset.Parse("2026-10-01T09:00:00Z"),
            DateTimeOffset.Parse("2026-10-01T09:00:00Z").AddHours(hours)));

    private static GetProjectHoursReportQuery Query(Guid? department = null, Guid? project = null, string? search = null,
        params string[] budget) => new(From, To, department, project, search, budget);

    [Fact]
    public async Task NoPermission_Forbidden()
    {
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task BadRangeOrBudget_BadRequest()
    {
        (await Handler().Handle(new GetProjectHoursReportQuery(To, From, null, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new GetProjectHoursReportQuery(From, From.AddDays(ProjectHoursReportHandler.MaxRangeDays), null, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(budget: "late"), CancellationToken.None)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task ComparesTotalLoggedWithEstimate_AndKeepsInRangeSeparate()
    {
        var ann = Member("Ann", DeptA);
        var payslips = Task("PAY-12", "Payslip PDF", 4m, ProjectX, ann);
        Session(ann, payslips, "2026-11-02T09:00:00Z", "2026-11-02T11:00:00Z");
        Session(ann, payslips, "2026-11-03T09:00:00Z", "2026-11-03T09:30:00Z");
        Earlier(payslips, 3);

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        var row = r.Rows.Should().ContainSingle().Subject;
        row.TaskId.Should().Be("PAY-12");
        row.Project.Should().Be("Payroll revamp");
        row.Assignee.Should().Be("Ann");
        row.EstimatedHours.Should().Be(4m);
        row.LoggedHours.Should().Be(2.5m);
        row.TotalLoggedHours.Should().Be(5.5m);
        row.RemainingHours.Should().Be(0m);
        row.UsedPercent.Should().Be(137.5m);
        row.BudgetKey.Should().Be("over");
        row.Budget.Should().Be("Over estimate");
        r.Totals.Should().Be(new ProjectHoursReportTotals(1, 4m, 2.5m, 5.5m, 1, 0, 0));
    }

    [Fact]
    public async Task WithinAndNoEstimate_AndZeroEstimateCountsAsNone()
    {
        var ann = Member("Ann");
        var within = Task("PAY-1", "Within", 10m);
        var none = Task("PAY-2", "No estimate", null);
        var zero = Task("PAY-3", "Zero estimate", 0m);
        foreach (var t in new[] { within, none, zero })
            Session(ann, t, "2026-11-02T09:00:00Z", "2026-11-02T10:00:00Z");

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.Rows.Select(x => (x.TaskId, x.BudgetKey, x.RemainingHours, x.UsedPercent)).Should().Equal(
            ("PAY-1", "within", 9m, 10m),
            ("PAY-2", "none", (decimal?)null, (decimal?)null),
            ("PAY-3", "none", (decimal?)null, (decimal?)null));
        r.Rows.Single(x => x.TaskId == "PAY-3").EstimatedHours.Should().BeNull();
        r.Totals.EstimatedHours.Should().Be(10m);
        r.Totals.WithinEstimate.Should().Be(1);
        r.Totals.NoEstimate.Should().Be(2);
    }

    [Fact]
    public async Task TasksWithoutTimeInRange_AreLeftOut()
    {
        var ann = Member("Ann");
        Task("PAY-9", "Only worked on last month", 2m, ProjectX, ann);
        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        r.Rows.Should().BeEmpty();
        r.Totals.Tasks.Should().Be(0);
    }

    [Fact]
    public async Task RangeIsEachPersonsLocalDays_AndOpenSessionsCountToNow()
    {
        // Colombo is UTC+5:30: 2 Nov starts at 1 Nov 18:30 UTC.
        var ravi = Member("Ravi", zone: "Asia/Colombo");
        var task = Task("MOB-3", "Login screen", 20m, ProjectY, ravi);
        Session(ravi, task, "2026-11-01T18:00:00Z", "2026-11-01T19:30:00Z");
        Session(ravi, task, "2026-11-04T17:30:00Z", null);

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        // In range: 18:30–19:30 (1h) + 17:30–18:30 on the last local day (1h). All-time: 1.5h + open session up to now.
        row.LoggedHours.Should().Be(2m);
        row.TotalLoggedHours.Should().Be(1.5m + (decimal)(Now - DateTimeOffset.Parse("2026-11-04T17:30:00Z")).TotalHours);
    }

    [Fact]
    public async Task AssigneeOutsideTheViewersScope_IsNotNamed()
    {
        var ann = Member("Ann");
        var mine = Task("PAY-4", "Mine", 8m, ProjectX, ann);
        var foreign = Task("PAY-5", "Foreign", 8m, ProjectX, Guid.NewGuid());
        var nobody = Task("PAY-6", "Unassigned", 8m, ProjectX);
        foreach (var t in new[] { mine, foreign, nobody })
            Session(ann, t, "2026-11-02T09:00:00Z", "2026-11-02T10:00:00Z");

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;

        rows.Select(r => r.Assignee).Should().Equal("Ann", "Not in your view", null);
        (await Handler().Handle(Query(search: "ann"), CancellationToken.None)).Value!.Rows.Select(r => r.TaskId).Should().Equal("PAY-4");
    }

    [Fact]
    public async Task DepartmentNarrowsWhoseTimeCounts_ProjectNarrowsTasks()
    {
        var ann = Member("Ann", DeptA);
        var bob = Member("Bob", DeptB);
        var pay = Task("PAY-1", "Pay", 5m, ProjectX);
        var mob = Task("MOB-1", "Mob", 5m, ProjectY);
        Session(ann, pay, "2026-11-02T09:00:00Z", "2026-11-02T10:00:00Z");
        Session(bob, mob, "2026-11-02T09:00:00Z", "2026-11-02T10:00:00Z");

        var byDept = (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!;
        byDept.Rows.Select(r => r.TaskId).Should().Equal("MOB-1");
        _countedPeople.Should().BeEquivalentTo([bob]);
        byDept.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");

        var byProject = (await Handler().Handle(Query(project: ProjectX), CancellationToken.None)).Value!;
        byProject.Rows.Select(r => r.TaskId).Should().Equal("PAY-1");
        byProject.Projects.Select(p => p.Name).Should().Equal("Mobile app", "Payroll revamp");
    }

    [Fact]
    public async Task BudgetChipsAndSearch_Narrow()
    {
        var ann = Member("Ann");
        var over = Task("PAY-1", "Payslip PDF", 1m, ProjectX, ann);
        var none = Task("MOB-1", "Login screen", null, ProjectY, ann);
        var within = Task("PAY-2", "Tax table", 10m, ProjectX, ann);
        Session(ann, over, "2026-11-02T09:00:00Z", "2026-11-02T11:00:00Z");
        Session(ann, none, "2026-11-02T11:00:00Z", "2026-11-02T12:00:00Z");
        Session(ann, within, "2026-11-02T12:00:00Z", "2026-11-02T13:00:00Z");

        (await Handler().Handle(Query(budget: ["over", "none"]), CancellationToken.None)).Value!.Rows
            .Select(r => r.TaskId).Should().Equal("MOB-1", "PAY-1");
        var searched = (await Handler().Handle(Query(search: "tax"), CancellationToken.None)).Value!;
        searched.Rows.Select(r => r.TaskId).Should().Equal("PAY-2");
        searched.Totals.Tasks.Should().Be(1);
        (await Handler().Handle(Query(search: "mob-1"), CancellationToken.None)).Value!.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task NoVisiblePeople_EmptyReport()
    {
        var r = await Handler().Handle(Query(), CancellationToken.None);
        r.IsSuccess.Should().BeTrue();
        r.Value!.Rows.Should().BeEmpty();
        _taskHours.Verify(t => t.GetTasksAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Export_WritesChosenColumnsWithTaskAlwaysKept()
    {
        var ann = Member("Ann");
        var t = Task("PAY-12", "Payslip, PDF", 4m, ProjectX, ann);
        Session(ann, t, "2026-11-02T09:00:00Z", "2026-11-02T11:00:00Z");

        var csv = (await Handler().Handle(new ExportProjectHoursReportQuery(From, To, null, null, null, "csv", ["totalLoggedHours"]), CancellationToken.None)).Value!;
        csv.FileName.Should().Be("project-hours-2026-11-02-to-2026-11-04.csv");
        var lines = Encoding.UTF8.GetString(csv.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Task ID,Task,Total logged");
        lines[1].Should().Be("PAY-12,\"Payslip, PDF\",2");

        var xlsx = (await Handler().Handle(new ExportProjectHoursReportQuery(From, To, null, null, null, null), CancellationToken.None)).Value!;
        using var book = new XLWorkbook(new MemoryStream(xlsx.Content));
        book.Worksheets.Select(w => w.Name).Should().Contain("Project hours");

        (await Handler().Handle(new ExportProjectHoursReportQuery(From, To, null, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportProjectHoursReportQuery(From, To, null, null, null, "csv", ["bogus"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }
}
