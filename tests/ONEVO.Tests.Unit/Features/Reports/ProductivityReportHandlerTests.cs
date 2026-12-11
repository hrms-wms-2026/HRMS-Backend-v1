using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Productivity;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Monitoring.ActivityMonitoring.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class ProductivityReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    /// <summary>November 2026; "now" is 10 November, so 1..9 November count.</summary>
    private static readonly DateOnly From = new(2026, 11, 1), To = new(2026, 11, 30), Yesterday = new(2026, 11, 9);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<IActivityDailySummaryRepository> _activity = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly List<ActivityDailySummary> _summaries = [];
    private readonly List<AttendanceRecord> _records = [];

    public ProductivityReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("monitoring:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-11-10T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _identities);
        _attendance.Setup(a => a.ListRecordsForEmployeesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> _, DateOnly from, DateOnly to, CancellationToken _) =>
                _records.Where(r => r.Date >= from && r.Date <= to).ToList());
        _activity.Setup(a => a.ListForEmployeesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> _, DateOnly from, DateOnly to, CancellationToken _) =>
                _summaries.Where(s => s.Date >= from && s.Date <= to).ToList());
    }

    private ProductivityReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _attendance.Object, _activity.Object, _clock.Object);

    private Guid Member(string number, string name, Guid? department)
    {
        var id = Guid.NewGuid();
        _covered.Add(id);
        _identities[id] = new AttendanceHistoryEmployee(
            id, name, number, "Developer", department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null, null);
        _people[id] = new Employee { Id = id, TenantId = TenantId, LegalEntityId = LegalEntityId, DepartmentId = department };
        return id;
    }

    private void Day(Guid employee, int dayOfMonth, int active, int idle, decimal score = 60m, decimal coverage = 90m,
        int meeting = 0, int focus = 0, int work = 0, int personal = 0, int unknown = 0) =>
        _summaries.Add(new ActivityDailySummary
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = employee, Date = new DateOnly(2026, 11, dayOfMonth),
            TotalActiveMinutes = active, TotalIdleMinutes = idle, TotalMeetingMinutes = meeting, FocusMinutes = focus,
            ProductiveAppMinutes = work, PersonalAppMinutes = personal, UnknownAppMinutes = unknown,
            ActivityScore = score, DataCoveragePercentage = coverage, CreatedAt = DateTimeOffset.UnixEpoch,
        });

    private void Worked(Guid employee, int dayOfMonth, int minutes) =>
        _records.Add(new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = employee, Date = new DateOnly(2026, 11, dayOfMonth),
            WorkedMinutes = minutes, UpdatedAt = DateTimeOffset.UnixEpoch,
        });

    [Fact]
    public async Task Without_monitoring_read_is_forbidden()
    {
        _user.Setup(u => u.HasPermission("monitoring:read")).Returns(false);

        var result = await Handler().Handle(new GetProductivitySummaryQuery(From, To, null, null), default);

        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Rejects_reversed_and_long_ranges()
    {
        (await Handler().Handle(new GetProductivitySummaryQuery(To, From, null, null), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new GetProductivitySummaryQuery(From, From.AddDays(92), null, null), default)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Sums_days_and_weights_active_percent_by_minutes()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Day(ann, 2, active: 360, idle: 120, score: 70m, coverage: 100m, meeting: 60, focus: 150, work: 300, personal: 30, unknown: 30);
        Day(ann, 3, active: 60, idle: 60, score: 40m, coverage: 50m);
        Worked(ann, 2, 480);
        Worked(ann, 3, 240);

        var report = (await Handler().Handle(new GetProductivitySummaryQuery(From, To, null, null), default)).Value!;
        var row = report.Rows.Single();

        report.CountedTo.Should().Be(Yesterday);
        row.DaysWithData.Should().Be(2);
        row.WorkedHours.Should().Be(12m);
        row.ActiveHours.Should().Be(7m);
        row.IdleHours.Should().Be(3m);
        row.MeetingHours.Should().Be(1m);
        row.FocusHours.Should().Be(2.5m);
        row.WorkAppHours.Should().Be(5m);
        row.ActivePercent.Should().Be(70m);
        row.ActivityScore.Should().Be(55m);
        row.DataCoverage.Should().Be(75m);
        row.Department.Should().Be("Alpha");
    }

    [Fact]
    public async Task People_without_data_get_a_row_with_blank_figures()
    {
        Member("UT1", "Ann", DeptA);

        var row = (await Handler().Handle(new GetProductivitySummaryQuery(From, To, null, null), default)).Value!.Rows.Single();

        row.DaysWithData.Should().Be(0);
        row.ActiveHours.Should().BeNull();
        row.ActivePercent.Should().BeNull();
        row.WorkedHours.Should().BeNull();
    }

    [Fact]
    public async Task Today_and_later_are_not_counted()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Day(ann, 9, active: 60, idle: 0);
        Day(ann, 10, active: 600, idle: 0);
        Worked(ann, 10, 600);

        var report = (await Handler().Handle(new GetProductivitySummaryQuery(From, To, null, null), default)).Value!;
        var future = (await Handler().Handle(new GetProductivitySummaryQuery(new(2026, 11, 10), To, null, null), default)).Value!;

        report.Rows.Single().ActiveHours.Should().Be(1m);
        report.Rows.Single().WorkedHours.Should().BeNull();
        future.CountedTo.Should().BeNull();
        future.Rows.Single().DaysWithData.Should().Be(0);
    }

    [Fact]
    public async Task Filters_by_department_and_search_with_totals()
    {
        var ann = Member("UT1", "Ann", DeptA);
        var ben = Member("UT2", "Ben", DeptB);
        Member("UT3", "Cal", DeptB);
        Day(ann, 2, active: 180, idle: 60);
        Day(ben, 2, active: 60, idle: 180);

        var all = (await Handler().Handle(new GetProductivitySummaryQuery(From, To, null, null), default)).Value!;
        var beta = (await Handler().Handle(new GetProductivitySummaryQuery(From, To, DeptB, null), default)).Value!;
        var search = (await Handler().Handle(new GetProductivitySummaryQuery(From, To, null, "ut2"), default)).Value!;

        all.Rows.Select(r => r.Name).Should().Equal("Ann", "Ben", "Cal");
        all.Totals.Employees.Should().Be(3);
        all.Totals.DaysWithData.Should().Be(2);
        all.Totals.ActiveHours.Should().Be(4m);
        all.Totals.IdleHours.Should().Be(4m);
        all.Totals.ActivePercent.Should().Be(50m);
        all.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        beta.Rows.Select(r => r.Name).Should().Equal("Ben", "Cal");
        search.Rows.Should().ContainSingle().Which.Name.Should().Be("Ben");
    }

    [Fact]
    public async Task Csv_writes_only_chosen_columns_with_identity_kept()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Day(ann, 2, active: 90, idle: 30);

        var file = (await Handler().Handle(new ExportProductivitySummaryQuery(
            From, To, null, null, "csv", ["activeHours", "activePercent"]), default)).Value!;
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        file.FileName.Should().Be("productivity-2026-11-01-to-2026-11-30.csv");
        lines[0].Should().Be("Employee No,Name,Active hours,Active %");
        lines[1].Should().Be("UT1,Ann,1.5,75");
    }

    [Fact]
    public async Task Xlsx_has_a_row_per_employee()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Member("UT2", "Ben", DeptB);
        Day(ann, 2, active: 90, idle: 30);

        var file = (await Handler().Handle(new ExportProductivitySummaryQuery(From, To, null, null, null), default)).Value!;
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheet("Productivity");

        sheet.LastRowUsed()!.RowNumber().Should().Be(3);
        sheet.Row(1).Cells().Select(c => c.GetString()).Should().Contain("Days with data");
    }

    [Fact]
    public void Column_keys_match_row_properties()
    {
        var properties = typeof(ProductivityReportRow).GetProperties()
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet();

        ProductivityReportColumns.All.Select(c => c.Key).Should().OnlyContain(k => properties.Contains(k));
    }
}
