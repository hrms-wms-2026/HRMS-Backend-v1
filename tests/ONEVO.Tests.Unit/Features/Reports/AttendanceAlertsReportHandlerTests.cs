using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.AttendanceAlerts;
using ONEVO.Application.Features.TimeAttendance.Alerts;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class AttendanceAlertsReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 14);
    private static readonly DateOnly Day = new(2026, 12, 10);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<IAttendanceAlertReportReadRepository> _alerts = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId, UserId = UserId };
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly List<AttendanceAlertReportItem> _items = [];

    public AttendanceAlertsReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-14T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _people.Keys.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people.Values.ToDictionary(p => p.Id, p => new AttendanceHistoryEmployee(
                p.Id, $"{p.FirstName} Test", p.EmployeeNumber, null, p.DepartmentId == DeptB ? "Beta" : "Alpha", null)));
        _alerts.Setup(a => a.ListAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _items);
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = LegalEntityId, TenantId = TenantId, Name = "Co", Timezone = "Asia/Kolkata" });
    }

    private AttendanceAlertsReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _attendance.Object, _alerts.Object,
        _legalEntities.Object, _clock.Object);

    private static GetAttendanceAlertsReportQuery Query(string[]? states = null, Guid? department = null, string? search = null) =>
        new(From, To, department, search, states);

    private Employee Person(string number, string first, Guid? department = null)
    {
        var person = new Employee
        {
            Id = Guid.NewGuid(), TenantId = TenantId, UserId = Guid.NewGuid(), EmployeeNumber = number,
            FirstName = first, LastName = "Test", DepartmentId = department ?? DeptA, LegalEntityId = LegalEntityId,
        };
        _people[person.Id] = person;
        return person;
    }

    private void Alert(Employee who, string signal = "late_clock_ins", string status = "open", string? outcome = null,
        decimal? hours = null, string? deduction = null, string? details = null, string? note = null)
    {
        var resolved = status == "resolved";
        _items.Add(new AttendanceAlertReportItem(
            Guid.NewGuid(), who.Id, Day, signal, "warning", status, outcome, note, details,
            DateTimeOffset.Parse("2026-12-10T20:00:00Z"),
            resolved ? "Hana Hr" : null,
            resolved ? DateTimeOffset.Parse("2026-12-11T06:00:00Z") : null,
            hours, deduction, hours is null ? null : "Annual leave"));
    }

    [Fact]
    public async Task Open_alert_shows_issue_detail_raised_time_and_days_open()
    {
        var ann = Person("E1", "Ann");
        Alert(ann, "off_schedule_work", details: "{\"title\":\"Client call\"}");

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.Issue.Should().Be("Worked off schedule");
        row.Detail.Should().Be("Client call");
        row.State.Should().Be("Open");
        row.DetectedOn.Should().Be("2026-12-11 01:30");
        row.DaysOpen.Should().Be(4);
        row.ResolvedBy.Should().BeNull();
        row.DeductedHours.Should().BeNull();
    }

    [Fact]
    public async Task Resolved_alert_shows_outcome_reviewer_and_charged_leave()
    {
        var ann = Person("E1", "Ann");
        Alert(ann, status: "resolved", outcome: "confirmed", hours: 0.5m, deduction: "charged", note: "Third time");

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.State.Should().Be("Confirmed");
        row.ResolvedBy.Should().Be("Hana Hr");
        row.ResolvedOn.Should().Be("2026-12-11 11:30");
        row.Note.Should().Be("Third time");
        (row.DeductedHours, row.DeductionStatus, row.LeaveType).Should().Be((0.5m, "Charged", "Annual leave"));
        row.DaysOpen.Should().BeNull();
    }

    [Fact]
    public async Task A_resolved_alert_without_an_outcome_counts_as_confirmed()
    {
        var ann = Person("E1", "Ann");
        Alert(ann, status: "resolved");

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.StateKey.Should().Be("confirmed");
    }

    [Fact]
    public async Task Refunded_deductions_show_but_do_not_count_as_deducted_hours()
    {
        var ann = Person("E1", "Ann");
        Alert(ann, status: "resolved", outcome: "excused", hours: 1m, deduction: "refunded");
        Alert(ann, hours: 0.25m, deduction: "pending");

        var report = (await Handler().Handle(Query(), default)).Value!;

        var excused = report.Rows.Single(r => r.StateKey == "excused");
        excused.DeductedHours.Should().BeNull();
        excused.DeductionStatus.Should().Be("Refunded");
        report.Totals.DeductedHours.Should().Be(0.25m);
    }

    [Fact]
    public async Task State_chips_match_any_and_with_deduction_narrows_them()
    {
        var ann = Person("E1", "Ann");
        Alert(ann, note: "open plain");
        Alert(ann, hours: 0.5m, deduction: "pending", note: "open charged");
        Alert(ann, status: "resolved", outcome: "excused", note: "excused");
        Alert(ann, status: "resolved", outcome: "confirmed", hours: 1m, deduction: "charged", note: "confirmed charged");
        Alert(ann, status: "resolved", outcome: "converted_to_leave", note: "converted");

        async Task<string?[]> Notes(params string[] states) =>
            (await Handler().Handle(Query(states), default)).Value!.Rows.Select(r => r.Note).ToArray();

        (await Notes("open")).Should().BeEquivalentTo("open plain", "open charged");
        (await Notes("open", "with_deduction")).Should().Equal("open charged");
        (await Notes("with_deduction")).Should().BeEquivalentTo("open charged", "confirmed charged");
        (await Notes("Converted_to_leave", "excused")).Should().BeEquivalentTo("excused", "converted");
        (await Notes()).Should().HaveCount(5);
    }

    [Fact]
    public async Task Department_and_search_narrow_rows_and_totals_count_states()
    {
        var ann = Person("E1", "Ann");
        var ben = Person("E2", "Ben", DeptB);
        Alert(ann);
        Alert(ann, status: "resolved", outcome: "excused");
        Alert(ben, "missing_clock_outs", hours: 2m, deduction: "charged");

        var all = (await Handler().Handle(Query(), default)).Value!;
        all.Totals.Should().Be(new AttendanceAlertsReportTotals(3, 2, 2, 1, 0, 0, 2m));
        all.Timezone.Should().Be("Asia/Kolkata");
        all.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");

        (await Handler().Handle(Query(department: DeptB), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ben Test");
        (await Handler().Handle(Query(search: "clock-out"), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ben Test");
    }

    [Fact]
    public async Task Uses_the_timesheet_scope()
    {
        Person("E1", "Ann");
        await Handler().Handle(Query(), default);

        _authority.Verify(a => a.ResolveVisibilityAsync(
            It.Is<EmployeeAuthorityVisibilityRequest>(r =>
                r.RequiredPermission == "attendance:read"
                && r.IncludeSelf
                && r.Purpose == EmployeeAuthorityPurpose.TimeTrackingRead),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Refuses_without_attendance_read_bad_ranges_and_unknown_states()
    {
        (await Handler().Handle(Query(["late"]), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetAttendanceAlertsReportQuery(To, From, null, null), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetAttendanceAlertsReportQuery(From, From.AddDays(92), null, null), default))
            .StatusCode.Should().Be(400);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), default)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Nobody_in_scope_returns_an_empty_report_without_reading_alerts()
    {
        var report = (await Handler().Handle(Query(), default)).Value!;

        report.Rows.Should().BeEmpty();
        _alerts.Verify(a => a.ListAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(),
            It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Preview_limit_caps_rows_but_not_totals()
    {
        var ann = Person("E1", "Ann");
        for (var i = 0; i < 3; i++)
            Alert(ann);

        var report = (await Handler().Handle(new GetAttendanceAlertsReportQuery(From, To, null, null, null, 2), default)).Value!;

        report.Rows.Should().HaveCount(2);
        report.TotalCount.Should().Be(3);
        report.Totals.Alerts.Should().Be(3);
    }

    [Fact]
    public async Task Csv_export_writes_the_chosen_columns()
    {
        var ann = Person("E1", "Ann");
        Alert(ann, status: "resolved", outcome: "confirmed", hours: 0.5m, deduction: "charged");

        var file = (await Handler().Handle(
            new ExportAttendanceAlertsReportQuery(From, To, null, null, "csv", ["issue", "deductedHours"]), default)).Value!;

        file.FileName.Should().Be("attendance-alerts-2026-12-01-to-2026-12-14.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Issue,Time off deducted (h)");
        lines[1].Should().Be("E1,Ann Test,Late clock-in,0.5");
    }

    [Fact]
    public async Task Xlsx_export_has_the_rows_and_a_summary()
    {
        var ann = Person("E1", "Ann");
        Alert(ann);

        var file = (await Handler().Handle(new ExportAttendanceAlertsReportQuery(From, To, null, null, null), default)).Value!;

        using var book = new XLWorkbook(new MemoryStream(file.Content));
        book.Worksheet("Attendance alerts").Cell(2, 2).GetString().Should().Be("Ann Test");
        book.Worksheet("About").Column(2).CellsUsed().Select(c => c.GetString()).Should().Contain("Local time in Asia/Kolkata");
    }

    [Fact]
    public async Task Export_rejects_unknown_columns_and_formats()
    {
        (await Handler().Handle(new ExportAttendanceAlertsReportQuery(From, To, null, null, "pdf"), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportAttendanceAlertsReportQuery(From, To, null, null, "csv", ["salary"]), default))
            .StatusCode.Should().Be(400);
    }
}
