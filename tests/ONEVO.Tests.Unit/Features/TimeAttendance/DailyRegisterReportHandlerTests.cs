using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.Reports;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Team.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class DailyRegisterReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    /// <summary>Mon 2 .. Sun 8 November 2026.</summary>
    private static readonly DateOnly From = new(2026, 11, 2), To = new(2026, 11, 8);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<ITeamAttendancePeriodReader> _reader = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly List<TeamAttendanceEmployeeDays> _days = [];
    private readonly List<AttendanceRecord> _records = [];

    public DailyRegisterReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-11-10T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _identities);
        _attendance.Setup(a => a.ListRecordsForEmployeesAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _records);
        _reader.Setup(r => r.LoadAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _days);
    }

    private DailyRegisterReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _reader.Object, _attendance.Object, _clock.Object);

    /// <summary>One bucket per day from Mon 2 November; days not given are "off".</summary>
    private Guid Member(string number, string name, Guid? department, params string[] buckets)
    {
        var id = Guid.NewGuid();
        _covered.Add(id);
        _identities[id] = new AttendanceHistoryEmployee(
            id, name, number, "Developer", department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null, null);
        var map = new Dictionary<DateOnly, string>();
        for (var i = 0; i < buckets.Length; i++) map[From.AddDays(i)] = buckets[i];
        _days.Add(new TeamAttendanceEmployeeDays(id, department, map));
        return id;
    }

    private AttendanceRecord Record(Guid employee, int day, string zone = "Asia/Colombo")
    {
        var record = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = employee, Date = From.AddDays(day),
            ExpectedWorkingDay = true, ScheduledStart = new TimeOnly(9, 0), ScheduledEnd = new TimeOnly(17, 0),
            ScheduleTimezone = zone, Status = AttendanceRecord.StatusClockedOut, UpdatedAt = DateTimeOffset.UnixEpoch,
        };
        _records.Add(record);
        return record;
    }

    private static GetDailyRegisterReportQuery Query(
        Guid? department = null, string? search = null, string[]? statuses = null, bool daysOff = false, int? limit = null) =>
        new(From, To, department, search, statuses, daysOff, limit);

    [Fact]
    public async Task NoPermission_Forbidden()
    {
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task BadRangeOrUnknownStatus_BadRequest()
    {
        (await Handler().Handle(new GetDailyRegisterReportQuery(To, From, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new GetDailyRegisterReportQuery(From, From.AddDays(92), null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(statuses: ["sick"]), CancellationToken.None)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task OneRowPerWorkingDay_DaysOffLeftOutByDefault_MatchesSummaryCounts()
    {
        Member("UT1", "Ann", DeptA, "present", "late", "absent", "leave", "pending", "off", "off");

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        r.Rows.Select(x => x.Status).Should().Equal("Present", "Late", "Absent", "Time off", "Not yet recorded");
        r.Rows.Should().OnlyContain(x => x.DayType == "Working day");
        r.TotalRows.Should().Be(5);

        var withOff = (await Handler().Handle(Query(daysOff: true), CancellationToken.None)).Value!;
        withOff.Rows.Should().HaveCount(7);
        withOff.Rows[5].DayType.Should().Be("Day off");
    }

    [Fact]
    public async Task TimesAreInTheScheduleZone_WithLateAndLeftEarly()
    {
        var ann = Member("UT1", "Ann", null, "late");
        var record = Record(ann, 0);
        // Colombo is UTC+5:30: 04:00Z = 09:30 local, 10:45Z = 16:15 local.
        record.ActualStart = DateTimeOffset.Parse("2026-11-02T04:00:00Z");
        record.ActualEnd = DateTimeOffset.Parse("2026-11-02T10:45:00Z");
        record.WorkedMinutes = 405;
        record.BreakMinutes = 30;
        record.LateMinutes = 30;
        record.ExpectedWorkModeName = "Office";
        record.AttendanceSource = "desktop_agent";

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.ScheduledIn.Should().Be("09:00");
        row.ScheduledOut.Should().Be("17:00");
        row.ClockIn.Should().Be("09:30");
        row.ClockOut.Should().Be("16:15");
        row.WorkedHours.Should().Be(6.75m);
        row.BreakMinutes.Should().Be(30);
        row.LateMinutes.Should().Be(30);
        row.LeftEarlyMinutes.Should().Be(45);
        row.WorkMode.Should().Be("Office");
        row.ClockedInFrom.Should().Be("Desktop agent");
    }

    [Fact]
    public async Task AbsentDay_HasNoTimes_HolidayIsNamed()
    {
        var ann = Member("UT1", "Ann", null, "absent", "off");
        var holiday = Record(ann, 1);
        holiday.IsHoliday = true;
        holiday.HolidayName = "Deepavali";

        var r = (await Handler().Handle(Query(daysOff: true), CancellationToken.None)).Value!;

        r.Rows[0].ClockIn.Should().BeNull();
        r.Rows[0].WorkedHours.Should().BeNull();
        r.Rows[0].LeftEarlyMinutes.Should().BeNull();
        r.Rows[1].DayType.Should().Be("Holiday: Deepavali");
        r.Rows[1].Status.Should().Be("Day off");
    }

    [Fact]
    public async Task StatusDepartmentAndSearchNarrow_TotalsFollow()
    {
        var ann = Member("UT1", "Ann", DeptA, "late", "absent");
        Member("UT2", "Bob", DeptB, "absent", "present");
        Record(ann, 0).LateMinutes = 12;

        var lateAndAbsent = (await Handler().Handle(Query(statuses: ["late", "absent"]), CancellationToken.None)).Value!;
        lateAndAbsent.Rows.Should().HaveCount(3);
        lateAndAbsent.Totals.LateMinutes.Should().Be(12);
        lateAndAbsent.Totals.Employees.Should().Be(2);

        (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!
            .Rows.Should().OnlyContain(x => x.Name == "Bob");
        (await Handler().Handle(Query(search: "ut1"), CancellationToken.None)).Value!
            .Rows.Should().OnlyContain(x => x.Name == "Ann");
        (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!
            .Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public async Task PreviewLimit_CapsRows_TotalsCoverEverything()
    {
        Member("UT1", "Ann", null, "present", "present", "present");

        var r = (await Handler().Handle(Query(limit: 2), CancellationToken.None)).Value!;

        r.Rows.Should().HaveCount(2);
        r.TotalRows.Should().Be(3);
        r.Totals.Days.Should().Be(3);
    }

    [Fact]
    public async Task Export_Csv_ChosenColumns()
    {
        var ann = Member("UT1", "Ann", null, "late");
        Record(ann, 0).LateMinutes = 15;

        var file = (await Handler().Handle(
            new ExportDailyRegisterReportQuery(From, To, null, null, "csv", ["lateMinutes", "status", "date"]),
            CancellationToken.None)).Value!;

        file.FileName.Should().Be("daily-register-2026-11-02-to-2026-11-08.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Date,Status,Late (min)");
        lines[1].Should().Be("UT1,Ann,2026-11-02,Late,15");
    }

    [Fact]
    public async Task Export_Xlsx_KeepsTheStatusFilter()
    {
        Member("UT1", "Ann", null, "present", "absent");

        var file = (await Handler().Handle(
            new ExportDailyRegisterReportQuery(From, To, null, null, null, null, ["absent"]), CancellationToken.None)).Value!;

        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = workbook.Worksheet("Daily register");
        sheet.RowsUsed().Count().Should().Be(2);
        sheet.Cell(2, 4).GetDateTime().Should().Be(new DateTime(2026, 11, 3));
    }

    [Fact]
    public void ColumnKeys_MatchRowPropertyNames()
    {
        var properties = typeof(DailyRegisterReportRow).GetProperties()
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet();
        DailyRegisterReportColumns.All.Select(c => c.Key).Should().OnlyContain(k => properties.Contains(k));
    }
}
