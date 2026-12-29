using System.Text.Json;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Options;
using Moq;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Conversations.RepositoryInterfaces;
using ONEVO.Application.Features.Conversations.Services;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Leave.Approval.Commands;
using ONEVO.Application.Features.Leave.Approval.DTOs.Responses;
using ONEVO.Application.Features.Leave.Approval.Options;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Approval.Services;
using ONEVO.Application.Features.Leave.Cancellation.Helpers;
using ONEVO.Application.Features.Leave.Inbox;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Domain.Features.Conversations.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Inbox.Entities;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Tests.Unit.Fakes;
using ONEVO.Tests.Unit.Features.Inbox;
using ONEVO.Tests.Unit.Features.Leave.Request;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Inbox;

/// <summary>Leave in the Inbox (plan L1): edited approval, the provider, and the 30-minute revert.</summary>
public class LeaveInboxTests
{
    private static DateTimeOffset At(int day, int hour) => new(2026, 8, day, hour, 0, 0, TimeSpan.Zero);

    private static LeaveApprovalState State(
        Employee employee, LeaveEntitlement? entitlement, Guid leaveTypeId, string mode, params LeaveRequestApprover[] approvers)
    {
        var request = new LeaveRequest
        {
            Id = approvers.FirstOrDefault()?.LeaveRequestId ?? Guid.NewGuid(), TenantId = employee.TenantId, EmployeeId = employee.Id,
            LeaveTypeId = leaveTypeId, StartAt = At(18, 9), EndAt = At(18, 18), TotalHours = 8m, PaidHours = 8m,
            Status = LeaveRequestStatuses.Pending, CreatedAt = At(10, 9),
        };
        return new LeaveApprovalState(request, entitlement, employee, "Annual Leave", "AL", mode, approvers.ToList());
    }

    private static LeaveRequestApprover Approver(Guid requestId, Guid employeeId, int sequence, string status = LeaveRequestApproverStatuses.Pending)
        => new() { Id = Guid.NewGuid(), LeaveRequestId = requestId, ApproverEmployeeId = employeeId, SequenceOrder = sequence, Status = status };

    // ---- edit before approve (range editor + command) -----------------------------------------

    private sealed class EditFixture
    {
        public LeaveRequestSubmissionEvaluatorTests.Harness Harness { get; }
        public Mock<ILeaveApprovalRepository> Repository { get; } = new();
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public List<LeaveRequestDayAllocation> Allocations { get; } = new();
        public List<LeaveRequestDayAllocation> AddedAllocations { get; } = new();
        public List<LeaveBalanceAudit> Audits { get; } = new();
        public bool CanApprove { get; set; } = true;
        public LeaveApprovalState State { get; }

