using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.TaskDelivery;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class TaskDeliveryReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly Guid ProjectX = Guid.NewGuid(), ProjectY = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 10);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-12T10:00:00+00:00");

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<ITeamTimeReadRepository> _teamTime = new();
    private readonly Mock<ITaskDeliveryReadRepository> _tasks = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly Dictionary<Guid, string> _zones = [];
    private readonly List<TaskDeliveryItem> _items = [];
    private IReadOnlyCollection<Guid>? _askedFor;

    public TaskDeliveryReportHandlerTests()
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
        _tasks.Setup(t => t.ListAssignedTasksAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, DateTimeOffset from, DateTimeOffset to, CancellationToken _) =>
            {
                _askedFor = ids;
                return _items.Where(i => ids.Contains(i.AssigneeId)
                    && (!i.IsComplete || (i.CompletedAt >= from && i.CompletedAt <= to))).ToList();
            });
    }

    private TaskDeliveryReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _attendance.Object, _teamTime.Object, _tasks.Object, _clock.Object);

    private static GetTaskDeliveryReportQuery Query(
        Guid? department = null, Guid? project = null, string? search = null, string[]? show = null) =>
        new(From, To, department, project, search, show);

    private Guid Member(string name, Guid? department = null, string zone = "UTC")
    {
        var id = Guid.NewGuid();
        _covered.Add(id);
        _identities[id] = new AttendanceHistoryEmployee(id, name, "UT" + name, null,
            department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null, null);
        _people[id] = new Employee { Id = id, TenantId = TenantId, DepartmentId = department };
        _zones[id] = zone;
        return id;
    }

    private void Done(Guid who, string completedAt, DateOnly? due, int? points = null, Guid? project = null) =>
        _items.Add(new TaskDeliveryItem(Guid.NewGuid(), project ?? ProjectX, (project ?? ProjectX) == ProjectX ? "Payroll" : "Mobile",
            who, true, due, DateTimeOffset.Parse(completedAt), points));

    private void Open(Guid who, DateOnly? due, Guid? project = null) =>
        _items.Add(new TaskDeliveryItem(Guid.NewGuid(), project ?? ProjectX, (project ?? ProjectX) == ProjectX ? "Payroll" : "Mobile",
            who, false, due, null, 3));

    [Fact]
    public async Task Counts_completed_on_time_late_and_open_tasks_per_person()
    {
        var ann = Member("Ann", DeptA);
        Done(ann, "2026-12-02T09:00:00Z", new DateOnly(2026, 12, 2), points: 3); // on the due day
        Done(ann, "2026-12-05T09:00:00Z", new DateOnly(2026, 12, 2), points: 5); // 3 days late
        Done(ann, "2026-12-06T09:00:00Z", new DateOnly(2026, 12, 5));            // 1 day late
        Done(ann, "2026-12-07T09:00:00Z", null, points: 2);                      // no due date
        Open(ann, new DateOnly(2026, 12, 11));                                   // overdue (before today)
        Open(ann, new DateOnly(2026, 12, 12));                                   // due today: not overdue
        Open(ann, null);

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.Should().BeEquivalentTo(new TaskDeliveryReportRow(
            ann, "UTAnn", "Ann", "Alpha", 4, 1, 2, 1, 33.3m, 2.0m, 3, 1, 10));
    }

    [Fact]
    public async Task Completions_outside_the_range_do_not_count_but_open_work_does()
    {
        var ann = Member("Ann");
        Done(ann, "2026-11-30T23:00:00Z", new DateOnly(2026, 12, 1));
        Done(ann, "2026-12-11T01:00:00Z", new DateOnly(2026, 12, 1));
        Open(ann, new DateOnly(2026, 11, 1));

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.Completed.Should().Be(0);
        row.OnTimePercent.Should().BeNull();
        row.OpenTasks.Should().Be(1);
        row.OverdueNow.Should().Be(1);
    }

    [Fact]
    public async Task Uses_the_assignees_own_days_for_the_range_and_the_due_date()
    {
        var raj = Member("Raj", zone: "Asia/Kolkata");
        // 2026-11-30 20:00 UTC is 1 December 01:30 in India: inside the range, and on the 1 December due date.
        Done(raj, "2026-11-30T20:00:00Z", new DateOnly(2026, 12, 1));
        // 2026-12-04 19:00 UTC is 5 December in India: a day after the 4 December due date.
        Done(raj, "2026-12-04T19:00:00Z", new DateOnly(2026, 12, 4));

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.Completed.Should().Be(2);
        row.OnTime.Should().Be(1);
        row.Late.Should().Be(1);
        row.AverageDaysLate.Should().Be(1.0m);
    }

    [Fact]
    public async Task Lists_everyone_in_scope_even_with_no_tasks()
    {
        Member("Ann");
        Member("Ben");

        var report = (await Handler().Handle(Query(), default)).Value!;

        report.Rows.Select(r => r.Name).Should().Equal("Ann", "Ben");
        report.Rows.Should().OnlyContain(r => r.Completed == 0 && r.OpenTasks == 0);
    }

    [Fact]
    public async Task Show_chips_keep_people_with_overdue_tasks_or_late_completions()
    {
        var ann = Member("Ann");
        var ben = Member("Ben");
        Member("Cal");
        Open(ann, new DateOnly(2026, 12, 1));
        Done(ben, "2026-12-05T09:00:00Z", new DateOnly(2026, 12, 2));

        (await Handler().Handle(Query(show: ["overdue"]), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ann");
        (await Handler().Handle(Query(show: ["late"]), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ben");
        (await Handler().Handle(Query(show: ["Overdue", "late"]), default)).Value!.Rows.Select(r => r.Name)
            .Should().Equal("Ann", "Ben");
    }

    [Fact]
    public async Task Project_filter_narrows_the_tasks_and_projects_list_every_one()
    {
        var ann = Member("Ann");
        Done(ann, "2026-12-02T09:00:00Z", new DateOnly(2026, 12, 3), project: ProjectX);
        Done(ann, "2026-12-02T09:00:00Z", new DateOnly(2026, 12, 3), project: ProjectY);

        var report = (await Handler().Handle(Query(project: ProjectY), default)).Value!;

        report.Rows.Single().Completed.Should().Be(1);
        report.Projects.Select(p => p.Name).Should().Equal("Mobile", "Payroll");
    }

    [Fact]
    public async Task Department_narrows_whose_tasks_are_read_and_search_matches_name_or_number()
    {
        Member("Ann", DeptA);
        var ben = Member("Ben", DeptB);
        Member("Bea", DeptB);

        var report = (await Handler().Handle(Query(department: DeptB, search: "utben"), default)).Value!;

        _askedFor.Should().HaveCount(2).And.Contain(ben);
        report.Rows.Select(r => r.Name).Should().Equal("Ben");
        report.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public async Task Totals_add_up_rows_and_average_late_days_across_every_late_task()
    {
        var ann = Member("Ann");
        var ben = Member("Ben");
        Done(ann, "2026-12-05T09:00:00Z", new DateOnly(2026, 12, 4));  // 1 day late
        Done(ben, "2026-12-08T09:00:00Z", new DateOnly(2026, 12, 4));  // 4 days late
        Done(ben, "2026-12-09T09:00:00Z", new DateOnly(2026, 12, 8));  // 1 day late
        Done(ben, "2026-12-03T09:00:00Z", new DateOnly(2026, 12, 4));  // on time
        Open(ann, new DateOnly(2026, 12, 1));

        var totals = (await Handler().Handle(Query(), default)).Value!.Totals;

        totals.Should().Be(new TaskDeliveryReportTotals(2, 4, 1, 3, 0, 25.0m, 2.0m, 1, 1, 0));
    }

    [Fact]
    public async Task Requires_attendance_read_and_a_valid_range_and_show()
    {
        (await Handler().Handle(Query(show: ["slow"]), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetTaskDeliveryReportQuery(To, From, null, null, null), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetTaskDeliveryReportQuery(From, From.AddDays(92), null, null, null), default))
            .StatusCode.Should().Be(400);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), default)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Nobody_in_scope_returns_an_empty_report_without_reading_tasks()
    {
        var report = (await Handler().Handle(Query(), default)).Value!;

        report.Rows.Should().BeEmpty();
        _tasks.Verify(t => t.ListAssignedTasksAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Csv_export_writes_the_chosen_columns_plus_the_required_ones()
    {
        var ann = Member("Ann");
        Done(ann, "2026-12-02T09:00:00Z", new DateOnly(2026, 12, 3));

        var file = (await Handler().Handle(new ExportTaskDeliveryReportQuery(
            From, To, null, null, null, "csv", ["completed", "onTimePercent"]), default)).Value!;

        file.FileName.Should().Be("task-delivery-2026-12-01-to-2026-12-10.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Completed,On time %");
        lines[1].Should().Be("UTAnn,Ann,1,100");
    }

    [Fact]
    public async Task Xlsx_export_has_the_rows_and_a_summary()
    {
        Member("Ann");

        var file = (await Handler().Handle(new ExportTaskDeliveryReportQuery(From, To, null, null, null, null), default)).Value!;

        using var book = new XLWorkbook(new MemoryStream(file.Content));
        book.Worksheets.Select(w => w.Name).Should().Contain("Task delivery");
        book.Worksheet("Task delivery").Cell(2, 2).GetString().Should().Be("Ann");
    }

    [Fact]
    public async Task Export_rejects_unknown_columns_and_formats()
    {
        (await Handler().Handle(new ExportTaskDeliveryReportQuery(From, To, null, null, null, "pdf"), default))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportTaskDeliveryReportQuery(From, To, null, null, null, "csv", ["salary"]), default))
            .StatusCode.Should().Be(400);
    }
}
