using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.LeaveApprovals;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using UserEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.Reports;

public sealed class LeaveApprovalsReportHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid LegalEntityId = Guid.NewGuid();
    private static readonly Guid DeptA = Guid.NewGuid(), DeptB = Guid.NewGuid();
    private static readonly Guid Annual = Guid.NewGuid(), Sick = Guid.NewGuid();
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 14);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-14T10:00:00Z");
    /// <summary>06:00 UTC = 11:30 in Asia/Kolkata.</summary>
    private static readonly DateTimeOffset Submitted = DateTimeOffset.Parse("2026-12-05T06:00:00Z");

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<UserEmployees> _userEmployees = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<IAttendanceReadRepository> _attendance = new();
    private readonly Mock<ILeaveRequestReadRepository> _leave = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    private readonly Employee _actor = new() { Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId, UserId = UserId };
    private readonly List<Guid> _covered = [];
    private readonly Dictionary<Guid, Employee> _all = [];
    private readonly List<LeaveApprovalReportRequest> _requests = [];
    private (DateTimeOffset From, DateTimeOffset To)? _window;

    public LeaveApprovalsReportHandlerTests()
    {
        _user.SetupGet(u => u.TenantId).Returns(TenantId);
        _user.SetupGet(u => u.UserId).Returns(UserId);
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.Setup(u => u.HasPermission("leave:read")).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _actor);
        _employees.Setup(e => e.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _all.Where(p => ids.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
        _userEmployees.Setup(e => e.GetByUserIdsAsync(TenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyList<Guid> ids, CancellationToken _) =>
                _all.Values.Where(p => ids.Contains(p.UserId)).ToList());
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, false, _covered.ToList()));
        _attendance.Setup(a => a.ListEmployeeIdentitiesAsync(TenantId, LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _covered.ToDictionary(id => id, id => new AttendanceHistoryEmployee(
                id, $"{_all[id].FirstName} {_all[id].LastName}", _all[id].EmployeeNumber, null,
                _all[id].DepartmentId == DeptB ? "Beta" : "Alpha", null)));
        _leave.Setup(l => l.ListApprovalsForReportAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, IReadOnlyCollection<Guid> _, DateTimeOffset from, DateTimeOffset to, CancellationToken _) => _window = (from, to))
            .ReturnsAsync(() => _requests);
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = LegalEntityId, TenantId = TenantId, Name = "Co", Timezone = "Asia/Kolkata" });
    }

    private LeaveApprovalsReportHandler Handler() => new(
        _user.Object, _employees.Object, _userEmployees.Object, _authority.Object, _attendance.Object, _leave.Object,
        _legalEntities.Object, _clock.Object);

    private static GetLeaveApprovalsReportQuery Query(string[]? statuses = null, Guid? department = null, Guid? leaveType = null,
        string? search = null) => new(From, To, department, leaveType, search, statuses);

    private Employee Person(string number, string first, Guid? department = null, bool covered = true)
    {
        var person = new Employee
        {
            Id = Guid.NewGuid(), TenantId = TenantId, UserId = Guid.NewGuid(), EmployeeNumber = number, FirstName = first,
            LastName = "Test", DepartmentId = department ?? DeptA, LegalEntityId = LegalEntityId,
        };
        _all[person.Id] = person;
        if (covered)
            _covered.Add(person.Id);
        return person;
    }

    private LeaveRequest Request(Employee who, string status, string? mode = LeaveApprovalModes.AnyOne, Guid? leaveType = null,
        DateTimeOffset? created = null, DateTimeOffset? approvedAt = null, Guid? approvedBy = null,
        params LeaveRequestApprover[] approvers)
    {
        var request = new LeaveRequest
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = who.Id, LeaveTypeId = leaveType ?? Annual,
            StartAt = DateTimeOffset.Parse("2026-12-20T00:00:00Z"), EndAt = DateTimeOffset.Parse("2026-12-22T00:00:00Z"),
            TotalHours = 16m, Status = status, CreatedAt = created ?? Submitted, ApprovedAt = approvedAt, ApprovedBy = approvedBy,
        };
        _requests.Add(new LeaveApprovalReportRequest(request, leaveType == Sick ? "Sick leave" : "Annual leave", mode,
            approvers.Select((a, i) =>
            {
                a.LeaveRequestId = request.Id;
                a.SequenceOrder = a.SequenceOrder == 0 ? i + 1 : a.SequenceOrder;
                return a;
            }).ToList()));
        return request;
    }

    private static LeaveRequestApprover Step(Employee approver, string status, DateTimeOffset? decidedAt = null,
        string? comment = null, Employee? delegateFor = null) => new()
    {
        Id = Guid.NewGuid(), TenantId = TenantId, ApproverEmployeeId = approver.Id, Status = status, DecidedAt = decidedAt,
        Comment = comment, DelegatedFromApproverId = delegateFor?.Id,
    };

    [Fact]
    public async Task Rejects_without_leave_read_a_long_range_an_unknown_status_and_a_caller_without_an_employee()
    {
        _user.Setup(u => u.HasPermission("leave:read")).Returns(false);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(403);
        _user.Setup(u => u.HasPermission("leave:read")).Returns(true);

        (await Handler().Handle(new GetLeaveApprovalsReportQuery(From, From.AddDays(92), null, null, null), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(Query(["approved", "lost"]), CancellationToken.None)).StatusCode.Should().Be(400);

        _employees.Setup(e => e.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);
        (await Handler().Handle(Query(), CancellationToken.None)).StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task Asks_for_requests_submitted_between_local_midnights_in_the_companys_timezone()
    {
        Person("E001", "Ann");

        await Handler().Handle(Query(), CancellationToken.None);

        _window!.Value.From.Should().Be(DateTimeOffset.Parse("2026-11-30T18:30:00Z"));
        _window!.Value.To.Should().Be(DateTimeOffset.Parse("2026-12-14T18:30:00Z"));
    }

    [Fact]
    public async Task Shows_an_in_order_approval_with_both_approvers_the_decider_and_the_time_it_took()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi");
        var hana = Person("E003", "Hana", covered: false);
        var approvedAt = Submitted.AddHours(30);
        Request(ann, LeaveRequestStatuses.Approved, LeaveApprovalModes.InOrder, approvedAt: approvedAt, approvedBy: hana.Id,
            approvers: [Step(ravi, "approved", Submitted.AddHours(5)), Step(hana, "approved", approvedAt, "Enjoy")]);

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.Status.Should().Be("Approved");
        row.Approvers.Should().Be("Ravi Test (approved) → Hana Test (approved)");
        row.DecidedBy.Should().Be("Hana Test");
        row.SubmittedOn.Should().Be("2026-12-05 11:30");
        row.DecidedOn.Should().Be("2026-12-06 17:30");
        row.HoursToDecide.Should().Be(30m);
        row.DaysWaiting.Should().BeNull();
        row.ApprovalRule.Should().Be("In order");
        row.Comment.Should().Be("Enjoy");
        row.StartDate.Should().Be(new DateOnly(2026, 12, 20));
        row.EndDate.Should().Be(new DateOnly(2026, 12, 21));
        row.Hours.Should().Be(16m);
        row.SubmittedBy.Should().Be("Ann Test");
        row.OnBehalf.Should().Be("No");
    }

    [Fact]
    public async Task A_rejection_is_decided_by_the_approver_who_rejected_it()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi");
        var hana = Person("E003", "Hana");
        Request(ann, LeaveRequestStatuses.Rejected, LeaveApprovalModes.AnyOne,
            approvers: [Step(ravi, "rejected", Submitted.AddHours(3), "Busy week"), Step(hana, "skipped", Submitted.AddHours(3))]);

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.StatusKey.Should().Be("rejected");
        row.Approvers.Should().Be("Ravi Test (rejected), Hana Test (skipped)");
        row.DecidedBy.Should().Be("Ravi Test");
        row.HoursToDecide.Should().Be(3m);
        row.Comment.Should().Be("Busy week");
    }

    [Fact]
    public async Task A_pending_request_counts_days_waiting_and_waiting_over_2_days_keeps_only_slow_ones()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi");
        Request(ann, LeaveRequestStatuses.Pending, created: Now.AddDays(-6).AddHours(-1), approvers: [Step(ravi, "pending")]);
        Request(ann, LeaveRequestStatuses.Pending, created: Now.AddDays(-2).AddHours(-1), approvers: [Step(ravi, "pending")]);
        Request(ann, LeaveRequestStatuses.Approved, approvedAt: Submitted.AddHours(1), approvedBy: ravi.Id,
            approvers: [Step(ravi, "approved", Submitted.AddHours(1))]);

        var all = (await Handler().Handle(Query(["pending"]), CancellationToken.None)).Value!;
        all.Rows.Select(r => r.DaysWaiting).Should().BeEquivalentTo([6, 2]);
        all.Rows.Should().OnlyContain(r => r.DecidedBy == null && r.DecidedOn == null && r.HoursToDecide == null);
        all.Totals.OldestWaitingDays.Should().Be(6);

        var slow = (await Handler().Handle(Query(["pending", "approved", "waiting_over_2_days"]), CancellationToken.None)).Value!;
        slow.Rows.Should().ContainSingle().Which.DaysWaiting.Should().Be(6);
    }

    [Fact]
    public async Task An_auto_approved_request_says_so_and_is_left_out_of_the_average()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi");
        Request(ann, LeaveRequestStatuses.Approved, LeaveApprovalModes.None, approvedAt: Submitted);
        Request(ann, LeaveRequestStatuses.Approved, approvedAt: Submitted.AddHours(10), approvedBy: ravi.Id,
            approvers: [Step(ravi, "approved", Submitted.AddHours(10))]);

        var report = (await Handler().Handle(Query(), CancellationToken.None)).Value!;

        var auto = report.Rows.Single(r => r.ApprovalRule == "No approval");
        auto.DecidedBy.Should().Be("Auto-approved");
        auto.HoursToDecide.Should().BeNull();
        auto.Approvers.Should().BeNull();
        report.Totals.AverageHoursToDecide.Should().Be(10m);
    }

    [Fact]
    public async Task A_partly_cancelled_request_counts_as_approved_and_a_withdrawn_one_has_no_decision()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi");
        var partly = Request(ann, LeaveRequestStatuses.Cancelled, approvedAt: Submitted.AddHours(4), approvedBy: ravi.Id,
            approvers: [Step(ravi, "approved", Submitted.AddHours(4))]);
        partly.PartialCancelEffectiveDate = new DateOnly(2026, 12, 21);
        Request(ann, LeaveRequestStatuses.Cancelled, approvers: [Step(ravi, "cancelled")]);

        var rows = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows;

        var kept = rows.Single(r => r.RequestId == partly.Id);
        kept.StatusKey.Should().Be("approved");
        kept.Status.Should().Be("Partly cancelled");
        kept.HoursToDecide.Should().Be(4m);
        var withdrawn = rows.Single(r => r.RequestId != partly.Id);
        withdrawn.StatusKey.Should().Be("cancelled");
        withdrawn.DecidedBy.Should().BeNull();
        withdrawn.HoursToDecide.Should().BeNull();

        var approvedOnly = (await Handler().Handle(Query(["approved"]), CancellationToken.None)).Value!.Rows;
        approvedOnly.Should().ContainSingle().Which.RequestId.Should().Be(partly.Id);
    }

    [Fact]
    public async Task Names_delegates_and_who_submitted_on_someones_behalf()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi", covered: false);
        var hana = Person("E003", "Hana", covered: false);
        var request = Request(ann, LeaveRequestStatuses.Pending, approvers: [Step(hana, "pending", delegateFor: ravi)]);
        request.SubmittedOnBehalfOfBy = ravi.UserId;
        request.NoticePeriodMissed = true;

        var row = (await Handler().Handle(Query(), CancellationToken.None)).Value!.Rows.Single();

        row.Delegates.Should().Be("Hana Test for Ravi Test");
        row.OnBehalf.Should().Be("Yes");
        row.SubmittedBy.Should().Be("Ravi Test");
        row.NoticeMissed.Should().Be("Yes");
    }

    [Fact]
    public async Task Filters_by_department_leave_type_and_search_and_totals_the_rows()
    {
        var ann = Person("E001", "Ann");
        var bo = Person("E002", "Bo", DeptB);
        var ravi = Person("E003", "Ravi");
        Request(ann, LeaveRequestStatuses.Approved, approvedAt: Submitted.AddHours(2), approvedBy: ravi.Id,
            approvers: [Step(ravi, "approved", Submitted.AddHours(2))]);
        Request(bo, LeaveRequestStatuses.Pending, leaveType: Sick, approvers: [Step(ravi, "pending")]);
        Request(bo, LeaveRequestStatuses.Rejected, approvers: [Step(ravi, "rejected", Submitted.AddHours(6))]);

        var report = (await Handler().Handle(Query(), CancellationToken.None)).Value!;
        report.Totals.Should().Be(new LeaveApprovalsReportTotals(3, 2, 1, 1, 1, 0, 4m, 9));
        report.LeaveTypes.Select(t => t.Name).Should().Equal("Annual leave", "Sick leave");
        report.Departments.Select(d => d.Name).Should().Equal("Alpha", "Beta");

        (await Handler().Handle(Query(department: DeptB), CancellationToken.None)).Value!.Rows.Should().HaveCount(2);
        (await Handler().Handle(Query(leaveType: Sick), CancellationToken.None)).Value!.Rows.Should().ContainSingle();
        (await Handler().Handle(Query(search: "e001"), CancellationToken.None)).Value!.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task Exports_the_chosen_columns_as_csv_and_rejects_unknown_columns_and_formats()
    {
        var ann = Person("E001", "Ann");
        var ravi = Person("E002", "Ravi");
        Request(ann, LeaveRequestStatuses.Approved, approvedAt: Submitted.AddHours(2), approvedBy: ravi.Id,
            approvers: [Step(ravi, "approved", Submitted.AddHours(2))]);

        var file = await Handler().Handle(new ExportLeaveApprovalsReportQuery(
            From, To, null, null, null, "csv", ["status", "hoursToDecide"]), CancellationToken.None);
        file.IsSuccess.Should().BeTrue();
        file.Value!.FileName.Should().Be("time-off-approvals-2026-12-01-to-2026-12-14.csv");
        Encoding.UTF8.GetString(file.Value.Content).Should().Contain("Employee No,Name,Status,Hours to decide");

        var xlsx = await Handler().Handle(new ExportLeaveApprovalsReportQuery(From, To, null, null, null, null), CancellationToken.None);
        using var workbook = new XLWorkbook(new MemoryStream(xlsx.Value!.Content));
        workbook.Worksheet(1).Cell(1, 10).GetString().Should().Be("Approvers");
        workbook.Worksheets.Should().HaveCount(2);

        (await Handler().Handle(new ExportLeaveApprovalsReportQuery(From, To, null, null, null, "pdf"), CancellationToken.None))
            .StatusCode.Should().Be(400);
        (await Handler().Handle(new ExportLeaveApprovalsReportQuery(From, To, null, null, null, "csv", ["salary"]), CancellationToken.None))
            .StatusCode.Should().Be(400);
    }
}
