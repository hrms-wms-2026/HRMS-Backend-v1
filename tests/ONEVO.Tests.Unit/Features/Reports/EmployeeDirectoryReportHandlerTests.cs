using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Reports.EmployeeDirectory;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class EmployeeDirectoryReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 11);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _inScope = [];
    private readonly List<EmployeeListItemResponse> _listed = [];
    private readonly Dictionary<Guid, Employee> _records = [];
    private EmployeeListFilter? _lastFilter;
    private int PageCap { get; set; } = int.MaxValue;

    public EmployeeDirectoryReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-11T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, true, _inScope.ToList()));
        _employees.Setup(e => e.ListVisibleAsync(
                TenantId, It.IsAny<EmployeeVisibilityScope>(), It.IsAny<EmployeeListFilter>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<CancellationToken>(), It.IsAny<EmployeeListAttendanceOptions?>()))
            .ReturnsAsync((Guid _, EmployeeVisibilityScope _, EmployeeListFilter filter, int page, int size, CancellationToken _,
                EmployeeListAttendanceOptions? _) =>
            {
                _lastFilter = filter;
                size = Math.Min(size, PageCap);
                var matching = _listed.Where(e => filter.RestrictToEmployeeIds!.Contains(e.Id)).ToList();
                return ((IReadOnlyList<EmployeeListItemResponse>)matching.Skip((page - 1) * size).Take(size).ToList(), matching.Count);
            });
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _records.Where(r => ids.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value));
    }

    private EmployeeDirectoryReportHandler Handler() => new(_user.Object, _employees.Object, _authority.Object, _clock.Object);

    private EmployeeListItemResponse Person(
        string number, string name, DateOnly hired, Guid? department = null, bool inScope = true, string status = "active")
    {
        var dept = department ?? DeptA;
        var item = new EmployeeListItemResponse(
            Guid.NewGuid(), number, name, $"{number.ToLowerInvariant()}@example.test", dept, dept == DeptB ? "Beta" : "Alpha",
            Guid.NewGuid(), "Developer", LegalEntityId, "Acme Ltd", "Full-Time", status, Guid.NewGuid(), "Mia Manager",
            WorkModeLabel: "Hybrid");
        _listed.Add(item);
        _records[item.Id] = new Employee { Id = item.Id, TenantId = TenantId, HireDate = hired };
        if (inScope)
            _inScope.Add(item.Id);
        return item;
    }

    [Fact]
    public async Task Lists_only_people_in_the_viewers_employees_list_scope()
    {
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));
        Person("E2", "Ben Hidden", new DateOnly(2024, 1, 1), inScope: false);

        var result = await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Rows.Select(r => r.Name).Should().Equal("Ann Able");
        _authority.Verify(a => a.ResolveVisibilityAsync(
            It.Is<EmployeeAuthorityVisibilityRequest>(r =>
                r.RequiredPermission == EmployeeAuthorityVisibilityRequest.RelationshipOnly
                && r.IncludeSelf
                && r.LegalEntityId == LegalEntityId
                && r.Purpose == EmployeeAuthorityPurpose.EmployeeListRead),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Fills_the_row_from_the_employees_list_with_hire_date_and_tenure()
    {
        var ann = Person("E1", "Ann Able", new DateOnly(2024, 12, 11), status: "on_leave");

        var row = (await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default)).Value!.Rows.Single();

        row.Should().BeEquivalentTo(new EmployeeDirectoryReportRow(
            ann.Id, "E1", "Ann Able", "Alpha", "Developer", "Mia Manager", "Full-Time", "Acme Ltd", "Hybrid",
            "e1@example.test", "On time off", new DateOnly(2024, 12, 11), 2.0m));
    }

    [Fact]
    public async Task Nobody_in_scope_returns_an_empty_report_without_reading_employees()
    {
        var result = await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Rows.Should().BeEmpty();
        _employees.Verify(e => e.ListVisibleAsync(
            It.IsAny<Guid>(), It.IsAny<EmployeeVisibilityScope>(), It.IsAny<EmployeeListFilter>(), It.IsAny<int>(),
            It.IsAny<int>(), It.IsAny<CancellationToken>(), It.IsAny<EmployeeListAttendanceOptions?>()), Times.Never);
    }

    [Fact]
    public async Task No_employee_record_for_the_viewer_returns_an_empty_report()
    {
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));

        var result = await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task Department_and_search_narrow_rows_but_departments_list_every_visible_one()
    {
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));
        Person("E2", "Bea Beta", new DateOnly(2024, 1, 1), DeptB);
        Person("E3", "Cal Beta", new DateOnly(2024, 1, 1), DeptB);

        var report = (await Handler().Handle(new GetEmployeeDirectoryReportQuery(DeptB, "cal"), default)).Value!;

        report.Rows.Select(r => r.EmployeeNumber).Should().Equal("E3");
        report.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public async Task Search_matches_employee_number_and_email()
    {
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));
        Person("X9", "Ben Bold", new DateOnly(2024, 1, 1));

        (await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, "x9@"), default)).Value!.Rows
            .Select(r => r.Name).Should().Equal("Ben Bold");
    }

    [Fact]
    public async Task Employment_type_chips_go_to_the_list_query_as_codes()
    {
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));

        await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null, ["Contract", " intern "]), default);

        _lastFilter!.EmploymentTypeCodes.Should().BeEquivalentTo("contract", "intern");
        _lastFilter.LegalEntityId.Should().Be(LegalEntityId);
    }

    [Fact]
    public async Task Unknown_employment_type_is_rejected()
    {
        var result = await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null, ["freelance"]), default);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Totals_count_people_departments_and_joiners_in_the_last_90_days()
    {
        Person("E1", "Ann Able", Today.AddDays(-10));
        Person("E2", "Bea Beta", Today.AddDays(-89), DeptB);
        Person("E3", "Cal Old", Today.AddDays(-90));
        Person("E4", "Dee Future", Today.AddDays(5));

        var report = (await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default)).Value!;

        report.Totals.Should().Be(new EmployeeDirectoryReportTotals(4, 2, 2));
        report.Rows.Single(r => r.Name == "Dee Future").TenureYears.Should().BeNull();
        report.AsOf.Should().Be(Today);
    }

    [Fact]
    public async Task Reads_every_page_of_a_large_scope()
    {
        for (var i = 0; i < EmployeeDirectoryReportHandler.PageSize + 3; i++)
            Person($"E{i:D4}", $"Person {i:D4}", new DateOnly(2024, 1, 1));

        var report = (await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default)).Value!;

        report.Rows.Should().HaveCount(EmployeeDirectoryReportHandler.PageSize + 3);
    }

    [Fact]
    public async Task Reads_every_page_when_the_repository_caps_the_page_size()
    {
        PageCap = 100;
        for (var i = 0; i < 250; i++)
            Person($"E{i:D4}", $"Person {i:D4}", new DateOnly(2024, 1, 1));

        var report = (await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default)).Value!;

        report.Rows.Should().HaveCount(250);
    }

    [Fact]
    public async Task Unauthenticated_caller_is_refused()
    {
        _user.SetupGet(u => u.IsAuthenticated).Returns(false);

        var result = await Handler().Handle(new GetEmployeeDirectoryReportQuery(null, null), default);

        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Csv_export_writes_the_chosen_columns_plus_the_required_ones()
    {
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));

        var file = (await Handler().Handle(
            new ExportEmployeeDirectoryReportQuery(null, null, "csv", ["department"]), default)).Value!;

        file.FileName.Should().Be("employee-directory-2026-12-11.csv");
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines[0].Trim().Should().Be("Employee No,Name,Department");
        lines[1].Trim().Should().Be("E1,Ann Able,Alpha");
    }

    [Fact]
    public async Task Xlsx_export_has_the_rows_and_a_summary()
    {
        Person("E1", "Ann Able", new DateOnly(2024, 1, 1));

        var file = (await Handler().Handle(new ExportEmployeeDirectoryReportQuery(null, null, null), default)).Value!;

        file.FileName.Should().Be("employee-directory-2026-12-11.xlsx");
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        book.Worksheets.Select(w => w.Name).Should().Contain("Employee directory");
        var sheet = book.Worksheet("Employee directory");
        sheet.Cell(1, 1).GetString().Should().Be("Employee No");
        sheet.Cell(2, 2).GetString().Should().Be("Ann Able");
    }

    [Fact]
    public async Task Export_rejects_unknown_columns_and_formats()
    {
        (await Handler().Handle(new ExportEmployeeDirectoryReportQuery(null, null, "pdf"), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportEmployeeDirectoryReportQuery(null, null, "csv", ["salary"]), default))
            .StatusCode.Should().Be(400);
    }
}
