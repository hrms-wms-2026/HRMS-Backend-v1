using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.Timesheet;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Projects.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.WorkManagement.Projects.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class TimesheetReportHandlerTests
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
    private readonly Mock<IProjectRepository> _projects = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly Dictionary<Guid, string> _zones = [];
    private readonly List<TeamSessionRow> _sessions = [];
    private readonly Dictionary<Guid, TeamTaskRow> _tasks = [];

    public TimesheetReportHandlerTests()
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
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> _, DateTimeOffset from, DateTimeOffset to, CancellationToken _) =>
                _sessions.Where(s => s.ClockIn < to && (s.ClockOut ?? Now) > from).ToList());
        _teamTime.Setup(t => t.GetTasksAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _tasks);
        _projects.Setup(p => p.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new List<Project>
            {
                new() { Id = ProjectX, TenantId = TenantId, Name = "Payroll revamp" },
                new() { Id = ProjectY, TenantId = TenantId, Name = "Mobile app" },
            });
    }

    private TimesheetReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _attendance.Object, _teamTime.Object, _projects.Object, _clock.Object);

    private Guid Member(string number, string name, Guid? department, string zone = "UTC")
    {
        var id = Guid.NewGuid();
        _covered.Add(id);
        _identities[id] = new AttendanceHistoryEmployee(id, name, number, null, department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null, null);
        _people[id] = new Employee { Id = id, TenantId = TenantId, DepartmentId = department };
        _zones[id] = zone;
        return id;
    }

    private Guid Task(string shortId, string title, Guid? project)
    {
        var id = Guid.NewGuid();
        _tasks[id] = new TeamTaskRow(id, shortId, title, null, project, false, 0m);
        return id;
    }

    private void Session(Guid employee, Guid task, string clockIn, string? clockOut) =>
        _sessions.Add(new TeamSessionRow(employee, task, DateTimeOffset.Parse(clockIn), clockOut is null ? null : DateTimeOffset.Parse(clockOut)));

    private static GetTimesheetReportQuery Query(Guid? department = null, Guid? project = null, string? search = null, int? limit = null) =>
        new(From, To, department, project, search, limit);

    [Fact]
    public async Task NoPermission_Forbidden()
    {
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task BadRanges_BadRequest()
    {
        (await Handler().Handle(new GetTimesheetReportQuery(To, From, null, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new GetTimesheetReportQuery(From, From.AddDays(TimesheetReportHandler.MaxRangeDays), null, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task SumsSessionsPerDayAndTask_WithProjectAndTaskId()
    {
        var ann = Member("UT1", "Ann", DeptA);
        var payslips = Task("PAY-12", "Payslip PDF", ProjectX);
        var login = Task("MOB-3", "Login screen", ProjectY);
        Session(ann, payslips, "2026-11-02T09:00:00Z", "2026-11-02T10:30:00Z");
        Session(ann, payslips, "2026-11-02T14:00:00Z", "2026-11-02T14:45:00Z");
        Session(ann, login, "2026-11-02T11:00:00Z", "2026-11-02T12:00:00Z");

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.Rows.Should().HaveCount(2);
        var pay = r.Rows.Single(x => x.TaskId == "PAY-12");
        pay.Minutes.Should().Be(135);
        pay.Hours.Should().Be(2.25m);
        pay.Project.Should().Be("Payroll revamp");
        pay.Date.Should().Be(new DateOnly(2026, 11, 2));
        r.Totals.Minutes.Should().Be(195);
        r.Totals.Hours.Should().Be(3.25m);
        r.Totals.Employees.Should().Be(1);
        r.Totals.Tasks.Should().Be(2);
    }

    [Fact]
    public async Task SplitsAtLocalMidnight_InTheEmployeesOwnZone()
    {
        // Colombo is UTC+5:30: 17:00Z = 22:30 local on the 2nd, 20:30Z = 02:00 local on the 3rd.
        var ann = Member("UT1", "Ann", null, "Asia/Colombo");
        var task = Task("PAY-1", "Night run", ProjectX);
        Session(ann, task, "2026-11-02T17:00:00Z", "2026-11-02T20:30:00Z");

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.Rows.Select(x => (x.Date, x.Minutes)).Should().Equal(
            (new DateOnly(2026, 11, 2), 90),
            (new DateOnly(2026, 11, 3), 120));
    }

    [Fact]
    public async Task ClipsToTheRange_AndCountsOpenSessionsUpToNow()
    {
        var ann = Member("UT1", "Ann", null);
        var task = Task("PAY-1", "Long one", ProjectX);
        // Started before the range: only the part from Nov 2 00:00 counts.
        Session(ann, task, "2026-11-01T23:00:00Z", "2026-11-02T01:00:00Z");
        // Still open: counts to the end of the range (Nov 4 24:00), since now is later.
        Session(ann, task, "2026-11-04T22:00:00Z", null);

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.Rows.Select(x => (x.Date, x.Minutes)).Should().Equal(
            (new DateOnly(2026, 11, 2), 60),
            (new DateOnly(2026, 11, 4), 120));
    }

    [Fact]
    public async Task DepartmentProjectAndSearchNarrow_OptionListsStayWhole()
    {
        var ann = Member("UT1", "Ann", DeptA);
        var bob = Member("UT2", "Bob", DeptB);
        var pay = Task("PAY-1", "Payslip PDF", ProjectX);
        var mob = Task("MOB-1", "Login screen", ProjectY);
        Session(ann, pay, "2026-11-02T09:00:00Z", "2026-11-02T10:00:00Z");
        Session(bob, mob, "2026-11-02T09:00:00Z", "2026-11-02T10:00:00Z");

        var byDept = (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!;
        byDept.Rows.Single().Name.Should().Be("Bob");
        byDept.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        byDept.Projects.Select(p => p.Name).Should().Equal("Mobile app", "Payroll revamp");

        var byProject = (await Handler().Handle(Query(project: ProjectX), CancellationToken.None)).Value!;
        byProject.Rows.Single().Name.Should().Be("Ann");

        var bySearch = (await Handler().Handle(Query(search: "login"), CancellationToken.None)).Value!;
        bySearch.Rows.Single().TaskId.Should().Be("MOB-1");
    }

    [Fact]
    public async Task PreviewLimit_CapsRows_TotalsCoverEverything()
    {
        var ann = Member("UT1", "Ann", null);
        for (var i = 0; i < 3; i++)
        {
            var task = Task($"T-{i}", $"Task {i}", ProjectX);
            Session(ann, task, $"2026-11-02T0{i + 1}:00:00Z", $"2026-11-02T0{i + 1}:30:00Z");
        }

        var r = (await Handler().Handle(Query(limit: 2), CancellationToken.None)).Value!;

        r.Rows.Should().HaveCount(2);
        r.TotalRows.Should().Be(3);
        r.Totals.Minutes.Should().Be(90);
    }

    [Fact]
    public async Task UnknownTask_IsLabelled_NotDropped()
    {
        var ann = Member("UT1", "Ann", null);
        Session(ann, Guid.NewGuid(), "2026-11-02T09:00:00Z", "2026-11-02T09:30:00Z");

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.Task.Should().Be(TimesheetReportHandler.UnknownTask);
        row.Project.Should().BeNull();
    }

    [Fact]
    public async Task Export_Csv_ChosenColumns_InCanonicalOrder()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Session(ann, Task("PAY-1", "Payslip, PDF", ProjectX), "2026-11-02T09:00:00Z", "2026-11-02T10:15:00Z");

        var file = (await Handler().Handle(
            new ExportTimesheetReportQuery(From, To, null, null, null, "csv", ["hours", "date", "task"]),
            CancellationToken.None)).Value!;

        file.FileName.Should().Be("timesheet-2026-11-02-to-2026-11-04.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Date,Task,Hours");
        lines[1].Should().Be("UT1,Ann,2026-11-02,\"Payslip, PDF\",1.25");
    }

    [Fact]
    public async Task Export_Xlsx_WritesRealDatesAndNumbers()
    {
        var ann = Member("UT1", "Ann", null);
        Session(ann, Task("PAY-1", "Payslip", ProjectX), "2026-11-03T09:00:00Z", "2026-11-03T09:30:00Z");

        var file = (await Handler().Handle(
            new ExportTimesheetReportQuery(From, To, null, null, null, null), CancellationToken.None)).Value!;

        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = workbook.Worksheet("Timesheet");
        sheet.Row(1).CellsUsed().Select(c => c.GetString()).Should().Equal(
            "Employee No", "Name", "Department", "Date", "Project", "Task ID", "Task", "Hours", "Minutes");
        sheet.Cell(2, 4).GetDateTime().Should().Be(new DateTime(2026, 11, 3));
        sheet.Cell(2, 8).GetValue<decimal>().Should().Be(0.5m);
        sheet.Cell(2, 9).GetValue<int>().Should().Be(30);
    }

    [Fact]
    public async Task Export_UnknownColumnOrFormat_BadRequest()
    {
        (await Handler().Handle(new ExportTimesheetReportQuery(From, To, null, null, null, "csv", ["salary"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportTimesheetReportQuery(From, To, null, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }

    [Fact]
    public void ColumnKeys_MatchRowPropertyNames()
    {
        var properties = typeof(TimesheetReportRow).GetProperties()
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet();
        TimesheetReportColumns.All.Select(c => c.Key).Should().OnlyContain(k => properties.Contains(k));
    }
}