        public EditFixture(decimal remaining)
        {
            Harness = LeaveRequestSubmissionEvaluatorTests.Harness.Create(remainingHours: remaining);
            Harness.Requests.Setup(x => x.HasOverlappingPendingOrApprovedRequestExceptAsync(
                    Harness.TenantId, Harness.Employee.Id, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            Harness.Entitlement.PendingHours = 8m;
            State = LeaveInboxTests.State(Harness.Employee, Harness.Entitlement, Harness.LeaveTypeId, LeaveApprovalModes.AnyOne);
            Allocations.Add(new LeaveRequestDayAllocation
            {
                Id = Guid.NewGuid(), LeaveRequestId = State.Request.Id, LeaveDate = new DateOnly(2026, 8, 18), HoursUnit = 8m, PaidHoursUnit = 8m
            });
            CurrentUser.SetupGet(x => x.TenantId).Returns(Harness.TenantId);
            CurrentUser.SetupGet(x => x.UserId).Returns(Harness.UserId);
            CurrentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
            CurrentUser.Setup(x => x.HasPermission("leave:approve")).Returns(true);
            Repository.Setup(x => x.ListActiveAllocationsAsync(Harness.TenantId, State.Request.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Allocations);
            Repository.Setup(x => x.AddAllocationsAsync(It.IsAny<IReadOnlyCollection<LeaveRequestDayAllocation>>(), It.IsAny<CancellationToken>()))
                .Callback((IReadOnlyCollection<LeaveRequestDayAllocation> a, CancellationToken _) => AddedAllocations.AddRange(a)).Returns(Task.CompletedTask);
            Repository.Setup(x => x.AddBalanceAuditAsync(It.IsAny<LeaveBalanceAudit>(), It.IsAny<CancellationToken>()))
                .Callback((LeaveBalanceAudit a, CancellationToken _) => Audits.Add(a)).Returns(Task.CompletedTask);
        }

        public LeaveRequestRangeEditor Editor()
            => new(CurrentUser.Object, Harness.Clock.Object, Repository.Object, Harness.Sut, new LeaveRequestDayAllocationBuilder());
    }

    [Fact]
    public async Task An_edited_range_reruns_the_leave_rules_and_rewrites_hours_allocations_reserved_hours_and_the_audit()
    {
        var f = new EditFixture(remaining: 160m);

        var result = await f.Editor().ApplyAsync(f.State, At(18, 9), At(19, 18), "Dates changed by the approver", default, allowLonger: true);

        result.IsSuccess.Should().BeTrue(result.Error);
        f.State.Request.EndAt.Should().Be(At(19, 18));
        f.State.Request.PaidHours.Should().BeGreaterThan(8m);
        f.Harness.Entitlement.PendingHours.Should().Be(f.State.Request.PaidHours);
        f.Allocations.Should().OnlyContain(a => a.Status == LeaveRequestDayAllocationStatuses.Cancelled);
        f.AddedAllocations.Sum(a => a.HoursUnit).Should().Be(f.State.Request.TotalHours);
        f.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Adjustment && a.RelatedRequestId == f.State.Request.Id);
        // The request itself is left out of the overlap check.
        f.Harness.Requests.Verify(x => x.HasOverlappingPendingOrApprovedRequestExceptAsync(f.Harness.TenantId, f.Harness.Employee.Id,
            At(18, 9), At(19, 18), f.State.Request.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task An_edited_range_may_exceed_balance_and_is_not_silently_split()
    {
        var f = new EditFixture(remaining: 8m); // only this request's own 8 h are available

        var result = await f.Editor().ApplyAsync(f.State, At(18, 9), At(19, 18), "x", default, allowLonger: true);

        result.IsSuccess.Should().BeTrue(result.Error);
        f.State.Request.PaidHours.Should().BeGreaterThan(8m);
        f.State.Request.UnpaidHours.Should().Be(0m);
        f.Harness.Entitlement.PendingHours.Should().Be(f.State.Request.PaidHours);
    }

    [Fact]
    public async Task An_approver_can_shorten_or_move_a_request_but_never_make_it_longer()
    {
        var f = new EditFixture(remaining: 160m);

        var longer = await f.Editor().ApplyAsync(f.State, At(18, 9), At(19, 18), "x", default, allowLonger: false);
        var moved = await f.Editor().ApplyAsync(f.State, At(19, 9), At(19, 18), "x", default, allowLonger: false);

        longer.StatusCode.Should().Be(422);
        longer.Error.Should().Be(LeaveRequestRangeEditor.CannotLengthen);
        moved.IsSuccess.Should().BeTrue(moved.Error);
        f.State.Request.StartAt.Should().Be(At(19, 9));
    }

    [Fact]
    public async Task Edited_approve_with_a_rule_error_returns_422_and_never_approves()
    {
        var f = new EditFixture(remaining: 8m);
        var approver = new Employee { Id = Guid.NewGuid(), TenantId = f.Harness.TenantId, UserId = f.Harness.UserId };
        var state = LeaveInboxTests.State(f.Harness.Employee, f.Harness.Entitlement, f.Harness.LeaveTypeId, LeaveApprovalModes.AnyOne,
            Approver(f.State.Request.Id, approver.Id, 1));
        f.Repository.Setup(x => x.GetStateAsync(f.Harness.TenantId, state.Request.Id, It.IsAny<CancellationToken>())).ReturnsAsync(state);
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(x => x.GetByUserIdAsync(f.Harness.TenantId, f.Harness.UserId, It.IsAny<CancellationToken>())).ReturnsAsync(approver);
        var decisions = new LeaveApprovalDecisionService(f.CurrentUser.Object, f.Harness.Clock.Object, employees.Object, f.Repository.Object,
            Mock.Of<IOutboxWriter>(), Mock.Of<INotificationDispatcher>(), Mock.Of<ILeaveRequestConflictProvider>(),
            Options.Create(new LeaveApprovalOptions()), new ONEVO.Application.Features.Leave.Inbox.LeaveInboxEntrySync(Moq.Mock.Of<ONEVO.Application.Features.Inbox.Contracts.IInboxEntryStore>(), Moq.Mock.Of<ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces.ILeaveApprovalRepository>()),
            f.Harness.Blackouts.Object, Mock.Of<ITimeOffInformNotifier>(), Mock.Of<ILeaveApproverUpdates>());
        var uow = new FakeUnitOfWork();
        var handler = new ApproveEditedLeaveRequestCommandHandler(f.CurrentUser.Object, employees.Object, f.Repository.Object,
            new LeaveRequestRangeEditor(f.CurrentUser.Object, f.Harness.Clock.Object, f.Repository.Object, f.Harness.Sut, new LeaveRequestDayAllocationBuilder()),
            decisions, uow);

        var result = await handler.Handle(new ApproveEditedLeaveRequestCommand(state.Request.Id, At(18, 9), At(19, 18), null), default);

        result.StatusCode.Should().Be(422);
        state.Request.Status.Should().Be(LeaveRequestStatuses.Pending);
        state.Approvers.Single().Status.Should().Be(LeaveRequestApproverStatuses.Pending);
        f.Repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- provider ---------------------------------------------------------------------------

    private sealed class ProviderFixture
    {
        public Guid TenantId { get; } = Guid.NewGuid();
        public Guid LeaveTypeId { get; } = Guid.NewGuid();
        public Employee Requester { get; }
        public Employee First { get; }
        public Employee Second { get; }
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public Mock<IEmployeeRepository> Employees { get; } = new();
        public Mock<ILeaveApprovalRepository> Approvals { get; } = new();
        public Mock<ILeaveRequestRepository> Requests { get; } = new();
        public Mock<ISender> Sender { get; } = new();
        public InMemoryInboxDecisionJournal Journal { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; } = new();
        public Mock<IConversationRepository> Conversations { get; } = new();
        public List<LeaveApprovalState> States { get; } = new();
        public Mock<ILeaveInformedPeopleRepository> Informed { get; } = new();

        public ProviderFixture()
        {
            Requester = Person("Bala");
            First = Person("Anu");
            Second = Person("Chen");
            foreach (var p in new[] { Requester, First, Second })
                Employees.Setup(x => x.GetByIdAsync(TenantId, p.Id, It.IsAny<CancellationToken>())).ReturnsAsync(p);
            Employees.Setup(x => x.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<Guid, Employee> { [Requester.Id] = Requester, [First.Id] = First, [Second.Id] = Second });
            CurrentUser.Setup(x => x.HasPermission("leave:approve")).Returns(true);
            CurrentUser.Setup(x => x.HasPermission("leave:read-own")).Returns(true);
            Approvals.Setup(x => x.ListPendingForApproverAsync(TenantId, It.IsAny<Guid>(), It.IsAny<LeaveApprovalListFilter>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => States.Select(s => new LeavePendingApprovalListRow(s.Request, "Bala", "Annual Leave", "AL")).ToList());
            Approvals.Setup(x => x.GetStateAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid id, CancellationToken _) => States.FirstOrDefault(s => s.Request.Id == id));
            Approvals.Setup(x => x.ListApprovalHistoryAsync(TenantId, It.IsAny<Guid>(), It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
            Approvals.Setup(x => x.ListSubmittedOnBehalfAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
            Approvals.Setup(x => x.ListCurrentApproversAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<Guid, Guid>());
            Requests.Setup(x => x.ListOwnAsync(TenantId, It.IsAny<Guid>(), It.IsAny<LeaveRequestListFilter>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
            Conversations.Setup(x => x.ListAddedSubjectsAsync(TenantId, It.IsAny<Guid>(), "leave", It.IsAny<CancellationToken>())).ReturnsAsync([]);
            Informed.Setup(x => x.ListAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        }

        private Employee Person(string name) => new() { Id = Guid.NewGuid(), TenantId = TenantId, UserId = Guid.NewGuid(), FirstName = name, LegalEntityId = Guid.NewGuid() };

        public LeaveApprovalState Add(string mode, params (Employee Who, string Status)[] approvers)
        {
            var requestId = Guid.NewGuid();
            var rows = approvers.Select((a, i) => Approver(requestId, a.Who.Id, i + 1, a.Status)).ToArray();
            var state = State(Requester, new LeaveEntitlement { TotalHours = 160m, PendingHours = 8m }, LeaveTypeId, mode, rows);
            States.Add(state);
            return state;
        }

        public LeaveInboxSourceProvider Provider() => new(
            CurrentUser.Object, Employees.Object, Approvals.Object, Requests.Object,
            Sender.Object, Journal, UnitOfWork, Conversations.Object, new FakeDateTimeProvider { UtcNow = At(15, 9) },
            Informed.Object);
    }

    [Fact]
    public async Task Received_lists_only_requests_the_caller_can_act_on_now_respecting_in_order()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.InOrder, (f.First, LeaveRequestApproverStatuses.Pending), (f.Second, LeaveRequestApproverStatuses.Pending));

        var forFirst = await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.First.Id, default);
        var forSecond = await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.Second.Id, default);

        forFirst.Should().ContainSingle(i => i.Id == state.Request.Id && i.Direction == InboxDirections.Received && i.IsPending);
        forSecond.Should().BeEmpty();
    }

    [Fact]
    public async Task Count_uses_the_actionable_repository_count_without_loading_list_history_or_sent_rows()
    {
        var f = new ProviderFixture();
        f.Approvals.Setup(x => x.CountActionableAsync(f.TenantId, f.First.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(4);

        var counts = await f.Provider().CountAsync(f.TenantId, f.First.Id, default);

        counts.Should().BeEquivalentTo(new InboxSourceCounts(4, 0, new Dictionary<string, int>
        {
            [LeaveInboxKinds.Request] = 4,
        }));
        f.Approvals.Verify(x => x.ListPendingForApproverAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
            It.IsAny<LeaveApprovalListFilter>(), It.IsAny<CancellationToken>()), Times.Never);
        f.Requests.Verify(x => x.ListOwnAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
            It.IsAny<LeaveRequestListFilter>(), It.IsAny<CancellationToken>()), Times.Never);
        f.Conversations.Verify(x => x.ListAddedSubjectsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Count_without_leave_approve_permission_is_zero_without_querying_approvals()
    {
        var f = new ProviderFixture();
        f.CurrentUser.Setup(x => x.HasPermission(LeaveInboxSourceProvider.LeaveApprovePermission)).Returns(false);

        var counts = await f.Provider().CountAsync(f.TenantId, f.First.Id, default);

        counts.Should().BeEquivalentTo(new InboxSourceCounts(0, 0, new Dictionary<string, int>()));
        f.Approvals.Verify(x => x.CountActionableAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Pending_over_balance_request_is_a_warning_with_a_fact_and_no_zero_unpaid_row()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        state.Request.ExceedsBalanceByHours = 24m;

        var item = (await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.First.Id, default)).Single();
        var detail = await f.Provider().GetDetailAsync(
            f.TenantId, LeaveInboxKinds.Request, state.Request.Id, f.First.Id, default);

        item.Severity.Should().Be("warning");
        detail!.Facts.Should().ContainSingle().Which.Should().Be(
            new InboxFact("Over balance", "24 h — balance goes negative if approved"));
        detail.ChangeSet.Should().Contain(x => x.Field == "balance");
        detail.ChangeSet.Should().NotContain(x => x.Field == "unpaid_hours");
    }

    [Theory]
    [InlineData(LeaveRequestStatuses.Pending, 0)]
    [InlineData(LeaveRequestStatuses.Approved, 24)]
    public async Task Non_over_balance_or_non_pending_request_has_no_warning_fact(
        string status,
        decimal excess)
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        state.Request.Status = status;
        state.Request.ExceedsBalanceByHours = excess;

        var detail = await f.Provider().GetDetailAsync(
            f.TenantId, LeaveInboxKinds.Request, state.Request.Id, f.First.Id, default);

        detail!.Item.Severity.Should().BeNull();
        detail.Facts.Should().BeNull();
    }

    [Fact]
    public async Task Sent_includes_requests_submitted_on_someones_behalf()
    {
        var f = new ProviderFixture();
        var request = new LeaveRequest
        {
            Id = Guid.NewGuid(), TenantId = f.TenantId, EmployeeId = f.Requester.Id, LeaveTypeId = f.LeaveTypeId, Status = LeaveRequestStatuses.Pending,
            StartAt = At(20, 9), EndAt = At(20, 18), TotalHours = 8m, SubmittedOnBehalfOfBy = f.First.UserId
        };
        f.Approvals.Setup(x => x.ListSubmittedOnBehalfAsync(f.TenantId, f.First.UserId, It.IsAny<CancellationToken>())).ReturnsAsync([request]);
        f.Approvals.Setup(x => x.ListLeaveTypeNamesAsync(f.TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string> { [f.LeaveTypeId] = "Sick Leave" });

        var items = await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.First.Id, default);

        items.Should().ContainSingle(i => i.Id == request.Id && i.Direction == InboxDirections.Sent && i.Title == "Sick Leave - Bala");
    }

    [Fact]
    public async Task A_pending_own_request_names_who_holds_it_so_the_requester_side_places_the_chat_card()
    {
        var f = new ProviderFixture();
        LeaveRequest Own(string status) => new()
        {
            Id = Guid.NewGuid(), TenantId = f.TenantId, EmployeeId = f.Requester.Id, LeaveTypeId = f.LeaveTypeId, Status = status,
            StartAt = At(20, 9), EndAt = At(20, 18), TotalHours = 8m
        };
        var pending = Own(LeaveRequestStatuses.Pending);
        var approved = Own(LeaveRequestStatuses.Approved);
        f.Requests.Setup(x => x.ListOwnAsync(f.TenantId, f.Requester.Id, It.IsAny<LeaveRequestListFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LeaveRequestListRow(pending, "Annual Leave", "AL"), new LeaveRequestListRow(approved, "Annual Leave", "AL")]);
        f.Approvals.Setup(x => x.ListCurrentApproversAsync(f.TenantId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(pending.Id)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid> { [pending.Id] = f.First.Id });

        var items = await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.Requester.Id, default);

        items.Single(i => i.Id == pending.Id).RequestedTo!.Id.Should().Be(f.First.Id);
        items.Single(i => i.Id == approved.Id).RequestedTo.Should().BeNull();
    }

    [Fact]
    public async Task A_member_added_to_the_chat_sees_the_request_but_gets_no_decision_actions()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        f.Conversations.Setup(x => x.ListAddedSubjectsAsync(f.TenantId, f.Second.Id, "leave", It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ItemRef("leave", "request", state.Request.Id)]);

        var asAdded = await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, f.Second.Id, default);
        var asApprover = await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, f.First.Id, default);

        asAdded.Should().NotBeNull();
        asAdded!.Item.AvailableActions.Should().BeEmpty();
        asAdded.ChangeSet.Should().OnlyContain(c => !c.Editable);
        asApprover!.Item.AvailableActions.Select(a => a.Key).Should().Contain(["approve", "reject"]);
        asApprover.ChangeSet.Where(c => c.Editable).Select(c => c.Field).Should().Equal("startAt", "endAt");
    }

    [Fact]
    public async Task Approve_with_changed_dates_goes_through_edited_approval_and_unchanged_dates_through_plain_approval()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        f.Sender.Setup(s => s.Send(It.IsAny<IRequest<Result<LeaveApprovalDecisionResponse>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<LeaveApprovalDecisionResponse>.Success(null!));
        JsonElement Body(DateTimeOffset start, DateTimeOffset end) => JsonSerializer.SerializeToElement(new
        {
            editedPayloadJson = JsonSerializer.Serialize(new { startAt = start, endAt = end })
        });

        await f.Provider().ExecuteActionAsync(f.TenantId, "request", state.Request.Id, "approve", Body(At(18, 9), At(18, 18)), f.First.Id, default);
        await f.Provider().ExecuteActionAsync(f.TenantId, "request", state.Request.Id, "approve", Body(At(18, 13), At(18, 18)), f.First.Id, default);

        f.Sender.Verify(s => s.Send(It.Is<ApproveLeaveRequestCommand>(c => c.RequestId == state.Request.Id), It.IsAny<CancellationToken>()), Times.Once);
        f.Sender.Verify(s => s.Send(It.Is<ApproveEditedLeaveRequestCommand>(c => c.StartAt == At(18, 13)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Without_leave_approve_an_approver_row_neither_lists_nor_decides_through_the_inbox()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        f.CurrentUser.Setup(x => x.HasPermission("leave:approve")).Returns(false);

        var listed = await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.First.Id, default);
        var approve = await f.Provider().ExecuteActionAsync(f.TenantId, "request", state.Request.Id, "approve", null, f.First.Id, default);

        listed.Should().BeEmpty();
        approve.StatusCode.Should().Be(403);
        f.Sender.Invocations.Should().BeEmpty();
        f.Journal.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_the_requester_can_cancel_from_the_inbox_even_with_leave_manage()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        f.CurrentUser.Setup(x => x.HasPermission("leave:manage")).Returns(true);

        var asApprover = await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, f.First.Id, default);
        var asRequester = await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, f.Requester.Id, default);
        var approverCancel = await f.Provider().ExecuteActionAsync(f.TenantId, "request", state.Request.Id, "cancel",
            JsonSerializer.SerializeToElement(new { comment = "no" }), f.First.Id, default);

        asApprover!.Item.AvailableActions.Select(a => a.Key).Should().NotContain("cancel");
        asRequester!.Item.AvailableActions.Select(a => a.Key).Should().Contain("cancel");
        approverCancel.StatusCode.Should().Be(403);
        f.Sender.Invocations.Should().BeEmpty();
        f.Journal.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task A_refused_module_action_writes_no_journal_row()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending));
        f.Sender.Setup(s => s.Send(It.IsAny<RejectLeaveRequestCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<LeaveApprovalDecisionResponse>.Forbidden("You are not an approver for this request."));

        var result = await f.Provider().ExecuteActionAsync(f.TenantId, "request", state.Request.Id, "reject",
            JsonSerializer.SerializeToElement(new { comment = "no" }), f.Second.Id, default);

        result.StatusCode.Should().Be(403);
        f.Journal.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task The_steps_say_who_settled_it_and_who_passed_it_on()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Skipped), (f.Second, LeaveRequestApproverStatuses.Pending));
        async Task<IReadOnlyList<InboxStep>> Steps() =>
            (await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, f.First.Id, default))!.Steps;

        state.Approvers[0].DecidedAt = At(14, 9);
        state.Approvers[1].SequenceOrder = 1;
        (await Steps()).Should().Contain(s => s.Label == "Passed to Chen").And.Contain(s => s.State == InboxStepStates.Current && s.Actor!.Name == "Chen");

        state.Approvers[1].SequenceOrder = 2;
        state.Approvers[1].Status = LeaveRequestApproverStatuses.Approved;
        state.Request.Status = LeaveRequestStatuses.Approved;
        state.Request.ApprovedBy = f.Second.Id;
        (await Steps()).Should().Contain(s => s.Label == "Approved by Chen, no action needed");

        state.Request.ApprovedBy = null;
        state.Request.Status = LeaveRequestStatuses.Rejected;
        state.Approvers[1].Status = LeaveRequestApproverStatuses.Rejected;
        (await Steps()).Should().Contain(s => s.Label == "Rejected by Chen, no action needed");
    }

    [Fact]
    public async Task Everyone_who_can_decide_now_is_a_current_step()
    {
        var f = new ProviderFixture();
        var any = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Pending), (f.Second, LeaveRequestApproverStatuses.Pending));
        var ordered = f.Add(LeaveApprovalModes.InOrder, (f.First, LeaveRequestApproverStatuses.Pending), (f.Second, LeaveRequestApproverStatuses.Pending));
        async Task<int> Current(LeaveApprovalState s) =>
            (await f.Provider().GetDetailAsync(f.TenantId, "request", s.Request.Id, f.Requester.Id, default))!.Steps.Count(x => x.State == InboxStepStates.Current);

