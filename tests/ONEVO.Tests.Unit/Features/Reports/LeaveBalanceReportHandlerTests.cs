using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Entitlement.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.LeaveBalance;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class LeaveBalanceReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly Guid Annual = Guid.NewGuid(), Sick = Guid.NewGuid();
    private const int Year = 2026;

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<ILeaveEntitlementRepository> _entitlements = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly List<LeaveEntitlementRow> _rows = [];
    private LeaveEntitlementListFilter? _lastFilter;

    public LeaveBalanceReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("leave:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-11T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _entitlements.Setup(e => e.ListRowsAsync(TenantId, It.IsAny<LeaveEntitlementListFilter>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, LeaveEntitlementListFilter, CancellationToken>((_, f, _) => _lastFilter = f)
            .ReturnsAsync(() => _rows
                .Where(r => _lastFilter!.EmployeeIds!.Contains(r.Entitlement.EmployeeId))
                .ToList());
    }

    private LeaveBalanceReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _entitlements.Object, _clock.Object);

    private Guid Member() { var id = Guid.NewGuid(); _covered.Add(id); return id; }

    private void Balance(
        Guid employee, string number, string name, Guid? department, Guid type,
        decimal total, decimal carried = 0m, decimal used = 0m, decimal pending = 0m, string source = LeaveEntitlementSources.Auto)
    {
        var entitlement = new LeaveEntitlement
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = employee, LeaveTypeId = type, Year = Year,
            TotalHours = total, CarriedForwardHours = carried, UsedHours = used, PendingHours = pending, Source = source,
        };
        _rows.Add(new LeaveEntitlementRow(
            entitlement, number, name,
            department, department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null,
            LegalEntityId, "Crownus Ltd",
            type == Annual ? "Annual leave" : "Sick leave", type == Annual ? "AL" : "SL",
            total + carried - used - pending));
    }

    [Fact]
    public async Task Without_leave_read_is_forbidden()
    {
        _user.Setup(u => u.HasPermission("leave:read")).Returns(false);

        var result = await Handler().Handle(new GetLeaveBalanceReportQuery(Year, null, null, null), default);

        result.StatusCode.Should().Be(403);
    }

    [Theory]
    [InlineData(1999)]
    [InlineData(2101)]
    public async Task Rejects_years_out_of_range(int year)
    {
        var result = await Handler().Handle(new GetLeaveBalanceReportQuery(year, null, null, null), default);

        result.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Asks_only_for_visible_people_of_the_year_including_the_viewer()
    {
        var ann = Member();
        Balance(ann, "UT1", "Ann", DeptA, Annual, 112m);
        Balance(Guid.NewGuid(), "X9", "Hidden", DeptA, Annual, 112m);

        var report = (await Handler().Handle(new GetLeaveBalanceReportQuery(Year, null, null, null), default)).Value!;

        report.Rows.Select(r => r.Name).Should().Equal("Ann");
        _lastFilter!.Year.Should().Be(Year);
        _lastFilter.EmployeeIds.Should().BeEquivalentTo([ann]);
        _authority.Verify(a => a.ResolveVisibilityAsync(
            It.Is<EmployeeAuthorityVisibilityRequest>(r => r.IncludeSelf && r.RequiredPermission == "leave:read"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Nobody_visible_returns_an_empty_report_without_querying()
    {
        var report = (await Handler().Handle(new GetLeaveBalanceReportQuery(Year, null, null, null), default)).Value!;

        report.Rows.Should().BeEmpty();
        report.Totals.Rows.Should().Be(0);
        _entitlements.Verify(e => e.ListRowsAsync(It.IsAny<Guid>(), It.IsAny<LeaveEntitlementListFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Rows_carry_the_entitlement_figures_and_totals_cover_every_row()
    {
        var ann = Member();
        var bob = Member();
        Balance(ann, "UT1", "Ann", DeptA, Annual, 112m, carried: 16m, used: 40m, pending: 8m);
        Balance(ann, "UT1", "Ann", DeptA, Sick, 56m, used: 64m, source: LeaveEntitlementSources.Manual);
        Balance(bob, "UT2", "Bob", DeptB, Annual, 112m);

        var report = (await Handler().Handle(new GetLeaveBalanceReportQuery(Year, null, null, null, PreviewLimit: 1), default)).Value!;

        report.TotalRows.Should().Be(3);
        report.Rows.Should().HaveCount(1);
        var first = report.Rows[0];
        first.Name.Should().Be("Ann");
        first.LeaveType.Should().Be("Annual leave");
        first.EntitledHours.Should().Be(112m);
        first.CarriedForwardHours.Should().Be(16m);
        first.UsedHours.Should().Be(40m);
        first.PendingHours.Should().Be(8m);
        first.RemainingHours.Should().Be(80m);
        first.Department.Should().Be("Alpha");
        first.LegalEntity.Should().Be("Crownus Ltd");
        first.Source.Should().Be("Auto");
        report.Totals.Should().Be(new LeaveBalanceReportTotals(3, 2, 280m, 16m, 104m, 8m, 184m, 1));
        report.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        report.LeaveTypes.Select(t => t.Name).Should().Equal("Annual leave", "Sick leave");
    }

    [Fact]
    public async Task Filters_by_department_leave_type_search_and_negative_only()
    {
        var ann = Member();
        var bob = Member();
        Balance(ann, "UT1", "Ann", DeptA, Annual, 112m);
        Balance(ann, "UT1", "Ann", DeptA, Sick, 56m, used: 64m);
        Balance(bob, "UT2", "Bob", DeptB, Annual, 112m);

        async Task<IEnumerable<string>> Run(GetLeaveBalanceReportQuery q) =>
            (await Handler().Handle(q, default)).Value!.Rows.Select(r => $"{r.Name}/{r.LeaveType}");

        (await Run(new(Year, DeptB, null, null))).Should().Equal("Bob/Annual leave");
        (await Run(new(Year, null, Sick, null))).Should().Equal("Ann/Sick leave");
        (await Run(new(Year, null, null, "ut2"))).Should().Equal("Bob/Annual leave");
        (await Run(new(Year, null, null, null, NegativeOnly: true))).Should().Equal("Ann/Sick leave");
    }

    [Fact]
    public async Task Csv_writes_only_chosen_columns_with_identity_kept()
    {
        var ann = Member();
        Balance(ann, "UT1", "Ann", DeptA, Annual, 112m, used: 12.5m);

        var file = (await Handler().Handle(new ExportLeaveBalanceReportQuery(
            Year, null, null, null, "csv", ["leaveType", "remainingHours"]), default)).Value!;
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        file.FileName.Should().Be("time-off-balance-2026.csv");
        lines[0].Should().Be("Employee No,Name,Time off type,Remaining (hours)");
        lines[1].Should().Be("UT1,Ann,Annual leave,99.5");
    }

    [Fact]
    public async Task Xlsx_respects_negative_only_and_rejects_bad_format_or_columns()
    {
        var ann = Member();
        Balance(ann, "UT1", "Ann", DeptA, Annual, 112m);
        Balance(ann, "UT1", "Ann", DeptA, Sick, 8m, used: 16m);

        var file = (await Handler().Handle(new ExportLeaveBalanceReportQuery(
            Year, null, null, null, null, null, NegativeOnly: true), default)).Value!;
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheet("Time off balance");

        sheet.LastRowUsed()!.RowNumber().Should().Be(2);
        sheet.Row(2).Cells().Select(c => c.GetString()).Should().Contain("Sick leave");
        (await Handler().Handle(new ExportLeaveBalanceReportQuery(Year, null, null, null, "pdf"), default)).StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportLeaveBalanceReportQuery(Year, null, null, null, "csv", ["salary"]), default)).StatusCode.Should().Be(400);
    }

    [Fact]
    public void Column_keys_match_row_properties()
    {
        var properties = typeof(LeaveBalanceReportRow).GetProperties()
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet();

        LeaveBalanceReportColumns.All.Select(c => c.Key).Should().OnlyContain(k => properties.Contains(k));
    }
}
