using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.LeaveTaken;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class LeaveTakenReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly Guid Annual = Guid.NewGuid(), Unpaid = Guid.NewGuid();
    /// <summary>The month of November 2026.</summary>
    private static readonly DateOnly From = new(2026, 11, 1), To = new(2026, 11, 30);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<ILeaveRequestReadRepository> _leave = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, AttendanceHistoryEmployee> _identities = [];
    private readonly Dictionary<Guid, Employee> _people = [];
    private readonly List<LeaveReportRequestRow> _requests = [];

    public LeaveTakenReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("leave:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(DateTimeOffset.Parse("2026-12-01T10:00:00+00:00"));
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(_actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _people);
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _identities);
        _leave.Setup(l => l.ListForReportAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), From, To, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _requests);
    }

    private LeaveTakenReportHandler Handler() => new(
        _user.Object, _employees.Object, _authority.Object, _attendance.Object, _leave.Object, _clock.Object);

    private Guid Member(string number, string name, Guid? department)
    {
        var id = Guid.NewGuid();
        _covered.Add(id);
        _identities[id] = new AttendanceHistoryEmployee(
            id, name, number, "Developer", department == DeptA ? "Alpha" : department == DeptB ? "Beta" : null, null);
        _people[id] = new Employee { Id = id, TenantId = TenantId, LegalEntityId = LegalEntityId, DepartmentId = department };
        return id;
    }

    /// <summary>A request with one 8-hour active allocation per day from first to last (inclusive).</summary>
    private LeaveRequest Leave(
        Guid employee, DateOnly first, DateOnly last, string status = LeaveRequestStatuses.Approved,
        bool paid = true, Guid? type = null, decimal unpaidPerDay = 0m)
    {
        var request = new LeaveRequest
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = employee, LeaveTypeId = type ?? Annual,
            StartAt = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            EndAt = new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Status = status, CreatedAt = DateTimeOffset.Parse("2026-10-20T08:00:00+00:00"),
            ApprovedAt = status == LeaveRequestStatuses.Approved ? DateTimeOffset.Parse("2026-10-21T08:00:00+00:00") : null,
        };
        var allocations = new List<LeaveRequestDayAllocation>();
        for (var day = first; day <= last; day = day.AddDays(1))
            allocations.Add(new LeaveRequestDayAllocation
            {
                Id = Guid.NewGuid(), TenantId = TenantId, LeaveRequestId = request.Id, LeaveDate = day,
                HoursUnit = 8m, PaidHoursUnit = 8m - unpaidPerDay, UnpaidHoursUnit = unpaidPerDay,
                Status = LeaveRequestDayAllocationStatuses.Active,
            });
        var typeName = (type ?? Annual) == Unpaid ? "Unpaid time off" : "Annual leave";
        _requests.Add(new LeaveReportRequestRow(request, typeName, paid,
            status == LeaveRequestStatuses.Approved ? "Bob Boss" : null, allocations));
        return request;
    }

    [Fact]
    public async Task Without_leave_read_is_forbidden()
    {
        _user.Setup(u => u.HasPermission("leave:read")).Returns(false);

        var result = await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null), default);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Rejects_long_ranges_and_unknown_statuses()
    {
        var tooLong = await Handler().Handle(new GetLeaveTakenReportQuery(From, From.AddDays(92), null, null, null), default);
        var badStatus = await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null, ["late"]), default);

        tooLong.StatusCode.Should().Be(400);
        badStatus.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Request_crossing_the_range_keeps_full_dates_and_counts_only_days_inside()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Leave(ann, new DateOnly(2026, 10, 29), new DateOnly(2026, 11, 3));

        var row = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null), default)).Value!.Rows.Single();

        row.StartDate.Should().Be(new DateOnly(2026, 10, 29));
        row.EndDate.Should().Be(new DateOnly(2026, 11, 3));
        row.Days.Should().Be(6);
        row.PaidHours.Should().Be(48m);
        row.DaysInRange.Should().Be(3);
        row.PaidHoursInRange.Should().Be(24m);
        row.Status.Should().Be("Approved");
        row.ApprovedBy.Should().Be("Bob Boss");
        row.ApprovedOn.Should().Be(new DateOnly(2026, 10, 21));
        row.Department.Should().Be("Alpha");
    }

    [Fact]
    public async Task Partly_cancelled_counts_only_the_days_that_stand()
    {
        var ann = Member("UT1", "Ann", DeptA);
        var request = Leave(ann, new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 13), LeaveRequestStatuses.Cancelled);
        request.PartialCancelEffectiveDate = new DateOnly(2026, 11, 12);
        var source = _requests.Single();
        foreach (var a in source.Allocations.Where(a => a.LeaveDate >= new DateOnly(2026, 11, 12)))
            a.Status = LeaveRequestDayAllocationStatuses.Cancelled;

        var row = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null), default)).Value!.Rows.Single();

        row.StatusKey.Should().Be(LeaveTakenStatuses.PartlyCancelled);
        row.Status.Should().Be("Partly cancelled");
        row.EndDate.Should().Be(new DateOnly(2026, 11, 11));
        row.Days.Should().Be(3);
        row.DaysInRange.Should().Be(3);
    }

    [Fact]
    public async Task Fully_cancelled_keeps_booked_dates_with_no_days()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Leave(ann, new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 10), LeaveRequestStatuses.Cancelled);
        foreach (var a in _requests.Single().Allocations)
            a.Status = LeaveRequestDayAllocationStatuses.Cancelled;

        var row = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null), default)).Value!.Rows.Single();

        row.Status.Should().Be("Cancelled");
        row.StartDate.Should().Be(new DateOnly(2026, 11, 9));
        row.EndDate.Should().Be(new DateOnly(2026, 11, 10));
        row.Days.Should().Be(0);
        row.ApprovedBy.Should().BeNull();
    }

    [Fact]
    public async Task Request_without_allocations_falls_back_to_its_own_hours()
    {
        var ann = Member("UT1", "Ann", DeptA);
        var request = Leave(ann, new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 10));
        request.PaidHours = 12m;
        request.UnpaidHours = 4m;
        var source = _requests.Single();
        _requests[0] = source with { Allocations = [] };

        var row = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null), default)).Value!.Rows.Single();

        row.StartDate.Should().Be(new DateOnly(2026, 11, 9));
        row.EndDate.Should().Be(new DateOnly(2026, 11, 10));
        row.Days.Should().BeNull();
        row.DaysInRange.Should().BeNull();
        row.PaidHours.Should().Be(12m);
        row.UnpaidHours.Should().Be(4m);
    }

    [Fact]
    public async Task Filters_by_status_department_type_and_search_with_totals()
    {
        var ann = Member("UT1", "Ann", DeptA);
        var ben = Member("UT2", "Ben", DeptB);
        Leave(ann, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 3));
        Leave(ann, new DateOnly(2026, 11, 16), new DateOnly(2026, 11, 16), paid: false, type: Unpaid, unpaidPerDay: 8m);
        Leave(ben, new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 4), LeaveRequestStatuses.Pending);
        Leave(ben, new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5), LeaveRequestStatuses.Rejected);

        var approved = (await Handler().Handle(new GetLeaveTakenReportQuery(
            From, To, null, null, null, ["approved", "partly_cancelled"]), default)).Value!;
        var benOnly = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, DeptB, null, null), default)).Value!;
        var unpaid = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, Unpaid, null), default)).Value!;
        var search = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, "annual"), default)).Value!;

        approved.Rows.Select(r => r.Name).Should().Equal("Ann", "Ann");
        approved.Totals.Should().Be(new LeaveTakenReportTotals(2, 1, 3, 16m, 8m));
        approved.Rows[1].Paid.Should().Be("Unpaid");
        benOnly.Rows.Select(r => r.Status).Should().Equal("Pending", "Rejected");
        unpaid.Rows.Should().ContainSingle().Which.LeaveType.Should().Be("Unpaid time off");
        search.Rows.Should().HaveCount(3);
        approved.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");
        approved.LeaveTypes.Select(t => t.Name).Should().Equal("Annual leave", "Unpaid time off");
    }

    [Fact]
    public async Task Preview_limit_caps_rows_but_totals_cover_all()
    {
        var ann = Member("UT1", "Ann", DeptA);
        for (var d = 2; d <= 6; d++) Leave(ann, new DateOnly(2026, 11, d), new DateOnly(2026, 11, d));

        var report = (await Handler().Handle(new GetLeaveTakenReportQuery(From, To, null, null, null, PreviewLimit: 2), default)).Value!;

        report.Rows.Should().HaveCount(2);
        report.TotalRows.Should().Be(5);
        report.Totals.DaysInRange.Should().Be(5);
    }

    [Fact]
    public async Task Csv_writes_only_chosen_columns_with_identity_kept()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Leave(ann, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 3));

        var file = (await Handler().Handle(new ExportLeaveTakenReportQuery(
            From, To, null, null, null, "csv", ["leaveType", "daysInRange"]), default)).Value!;
        var lines = Encoding.UTF8.GetString(file.Content).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        file.FileName.Should().Be("time-off-taken-2026-11-01-to-2026-11-30.csv");
        lines[0].Should().Be("Employee No,Name,Time off type,Days in range");
        lines[1].Should().Be("UT1,Ann,Annual leave,2");
    }

    [Fact]
    public async Task Xlsx_respects_the_status_filter()
    {
        var ann = Member("UT1", "Ann", DeptA);
        Leave(ann, new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 2));
        Leave(ann, new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 3), LeaveRequestStatuses.Pending);

        var file = (await Handler().Handle(new ExportLeaveTakenReportQuery(
            From, To, null, null, null, null, null, ["pending"]), default)).Value!;
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheet("Time off taken");

        sheet.LastRowUsed()!.RowNumber().Should().Be(2);
        sheet.Row(1).Cells().Select(c => c.GetString()).Should().Contain("Status");
        sheet.Row(2).Cells().Select(c => c.GetString()).Should().Contain("Pending");
    }

    [Fact]
    public void Column_keys_match_row_properties()
    {
        var properties = typeof(LeaveTakenReportRow).GetProperties()
            .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet();

        LeaveTakenReportColumns.All.Select(c => c.Key).Should().OnlyContain(k => properties.Contains(k));
    }
}