        (await Current(any)).Should().Be(2);
        (await Current(ordered)).Should().Be(1);
    }

    [Fact]
    public async Task A_request_settled_by_someone_else_stays_in_the_history_as_settled_by_others()
    {
        var f = new ProviderFixture();
        LeaveApprovalHistoryRow Row(string mine) => new(
            new LeaveRequest { Id = Guid.NewGuid(), EmployeeId = f.Requester.Id, Status = LeaveRequestStatuses.Approved }, "Bala", "Annual Leave", mine, At(14, 9), null);
        var settled = Row(LeaveRequestApproverStatuses.Skipped);
        var mine = Row(LeaveRequestApproverStatuses.Approved);
        f.Approvals.Setup(x => x.ListApprovalHistoryAsync(f.TenantId, f.First.Id, It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([settled, mine]);

        var items = await f.Provider().ListAsync(f.TenantId, new InboxQuery(), f.First.Id, default);

        items.Single(i => i.Id == settled.Request.Id).SettledByOthers.Should().BeTrue();
        items.Single(i => i.Id == mine.Request.Id).SettledByOthers.Should().BeFalse();
    }

    // ---- revert -----------------------------------------------------------------------------

    [Fact]
    public async Task Inform_others_is_offered_to_the_approver_only_after_the_final_approval()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.InOrder, (f.First, LeaveRequestApproverStatuses.Approved), (f.Second, LeaveRequestApproverStatuses.Pending));
        async Task<bool> Offered(Employee who) => (await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, who.Id, default))!
            .Item.AvailableActions.Any(a => a.Key == LeaveInboxActions.InformOthers);

