using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.AttendanceCorrections;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using UserEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class AttendanceCorrectionsReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 14);
    private static readonly DateOnly Day = new(2026, 12, 10);
    // Asia/Kolkata is UTC+05:30, so 03:30Z is 09:00 local.
    private static readonly TimeSpan Offset = TimeSpan.FromHours(5.5);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<UserEmployees> _userEmployees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<IAttendanceCorrectionRepository> _corrections = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId, UserId = UserId, FirstName = "Hana", LastName = "Hr" };
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly List<AttendanceCorrection> _requests = [];

    public AttendanceCorrectionsReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-14T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people);
        _userEmployees.Setup(e => e.GetByUserIdsAsync(TenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyList<Guid> ids, CancellationToken _) =>
                _people.Values.Append(_actor).Where(p => ids.Contains(p.UserId)).ToList());
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _people.Keys.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people.Values.ToDictionary(p => p.Id, p => new AttendanceHistoryEmployee(
                p.Id, $"{p.FirstName} {p.LastName}", p.EmployeeNumber, null, p.DepartmentId == DeptB ? "Beta" : "Alpha", null)));
        _corrections.Setup(c => c.ListApprovalInboxAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), From, To, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _requests);
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = LegalEntityId, TenantId = TenantId, Name = "Co", Timezone = "Asia/Kolkata" });
    }

    private AttendanceCorrectionsReportHandler Handler() => new(
        _user.Object, _employees.Object, _userEmployees.Object, _authority.Object, _attendance.Object,
        _corrections.Object, _legalEntities.Object, _clock.Object);

    private static GetAttendanceCorrectionsReportQuery Query(string[]? statuses = null, Guid? department = null, string? search = null) =>
        new(From, To, department, search, statuses);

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

    private static DateTimeOffset Local(int hour, int minute = 0, int dayOffset = 0) =>
        new DateTimeOffset(Day.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute)), Offset);

    private static string Breaks(params (int Start, int End)[] spans) => JsonSerializer.Serialize(spans
        .Select(s => new AttendanceCorrectionBreak(Local(s.Start), Local(s.End), "lunch")).ToArray());

    private AttendanceCorrection Request(Employee who, string type, string status = "pending",
        bool approvalRequired = true, Guid? requestedBy = null, Guid? reviewedBy = null, string reason = "Forgot to clock")
    {
        var c = new AttendanceCorrection
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = who.Id, LegalEntityId = LegalEntityId,
            WorkDate = Day, CorrectionType = type, Status = status, ApprovalRequired = approvalRequired,
            OriginalClockInAt = Local(10), OriginalClockOutAt = Local(17), OriginalBreakJson = Breaks((12, 13)),
            Reason = reason, RequestedById = requestedBy ?? who.UserId, ReviewedById = reviewedBy,
            ReviewedAt = reviewedBy is null ? null : DateTimeOffset.Parse("2026-12-11T06:00:00Z"),
            CreatedAt = DateTimeOffset.Parse("2026-12-10T12:00:00Z"),
        };
        _requests.Add(c);
        return c;
    }

    [Fact]
    public async Task Approved_clock_in_shows_local_times_and_the_paid_time_gained()
    {
        var ann = Person("E1", "Ann");
        var c = Request(ann, "clock_in", "approved", reviewedBy: UserId);
        c.RequestedClockInAt = Local(9);

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.Type.Should().Be("Clock in");
        (row.OriginalIn, row.OriginalOut).Should().Be(("10:00", "17:00"));
        row.RequestedIn.Should().Be("09:00");
        row.RequestedOut.Should().BeNull();
        row.ApprovedIn.Should().Be("09:00");
        row.PaidMinutesChange.Should().Be(60);
        row.PaidHoursChange.Should().Be(1m);
        row.ReviewedBy.Should().Be("Hana Hr");
        row.ReviewedOn.Should().Be("2026-12-11 11:30");
        row.SubmittedOn.Should().Be("2026-12-10 17:30");
        row.AutoApproved.Should().Be("No");
        row.DaysWaiting.Should().BeNull();
    }

    [Fact]
    public async Task An_approvers_edit_wins_over_the_request()
    {
        var ann = Person("E1", "Ann");
        var c = Request(ann, "full_day", "approved", reviewedBy: UserId);
        c.RequestedClockInAt = Local(8);
        c.RequestedClockOutAt = Local(18);
        c.ApprovedClockInAt = Local(9);

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        (row.RequestedIn, row.RequestedOut).Should().Be(("08:00", "18:00"));
        (row.ApprovedIn, row.ApprovedOut).Should().Be(("09:00", "18:00"));
        row.PaidMinutesChange.Should().Be(120);
    }

    [Fact]
    public async Task Break_corrections_show_break_minutes_and_shorter_breaks_add_paid_time()
    {
        var ann = Person("E1", "Ann");
        var c = Request(ann, "break", "approved", approvalRequired: false);
        c.ReviewedById = ann.UserId;
        c.RequestedBreakJson = JsonSerializer.Serialize(new[]
        {
            new AttendanceCorrectionBreak(Local(12), Local(12, 30), "lunch"),
        });

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        (row.OriginalBreakMinutes, row.RequestedBreakMinutes, row.ApprovedBreakMinutes).Should().Be((60, 30, 30));
        row.RequestedIn.Should().BeNull();
        row.PaidMinutesChange.Should().Be(30);
        row.AutoApproved.Should().Be("Yes");
        row.ReviewedBy.Should().BeNull();
    }

    [Fact]
    public async Task Pending_and_rejected_requests_have_no_paid_change_and_pending_counts_days_waiting()
    {
        var ann = Person("E1", "Ann");
        Request(ann, "clock_out").RequestedClockOutAt = Local(1, 0, dayOffset: 1);
        Request(ann, "clock_out", "rejected", reviewedBy: UserId).RequestedClockOutAt = Local(19);

        var rows = (await Handler().Handle(Query(), default)).Value!.Rows;

        var pending = rows.Single(r => r.StatusKey == "pending");
        pending.RequestedOut.Should().Be("01:00 (+1d)");
        pending.PaidMinutesChange.Should().BeNull();
        pending.ApprovedOut.Should().BeNull();
        pending.DaysWaiting.Should().Be(4);
        rows.Single(r => r.StatusKey == "rejected").PaidMinutesChange.Should().BeNull();
    }

    [Fact]
    public async Task Status_chips_match_any_and_on_behalf_narrows_them()
    {
        var ann = Person("E1", "Ann");
        Request(ann, "clock_in", reason: "own pending");
        Request(ann, "clock_in", requestedBy: UserId, reason: "manager pending");
        Request(ann, "clock_in", "approved", requestedBy: UserId, reviewedBy: UserId, reason: "manager approved");
        Request(ann, "clock_in", "rejected", requestedBy: UserId, reviewedBy: UserId, reason: "manager rejected");
        Request(ann, "clock_in", "cancelled", reason: "own cancelled");

        async Task<string[]> Reasons(params string[] statuses) =>
            (await Handler().Handle(Query(statuses), default)).Value!.Rows.Select(r => r.Reason).ToArray();

        (await Reasons("pending", "approved")).Should().BeEquivalentTo("own pending", "manager pending", "manager approved");
        (await Reasons("pending", "approved", "on_behalf")).Should().BeEquivalentTo("manager pending", "manager approved");
        (await Reasons("on_behalf")).Should().BeEquivalentTo("manager pending", "manager approved", "manager rejected");
        (await Reasons()).Should().HaveCount(5);
        (await Reasons("Cancelled")).Should().Equal("own cancelled");
    }

    [Fact]
    public async Task On_behalf_names_who_asked()
    {
        var ann = Person("E1", "Ann");
        Request(ann, "clock_in", requestedBy: UserId);

        var row = (await Handler().Handle(Query(), default)).Value!.Rows.Single();

        row.OnBehalf.Should().Be("Yes");
        row.RequestedBy.Should().Be("Hana Hr");
    }

    [Fact]
    public async Task Department_and_search_narrow_rows_and_totals_sum_approved_paid_time_only()
    {
        var ann = Person("E1", "Ann");
        var ben = Person("E2", "Ben", DeptB);
        Request(ann, "clock_in", "approved", reviewedBy: UserId).RequestedClockInAt = Local(9);
        Request(ann, "clock_in").RequestedClockInAt = Local(8);
        Request(ben, "clock_out", reason: "Laptop died").RequestedClockOutAt = Local(18);

        var all = (await Handler().Handle(Query(), default)).Value!;
        all.Totals.Should().Be(new AttendanceCorrectionsReportTotals(3, 2, 2, 1, 0, 0, 60, 1m));
        all.Timezone.Should().Be("Asia/Kolkata");
        all.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");

        (await Handler().Handle(Query(department: DeptB), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ben Test");
        (await Handler().Handle(Query(search: "laptop"), default)).Value!.Rows.Select(r => r.Name).Should().Equal("Ben Test");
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
    public async Task Refuses_without_attendance_read_bad_ranges_and_unknown_statuses()
    {
        (await Handler().Handle(Query(["late"]), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetAttendanceCorrectionsReportQuery(To, From, null, null), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetAttendanceCorrectionsReportQuery(From, From.AddDays(92), null, null), default))
            .StatusCode.Should().Be(400);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), default)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Nobody_in_scope_returns_an_empty_report_without_reading_corrections()
    {
        var report = (await Handler().Handle(Query(), default)).Value!;

        report.Rows.Should().BeEmpty();
        _corrections.Verify(c => c.ListApprovalInboxAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
            It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Preview_limit_caps_rows_but_not_totals()
    {
        var ann = Person("E1", "Ann");
        for (var i = 0; i < 3; i++)
            Request(ann, "clock_in");

        var report = (await Handler().Handle(new GetAttendanceCorrectionsReportQuery(From, To, null, null, null, 2), default)).Value!;

        report.Rows.Should().HaveCount(2);
        report.TotalCount.Should().Be(3);
        report.Totals.Requests.Should().Be(3);
    }

    [Fact]
    public async Task Csv_export_writes_the_chosen_columns_and_neutralises_formulas()
    {
        var ann = Person("E1", "Ann");
        Request(ann, "clock_in", reason: "=HYPERLINK(\"x\")").RequestedClockInAt = Local(9);

        var file = (await Handler().Handle(
            new ExportAttendanceCorrectionsReportQuery(From, To, null, null, "csv", ["requestedIn", "reason"]), default)).Value!;

        file.FileName.Should().Be("attendance-corrections-2026-12-01-to-2026-12-14.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Asked in,Reason");
        lines[1].Should().StartWith("E1,Ann Test,09:00,");
        lines[1].Should().NotContain(",=HYPERLINK");
    }

    [Fact]
    public async Task Xlsx_export_has_the_rows_and_a_summary()
    {
        var ann = Person("E1", "Ann");
        Request(ann, "clock_in");

        var file = (await Handler().Handle(new ExportAttendanceCorrectionsReportQuery(From, To, null, null, null), default)).Value!;

        using var book = new XLWorkbook(new MemoryStream(file.Content));
        book.Worksheet("Attendance corrections").Cell(2, 2).GetString().Should().Be("Ann Test");
        book.Worksheet("About").Column(2).CellsUsed().Select(c => c.GetString()).Should().Contain("Local time in Asia/Kolkata");
    }

    [Fact]
    public async Task Export_rejects_unknown_columns_and_formats()
    {
        (await Handler().Handle(new ExportAttendanceCorrectionsReportQuery(From, To, null, null, "pdf"), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportAttendanceCorrectionsReportQuery(From, To, null, null, "csv", ["salary"]), default))
            .StatusCode.Should().Be(400);
    }
}
