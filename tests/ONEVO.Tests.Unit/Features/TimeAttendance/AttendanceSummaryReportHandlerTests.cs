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

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class AttendanceSummaryReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 11, 2), To = new(2026, 11, 6);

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
    private EmployeeAuthorityVisibilityRequest? _visibilityRequest;

    public AttendanceSummaryReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-11-10T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .Callback<EmployeeAuthorityVisibilityRequest, CancellationToken>((r, _) => _visibilityRequest = r)
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _identities);
        _reader.Setup(r => r.LoadAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _days);
    }

    private AttendanceSummaryReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _reader.Object, _attendance.Object, _clock.Object);

    /// <summary>Mon 2 .. Fri 6 November, one bucket per day in order.</summary>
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

    private static GetAttendanceSummaryReportQuery Query(Guid? department = null, string? search = null) =>
        new(From, To, department, search);

    [Fact]
    public async Task NoPermission_Forbidden()
    {
        _user.Setup(u => u.HasPermission("attendance:read")).Returns(false);
        var result = await Handler().Handle(Query(), CancellationToken.None);
        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task EndBeforeStart_BadRequest()
    {
        var result = await Handler().Handle(new GetAttendanceSummaryReportQuery(To, From, null, null), CancellationToken.None);
        result.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task RangeOverLimit_BadRequest()
    {
        var result = await Handler().Handle(
            new GetAttendanceSummaryReportQuery(From, From.AddDays(AttendanceSummaryReportHandler.MaxRangeDays), null, null),
            CancellationToken.None);
        result.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task CountsDaysPerEmployee_LateIsPresent_OffIsNotWorking()
    {
        Member("UT010020", "Suntharalingam", null, "present", "late", "absent", "leave", "off");

        var r = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        var row = r.Rows.Single();
        row.EmployeeNumber.Should().Be("UT010020");
        row.WorkingDays.Should().Be(4);
        row.PresentDays.Should().Be(2);
        row.LateDays.Should().Be(1);
        row.AbsentDays.Should().Be(1);
        row.LeaveDays.Should().Be(1);
        row.AttendanceRate.Should().Be(66.7m);
    }

    [Fact]
    public async Task IncludesTheViewerThemself()
    {
        await Handler().Handle(Query(), CancellationToken.None);
        _visibilityRequest!.IncludeSelf.Should().BeTrue();
        _visibilityRequest.Purpose.Should().Be(EmployeeAuthorityPurpose.TimeTrackingRead);
    }

    [Fact]
    public async Task DepartmentAndSearchNarrow_DepartmentsListStaysWhole_SortedByNumber()
    {
        Member("UT2", "Bob", DeptA, "present");
        Member("UT1", "Ann", DeptA, "present");
        Member("UT3", "Cat", DeptB, "absent");

        var byDept = (await Handler().Handle(Query(DeptA), CancellationToken.None)).Value!;
        byDept.Rows.Select(x => x.EmployeeNumber).Should().Equal("UT1", "UT2");
        byDept.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        byDept.Totals.Employees.Should().Be(2);

        var bySearch = (await Handler().Handle(Query(search: "ut3"), CancellationToken.None)).Value!;
        bySearch.Rows.Single().Name.Should().Be("Cat");
    }

    [Fact]
    public async Task Export_Csv_HasHeaderRowsAndEscapesFormulas()
    {
        Member("UT1", "=HYPERLINK(\"x\")", null, "present");

        var file = (await Handler().Handle(
            new ExportAttendanceSummaryReportQuery(From, To, null, null, "csv"), CancellationToken.None)).Value!;

        file.ContentType.Should().Be("text/csv");
        file.FileName.Should().Be("attendance-summary-2026-11-02-to-2026-11-06.csv");
        var text = Encoding.UTF8.GetString(file.Content).TrimStart('﻿');
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().StartWith("Employee No,Name,Department");
        lines[1].Should().StartWith("UT1,\"'=HYPERLINK(\"\"x\"\")\",");
    }

    [Fact]
    public async Task Export_Xlsx_DefaultFormat_WritesNumbers()
    {
        Member("UT1", "Ann", null, "present", "absent");

        var file = (await Handler().Handle(
            new ExportAttendanceSummaryReportQuery(From, To, null, null, null), CancellationToken.None)).Value!;

        file.FileName.Should().EndWith(".xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = workbook.Worksheet("Attendance summary");
        sheet.Cell(1, 1).GetString().Should().Be("Employee No");
        sheet.Cell(2, 1).GetString().Should().Be("UT1");
        sheet.Cell(2, 5).GetValue<int>().Should().Be(2);
        sheet.Cell(2, 6).GetValue<int>().Should().Be(1);
        sheet.Cell(2, 8).GetValue<int>().Should().Be(1);
    }

    [Fact]
    public async Task Export_ChosenColumns_KeepsIdentityAndCanonicalOrder()
    {
        Member("UT1", "Ann", DeptA, "present", "absent");

        var file = (await Handler().Handle(
            new ExportAttendanceSummaryReportQuery(From, To, null, null, "csv", ["absentDays", "workingDays"]),
            CancellationToken.None)).Value!;

        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("Employee No,Name,Total working days,Absent days");
        lines[1].Should().Be("UT1,Ann,2,1");
    }

    [Fact]
    public async Task Export_ChosenColumns_Xlsx_WritesOnlyThose()
    {
        Member("UT1", "Ann", DeptA, "present");

        var file = (await Handler().Handle(
            new ExportAttendanceSummaryReportQuery(From, To, null, null, "xlsx", ["department"]),
            CancellationToken.None)).Value!;

        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = workbook.Worksheet("Attendance summary");
        sheet.Row(1).CellsUsed().Select(c => c.GetString()).Should().Equal("Employee No", "Name", "Department");
        sheet.Cell(2, 3).GetString().Should().Be("Alpha");
    }

    [Fact]
    public async Task Export_UnknownColumn_BadRequest()
    {
        var result = await Handler().Handle(
            new ExportAttendanceSummaryReportQuery(From, To, null, null, "csv", ["salary"]), CancellationToken.None);
        result.StatusCode.Should().Be(400);
    }

    [Fact]
    public void ColumnKeys_MatchRowPropertyNames()
    {
        var properties = typeof(AttendanceSummaryReportRow).GetProperties()
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet();
        AttendanceSummaryReportFileBuilder.Columns.Select(c => c.Key).Should().OnlyContain(k => properties.Contains(k));
    }

    [Fact]
    public async Task Export_UnknownFormat_BadRequest()
    {
        var result = await Handler().Handle(
            new ExportAttendanceSummaryReportQuery(From, To, null, null, "pdf"), CancellationToken.None);
        result.StatusCode.Should().Be(400);
    }
}
