using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.Reports;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Team.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class OvertimeReportHandlerTests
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
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IEmployeeWorkScheduleProvider> _schedules = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly LegalEntity _legalEntity = new() { Id = LegalEntityId, TenantId = TenantId, BreakDurationMinutes = 60 };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly List<TeamAttendanceEmployeeDays> _days = [];
    private readonly List<AttendanceRecord> _records = [];

    public OvertimeReportHandlerTests()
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
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_legalEntity);
        _schedules.Setup(s => s.LoadAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EmployeeWorkScheduleLookup.Empty);
    }

    private OvertimeReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _reader.Object, _attendance.Object,
        _legalEntities.Object, _schedules.Object, _clock.Object);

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

    /// <summary>A closed 09:00-18:00 day (8h required after the 60-minute break) with the given worked minutes.</summary>
    private AttendanceRecord Worked(Guid employee, int day, int workedMinutes, bool workingDay = true)
    {
        var date = From.AddDays(day);
        var record = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = employee, Date = date,
            ExpectedWorkingDay = workingDay,
            ScheduledStart = workingDay ? new TimeOnly(9, 0) : null,
            ScheduledEnd = workingDay ? new TimeOnly(18, 0) : null,
            RequiredWorkMinutes = workingDay ? 480 : null,
            ActualStart = new DateTimeOffset(date.ToDateTime(new TimeOnly(4, 0)), TimeSpan.Zero),
            ActualEnd = new DateTimeOffset(date.ToDateTime(new TimeOnly(13, 0)), TimeSpan.Zero),
            WorkedMinutes = workedMinutes,
            Status = AttendanceRecord.StatusClockedOut,
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };
        _records.Add(record);
        return record;
    }

    private static GetOvertimeReportQuery Query(Guid? department = null, string? search = null, string[]? hours = null) =>
        new(From, To, department, search, hours);

    [Fact]
    public async Task NoPermission_Forbidden()
    {
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task BadRangeOrUnknownHoursFilter_BadRequest()
    {
        (await Handler().Handle(new GetOvertimeReportQuery(To, From, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new GetOvertimeReportQuery(From, From.AddDays(92), null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(hours: ["late"]), CancellationToken.None)).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task EachDayIsMeasuredOnItsOwn_OvertimeDoesNotCancelShortHours()
    {
        var ann = Member("UT1", "Ann", DeptA, "present", "late");
        Worked(ann, 0, 600); // 2h over
        Worked(ann, 1, 360); // 2h short

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.RequiredHours.Should().Be(16m);
        row.WorkedHours.Should().Be(16m);
        row.OvertimeHours.Should().Be(2m);
        row.ShortHours.Should().Be(2m);
        row.NetHours.Should().Be(0m);
        row.OvertimeDays.Should().Be(1);
        row.ShortDays.Should().Be(1);
        row.Department.Should().Be("Alpha");
    }

    [Fact]
    public async Task RequiredTimeLeavesOutTheBreak_EvenOnRecordsThatStoredTheFullShift()
    {
        var ann = Member("UT1", "Ann", null, "present");
        Worked(ann, 0, 480).RequiredWorkMinutes = 540; // written before the break rule: 09:00-18:00 = 9h

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.RequiredHours.Should().Be(8m);
        row.ShortHours.Should().Be(0m);
        row.OvertimeHours.Should().Be(0m);
    }

    [Fact]
    public async Task WorkOnDaysOffAndHolidays_IsAllOvertime()
    {
        var ann = Member("UT1", "Ann", null, "present", "off", "off", "off", "off", "off");
        Worked(ann, 0, 480).IsHoliday = true; // worked a holiday
        Worked(ann, 5, 150, workingDay: false); // Saturday

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.RequiredHours.Should().Be(0m);
        row.OvertimeHours.Should().Be(10.5m);
        row.DaysOffWorkedHours.Should().Be(10.5m);
        row.OvertimeDays.Should().Be(2);
        row.NetHours.Should().Be(10.5m);
    }

    [Fact]
    public async Task AbsentLeavePendingAndOpenDays_AreCountedNotMeasured()
    {
        var ann = Member("UT1", "Ann", null, "absent", "leave", "pending", "present", "present");
        var open = Worked(ann, 3, 0);
        open.ActualEnd = null;
        open.Status = AttendanceRecord.StatusActive;
        Worked(ann, 4, 300).Status = AttendanceRecord.StatusMissingClockOut;

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.AbsentDays.Should().Be(1);
        row.LeaveDays.Should().Be(1);
        row.MissingClockOutDays.Should().Be(2);
        row.RequiredHours.Should().Be(0m);
        row.ShortHours.Should().Be(0m);
        row.WorkedHours.Should().Be(0m);
    }

    [Fact]
    public async Task HoursFilter_KeepsPeopleWithOvertimeOrShortHours()
    {
        var over = Member("UT1", "Over", null, "present");
        var under = Member("UT2", "Under", null, "present");
        var exact = Member("UT3", "Exact", null, "present");
        Worked(over, 0, 540);
        Worked(under, 0, 420);
        Worked(exact, 0, 480);

        (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Should().HaveCount(3);
        (await Handler().Handle(Query(hours: ["overtime"]), CancellationToken.None)).Value!.Rows
            .Select(r => r.Name).Should().Equal("Over");
        (await Handler().Handle(Query(hours: ["short"]), CancellationToken.None)).Value!.Rows
            .Select(r => r.Name).Should().Equal("Under");
        (await Handler().Handle(Query(hours: ["overtime", "short"]), CancellationToken.None)).Value!.Rows
            .Select(r => r.Name).Should().Equal("Over", "Under");
    }

    [Fact]
    public async Task DepartmentAndSearch_NarrowRows_TotalsMatchRows()
    {
        var ann = Member("UT1", "Ann", DeptA, "present");
        var bob = Member("UT2", "Bob", DeptB, "present");
        Worked(ann, 0, 540);
        Worked(bob, 0, 420);

        var all = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        all.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        all.Totals.Employees.Should().Be(2);
        all.Totals.OvertimeHours.Should().Be(1m);
        all.Totals.ShortHours.Should().Be(1m);

        (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!.Rows
            .Select(r => r.Name).Should().Equal("Bob");
        (await Handler().Handle(Query(search: "ut1"), CancellationToken.None)).Value!.Rows
            .Select(r => r.Name).Should().Equal("Ann");
    }

    [Fact]
    public async Task NobodyVisible_EmptyReport()
    {
        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        r.Rows.Should().BeEmpty();
        r.Totals.Employees.Should().Be(0);
    }

    [Fact]
    public async Task Export_Csv_ChosenColumnsKeepIdentity()
    {
        var ann = Member("UT1", "Ann", null, "present");
        Worked(ann, 0, 540);

        var file = (await Handler().Handle(
            new ExportOvertimeReportQuery(From, To, null, null, "csv", ["overtimeHours"]), CancellationToken.None)).Value!;

        file.FileName.Should().Be("overtime-2026-11-02-to-2026-11-08.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Overtime hours");
        lines[1].Should().Be("UT1,Ann,1");
    }

    [Fact]
    public async Task Export_XlsxAndBadInput()
    {
        var ann = Member("UT1", "Ann", null, "present");
        Worked(ann, 0, 540);

        var xlsx = (await Handler().Handle(
            new ExportOvertimeReportQuery(From, To, null, null, null), CancellationToken.None)).Value!;
        using var book = new XLWorkbook(new MemoryStream(xlsx.Content));
        book.Worksheets.Select(w => w.Name).Should().Contain("Overtime");

        (await Handler().Handle(new ExportOvertimeReportQuery(From, To, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportOvertimeReportQuery(From, To, null, null, "csv", ["salary"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }
}