        (await Offered(f.First)).Should().BeFalse("the second approver still has to decide");
        state.Request.Status = LeaveRequestStatuses.Approved;
        state.Approvers[1].Status = LeaveRequestApproverStatuses.Approved;

        (await Offered(f.First)).Should().BeTrue();
        (await Offered(f.Second)).Should().BeTrue();
        (await Offered(f.Requester)).Should().BeFalse("the person who is away does not decide who hears about it");
    }

    [Fact]
    public async Task The_person_who_is_away_sees_who_was_told()
    {
        var f = new ProviderFixture();
        var state = f.Add(LeaveApprovalModes.AnyOne, (f.First, LeaveRequestApproverStatuses.Approved));
        state.Request.Status = LeaveRequestStatuses.Approved;
        f.Informed.Setup(x => x.ListAsync(f.TenantId, state.Request.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LeaveRequestInformedPerson { EmployeeId = f.Second.Id, LeaveRequestId = state.Request.Id }]);

        var detail = await f.Provider().GetDetailAsync(f.TenantId, "request", state.Request.Id, f.Requester.Id, default);

        detail!.Facts.Should().ContainSingle(x => x.Label == "People told" && x.Value == "Chen");
    }

    private sealed class RevertFixture
    {
        public Guid TenantId { get; } = Guid.NewGuid();
        public Employee Requester { get; }
        public Employee Approver { get; }
        public LeaveApprovalState State { get; }
        public Mock<ILeaveApprovalRepository> Approvals { get; } = new();
        public InMemoryInboxDecisionJournal Journal { get; } = new();
        public FakeDateTimeProvider Clock { get; } = new() { UtcNow = At(15, 9) };
        public List<LeaveBalanceAudit> Audits { get; } = new();
        public Mock<ITimeOffInformNotifier> Informed { get; } = new();
        public bool CanApprove { get; set; } = true;
        public Mock<INotificationDispatcher> Notifications { get; } = new();
        /// <summary>Task 37: every inbox header the reverter staged.</summary>
        public List<ONEVO.Application.Features.Inbox.Contracts.InboxEntryState> StagedHeaders { get; } = new();

        public Mock<ILeaveApproverUpdates> Updates { get; } = new();

        public RevertFixture(decimal totalHours = 160m, string mode = LeaveApprovalModes.AnyOne, params Guid[] others)
        {
            Requester = new Employee { Id = Guid.NewGuid(), TenantId = TenantId, UserId = Guid.NewGuid(), FirstName = "Bala" };
            Approver = new Employee { Id = Guid.NewGuid(), TenantId = TenantId, FirstName = "Anu" };
            var requestId = Guid.NewGuid();
            State = LeaveInboxTests.State(Requester, new LeaveEntitlement { TotalHours = totalHours, PendingHours = 8m }, Guid.NewGuid(),
                mode, [LeaveInboxTests.Approver(requestId, Approver.Id, 1), .. others.Select((id, i) => LeaveInboxTests.Approver(requestId, id, i + 2))]);
            Approvals.Setup(x => x.GetStateAsync(TenantId, State.Request.Id, It.IsAny<CancellationToken>())).ReturnsAsync(State);
            Approvals.Setup(x => x.ListBalanceAuditsSinceAsync(TenantId, Requester.Id, State.Request.LeaveTypeId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
            Approvals.Setup(x => x.AddBalanceAuditAsync(It.IsAny<LeaveBalanceAudit>(), It.IsAny<CancellationToken>()))
                .Callback((LeaveBalanceAudit a, CancellationToken _) => Audits.Add(a)).Returns(Task.CompletedTask);
        }

        /// <summary>Applies a decision to the state the way the module would, and journals it with before/after.</summary>
        public void Decide(string action, Action<LeaveApprovalState> apply)
        {
            var before = LeaveDecisionSnapshot.Of(State).ToJson();
            apply(State);
            Journal.Add(TenantId, new ItemRef("leave", "request", State.Request.Id), action, Approver.Id, Clock.UtcNow.AddMinutes(-5),
                LeaveDecisionSnapshot.Of(State).ToJson()).BeforeJson = before;
        }

        public LeaveDecisionReverter Reverter()
        {
            var currentUser = new Mock<ICurrentUser>();
            currentUser.Setup(x => x.HasPermission("leave:approve")).Returns(CanApprove);
            return new LeaveDecisionReverter(Journal, new FakeUnitOfWork(), Clock, Approvals.Object,
                new LeaveRequestRangeEditor(currentUser.Object, Clock, Approvals.Object, null!, new LeaveRequestDayAllocationBuilder()), currentUser.Object,
                Notifications.Object, InboxSync(), Informed.Object, Updates.Object);
        }

        private ONEVO.Application.Features.Leave.Inbox.LeaveInboxEntrySync InboxSync()
        {
            var store = new Mock<ONEVO.Application.Features.Inbox.Contracts.IInboxEntryStore>();
            store.Setup(s => s.StageAsync(It.IsAny<ONEVO.Application.Features.Inbox.Contracts.InboxEntryState>(), It.IsAny<CancellationToken>()))
                .Callback<ONEVO.Application.Features.Inbox.Contracts.InboxEntryState, CancellationToken>((h, _) => StagedHeaders.Add(h))
                .Returns(Task.CompletedTask);
            return new ONEVO.Application.Features.Leave.Inbox.LeaveInboxEntrySync(store.Object, Approvals.Object);
        }

        public Task<Result<InboxActionResult>> Revert()
            => Reverter().RevertAsync(TenantId, new ItemRef("leave", "request", State.Request.Id), Approver.Id, null, default);
    }

    private static void Approve(LeaveApprovalState s)
    {
        s.Approvers[0].Status = LeaveRequestApproverStatuses.Approved;
        s.Request.Status = LeaveRequestStatuses.Approved;
        s.Entitlement!.PendingHours -= 8m;
        s.Entitlement.UsedHours += 8m;
    }

    [Fact]
    public async Task Undoing_an_approval_puts_the_request_back_to_pending_and_the_hours_back_to_reserved()
    {
        var f = new RevertFixture();
        f.Decide(LeaveInboxActions.Approve, Approve);

        var result = await f.Revert();

        result.IsSuccess.Should().BeTrue(result.Error);
        f.State.Request.Status.Should().Be(LeaveRequestStatuses.Pending);
        f.State.Approvers[0].Status.Should().Be(LeaveRequestApproverStatuses.Pending);
        (f.State.Entitlement!.UsedHours, f.State.Entitlement.PendingHours).Should().Be((0m, 8m));
        f.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Adjustment);
        f.Approvals.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        // Task 37: the header goes back to pending with the approver able to act again, in the same save.
        var header = f.StagedHeaders.Should().ContainSingle().Subject;
        header.Status.Should().Be(ONEVO.Domain.Features.Inbox.Entities.InboxEntryStatuses.Pending);
        header.Assignees.Should().Contain(a => a.Status == ONEVO.Domain.Features.Inbox.Entities.InboxEntryAssigneeStatuses.Pending);
    }

    [Fact]
    public async Task Undoing_a_final_decision_tells_the_employee_their_request_is_pending_again_in_the_same_save()
    {
        var f = new RevertFixture();
        f.Decide(LeaveInboxActions.Approve, Approve);
        var calls = new List<string>();
        f.Notifications.Setup(n => n.SendTemplatedAsync(f.TenantId, f.Requester.UserId, LeaveDecisionReverter.UndoneTemplate,
                It.IsAny<IReadOnlyDictionary<string, string>>(), "inbox:leave:request", f.State.Request.Id, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("notify")).Returns(Task.CompletedTask);
        f.Approvals.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => calls.Add("save")).Returns(Task.CompletedTask);

        (await f.Revert()).IsSuccess.Should().BeTrue();

        calls.Should().Equal("notify", "save");
        f.Informed.Verify(x => x.TellAboutChangeAsync(f.State.Request, f.Requester, TimeOffChange.Unconfirmed, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Undoing_a_step_the_employee_was_never_told_about_sends_nothing()
    {
        var f = new RevertFixture();
        f.Decide(LeaveInboxActions.Approve, s => s.Approvers[0].Status = LeaveRequestApproverStatuses.Approved); // one of several steps

        (await f.Revert()).IsSuccess.Should().BeTrue();

        f.Notifications.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task Undoing_an_approval_asks_the_approvers_it_had_settled_for_again()
    {
        var other = Guid.NewGuid();
        var f = new RevertFixture(others: other);
        f.Decide(LeaveInboxActions.Approve, s =>
        {
            Approve(s);
            s.Approvers[1].Status = LeaveRequestApproverStatuses.Skipped;
        });

        (await f.Revert()).IsSuccess.Should().BeTrue();

        f.State.Approvers[1].Status.Should().Be(LeaveRequestApproverStatuses.Pending);
        f.Updates.Verify(x => x.AskAsync(It.IsAny<LeaveApprovalState>(), other, It.IsAny<CancellationToken>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Once);
        f.Updates.Verify(x => x.AskAsync(It.IsAny<LeaveApprovalState>(), f.Approver.Id, It.IsAny<CancellationToken>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task A_step_cannot_be_undone_after_another_approver_acted_on_the_request()
    {
        var f = new RevertFixture(mode: LeaveApprovalModes.AllMustApprove, others: [Guid.NewGuid(), Guid.NewGuid()]);
        f.Decide(LeaveInboxActions.Approve, s => s.Approvers[0].Status = LeaveRequestApproverStatuses.Approved);
        f.State.Approvers[1].Status = LeaveRequestApproverStatuses.Approved; // from the Time off list, so not in the journal

        var result = await f.Revert();

        result.Error.Should().Be(LeaveDecisionReverter.ChangedSince);
        f.State.Approvers[1].Status.Should().Be(LeaveRequestApproverStatuses.Approved);
    }

    [Fact]
    public async Task Someone_who_lost_leave_approve_cannot_undo_their_decision()
    {
        var f = new RevertFixture();
        f.Decide(LeaveInboxActions.Approve, Approve);
        f.CanApprove = false;

        var result = await f.Revert();

        result.StatusCode.Should().Be(403);
        f.State.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
    }

    [Fact]
    public async Task An_approval_cannot_be_undone_once_the_leave_has_started()
    {
        var f = new RevertFixture();
        f.Decide(LeaveInboxActions.Approve, Approve);
        f.State.Request.StartAt = f.Clock.UtcNow.AddMinutes(-1);

        var result = await f.Revert();

        result.StatusCode.Should().Be(409);
        result.Error.Should().Be(LeaveDecisionReverter.AlreadyStarted);
        f.State.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
    }

    [Fact]
    public async Task An_approval_cannot_be_undone_after_the_entitlement_was_recalculated()
    {
        var f = new RevertFixture();
        f.Decide(LeaveInboxActions.Approve, Approve);
        f.Approvals.Setup(x => x.ListBalanceAuditsSinceAsync(f.TenantId, f.Requester.Id, f.State.Request.LeaveTypeId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LeaveBalanceAudit { ChangeType = LeaveBalanceChangeTypes.Accrual }]);

        (await f.Revert()).Error.Should().Be(LeaveDecisionReverter.BalanceChanged);
    }

    [Fact]
    public async Task A_rejection_cannot_be_undone_when_the_balance_no_longer_covers_the_request()
    {
        var f = new RevertFixture(totalHours: 8m);
        f.Decide(LeaveInboxActions.Reject, s =>
        {
            s.Approvers[0].Status = LeaveRequestApproverStatuses.Rejected;
            s.Request.Status = LeaveRequestStatuses.Rejected;
            s.Entitlement!.PendingHours -= 8m;
        });
        f.State.Entitlement!.UsedHours = 4m; // another leave was approved since

        var result = await f.Revert();

        result.StatusCode.Should().Be(409);
        result.Error.Should().Contain("can no longer cover");
    }

    // ---- person case history ------------------------------------------------------------------

    private static readonly DateTimeOffset HistoryFrom = new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset HistoryTo = new(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);

    private static LeaveRequest Own(ProviderFixture f, string status) => new()
    {
        Id = Guid.NewGuid(), TenantId = f.TenantId, EmployeeId = f.Requester.Id, LeaveTypeId = f.LeaveTypeId,
        StartAt = At(18, 9), EndAt = At(18, 18), TotalHours = 8m, Status = status, CreatedAt = At(10, 9),
    };

    private static void History(ProviderFixture f, IReadOnlyList<LeaveRequest> requests, Guid? approverOfAll = null)
    {
        f.Requests.Setup(x => x.ListOwnAsync(f.TenantId, f.Requester.Id,
                It.Is<LeaveRequestListFilter>(l => l.CreatedFrom == HistoryFrom && l.CreatedTo == HistoryTo), It.IsAny<CancellationToken>()))
            .ReturnsAsync(requests.Select(r => new LeaveRequestListRow(r, "Annual Leave", "AL")).ToList());
        f.Requests.Setup(x => x.ListApproverEmployeeIdsAsync(f.TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(requests.ToDictionary(r => r.Id, r => (IReadOnlyList<Guid>)(approverOfAll is { } a ? [a] : [])));
    }

    [Fact]
    public async Task ListPersonCases_ReturnsAllStatusesInRange()
    {
        var f = new ProviderFixture();
        History(f, [Own(f, "pending"), Own(f, "approved"), Own(f, "rejected"), Own(f, "cancelled")]);

        var rows = await f.Provider().ListPersonCasesAsync(f.TenantId, f.Requester.Id, InboxCategories.Request, HistoryFrom, HistoryTo, f.First.Id, default);

        rows.Select(r => r.Item.Status).Should().BeEquivalentTo("pending", "approved", "rejected", "cancelled");
        rows.Should().OnlyContain(r => r.Item.Direction == InboxDirections.Info && r.Item.AvailableActions.Count == 0);
    }

    [Fact]
    public async Task ListPersonCases_AlertCategoryReturnsEmpty()
    {
        var f = new ProviderFixture();
        History(f, [Own(f, "pending")]);

        (await f.Provider().ListPersonCasesAsync(f.TenantId, f.Requester.Id, InboxCategories.Alert, HistoryFrom, HistoryTo, f.First.Id, default))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task ListPersonCases_CanOpenTrueForApprover_FalseForUninvolved()
    {
        var f = new ProviderFixture();
        History(f, [Own(f, "approved")], approverOfAll: f.First.Id);

        var asApprover = await f.Provider().ListPersonCasesAsync(f.TenantId, f.Requester.Id, InboxCategories.Request, HistoryFrom, HistoryTo, f.First.Id, default);
        var asUninvolved = await f.Provider().ListPersonCasesAsync(f.TenantId, f.Requester.Id, InboxCategories.Request, HistoryFrom, HistoryTo, f.Second.Id, default);

        asApprover.Single().CanOpen.Should().BeTrue();
        asUninvolved.Single().CanOpen.Should().BeFalse();
    }

    [Fact]
    public async Task ListPersonCases_PendingRequestsStayLive()
    {
        var f = new ProviderFixture();
        History(f, [Own(f, "pending"), Own(f, "approved")]);

        var rows = await f.Provider().ListPersonCasesAsync(f.TenantId, f.Requester.Id, InboxCategories.Request, HistoryFrom, HistoryTo, f.First.Id, default);

        rows.Single(r => r.Item.Status == "pending").Item.IsPending.Should().BeTrue();
        rows.Single(r => r.Item.Status == "approved").Item.IsPending.Should().BeFalse();
    }
}
