using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Leave.Approval.Commands;
using ONEVO.Application.Features.Leave.Approval.Options;
using ONEVO.Application.Features.Leave.Approval.OutboxHandlers;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Approval.Services;
using ONEVO.Application.Features.Leave.Inbox;
using ONEVO.Domain.Features.Inbox.Entities;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Application.Features.Conversations.Contracts;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Approval;

public class LeaveApprovalDecisionServiceTests
{
    [Fact]
    public async Task ApproveAsync_WhenRequestAlreadyFinal_ReturnsConflict()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved);
        var result = await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None);
        result.StatusCode.Should().Be(409);
        result.Error.Should().Contain("already been approved or rejected");
    }

    [Fact]
    public async Task ApproveAsync_WhenCurrentEmployeeIsNotAssigned_ReturnsForbidden()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, otherApprover: true);
        var result = await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None);
        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task ApproveAsync_WhenSelfApprovalDisabledAndApproverIsEmployee_ReturnsConflict()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, selfApprove: true);
        var result = await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None);
        result.StatusCode.Should().Be(409);
        result.Error.Should().Contain("cannot approve your own time off");
    }

    [Fact]
    public async Task ApproveAsync_InCompanyBlackout_StillApproves_AndReturnsTheBlackoutWarning()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending);
        harness.Blackouts.Setup(x => x.FindMatchingAsync(
                It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), harness.Request.LeaveTypeId,
                It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ONEVO.Domain.Features.Leave.Blackout.Entities.LeaveBlackoutPeriod
            {
                Id = Guid.NewGuid(), Name = "Audit week", IsActive = true,
                StartDate = new DateOnly(2026, 8, 1), EndDate = new DateOnly(2026, 8, 31)
            }]);

        var result = await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
        result.Value!.CurrentWarnings.Should().ContainSingle(w => w.Code == "company_blackout");
    }

    [Fact]
    public async Task ApproveAsync_WhenAnyOneApproves_MovesPaidHoursFromPendingToUsed()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, paidHours: 3m, pendingHours: 3m, usedHours: 5m);
        var result = await harness.Sut.ApproveAsync(harness.Request.Id, "ok", CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Entitlement.PendingHours.Should().Be(0m);
        harness.Entitlement.UsedHours.Should().Be(8m);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
        harness.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Deduction);
    }

    [Fact]
    public async Task Approval_mode_none_auto_approves_and_moves_pending_hours_to_used_without_an_approver()
    {
        var harness = Harness.Create(
            LeaveRequestStatuses.Pending,
            paidHours: 8m,
            pendingHours: 8m,
            usedHours: 5m,
            approvalMode: LeaveApprovalModes.None);

        var result = await harness.Sut.FinalizeNoApprovalAsync(harness.Request.Id, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
        harness.Request.ApprovedBy.Should().BeNull();
        harness.Entitlement.PendingHours.Should().Be(0m);
        harness.Entitlement.UsedHours.Should().Be(13m);
        harness.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Deduction
            && a.HoursChanged == -8m);
    }

    [Fact]
    public async Task HandOver_skips_the_callers_step_and_gives_the_same_place_in_the_order_to_the_picked_person()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending);
        var target = Guid.NewGuid();

        var result = await harness.Sut.HandOverAsync(harness.Request.Id, target, " Out next week ", CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        harness.Approver.Status.Should().Be(LeaveRequestApproverStatuses.Skipped);
        harness.Approver.Comment.Should().Be("Out next week");
        harness.AddedApprovers.Should().ContainSingle(a => a.ApproverEmployeeId == target
            && a.Status == LeaveRequestApproverStatuses.Pending && a.SequenceOrder == harness.Approver.SequenceOrder);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Pending);
    }

    [Fact]
    public async Task HandOver_refuses_the_requester_and_someone_already_on_the_request()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending);

        var toRequester = await harness.Sut.HandOverAsync(harness.Request.Id, harness.Request.EmployeeId, null, CancellationToken.None);
        var toSelf = await harness.Sut.HandOverAsync(harness.Request.Id, harness.Approver.ApproverEmployeeId, null, CancellationToken.None);

        toRequester.StatusCode.Should().Be(409);
        toSelf.StatusCode.Should().Be(409);
        harness.AddedApprovers.Should().BeEmpty();
        harness.Approver.Status.Should().Be(LeaveRequestApproverStatuses.Pending);
    }

    [Fact]
    public async Task RejectAsync_ReleasesPendingPaidHoursWithoutUsedDeduction()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, paidHours: 2m, pendingHours: 2m, usedHours: 4m);
        var result = await harness.Sut.RejectAsync(harness.Request.Id, "coverage", CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Entitlement.PendingHours.Should().Be(0m);
        harness.Entitlement.UsedHours.Should().Be(4m);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Rejected);
        harness.Audits.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeDecision_ApprovedToRejected_GivesTheUsedHoursBack()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, paidHours: 8m, pendingHours: 0m, usedHours: 8m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Approved;
        harness.Request.ApprovedBy = harness.Employee.Id;

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "reject", "Team is short that week", CancellationToken.None);
        harness.VerifyTold(ONEVO.Application.Features.Leave.Informing.TimeOffChange.Cancelled);
        result.Value!.CanInformOthers.Should().BeFalse();

        result.IsSuccess.Should().BeTrue();
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Rejected);
        harness.Request.ApprovedBy.Should().BeNull();
        harness.Approver.Status.Should().Be(LeaveRequestApproverStatuses.Rejected);
        harness.Approver.Comment.Should().Be("Changed from approved: Team is short that week");
        harness.Entitlement.UsedHours.Should().Be(0m);
        harness.Entitlement.PendingHours.Should().Be(0m);
        harness.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Adjustment && a.HoursChanged == 8m);
    }

    [Fact]
    public async Task Approving_DoesNotOfferToInformOthers_WhenTheCallerWouldBeRefused()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Rejected, paidHours: 8m, pendingHours: 0m, usedHours: 4m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Rejected;
        harness.CurrentUser.Setup(x => x.HasPermission(It.IsAny<string>())).Returns(false);

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "approve", null, CancellationToken.None);

        result.Value!.Status.Should().Be(LeaveRequestStatuses.Approved);
        result.Value.CanInformOthers.Should().BeFalse();
    }

    [Fact]
    public async Task ChangeDecision_RejectedToApproved_DeductsTheHoursAgain()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Rejected, paidHours: 8m, pendingHours: 0m, usedHours: 4m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Rejected;

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "approve", null, CancellationToken.None);
        harness.VerifyTold(ONEVO.Application.Features.Leave.Informing.TimeOffChange.Confirmed);
        result.Value!.CanInformOthers.Should().BeTrue();

        result.IsSuccess.Should().BeTrue();
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
        harness.Request.ApprovedBy.Should().Be(harness.Employee.Id);
        harness.Approver.Status.Should().Be(LeaveRequestApproverStatuses.Approved);
        harness.Approver.Comment.Should().Be("Changed from rejected");
        harness.Entitlement.UsedHours.Should().Be(12m);
        harness.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Deduction && a.HoursChanged == -8m);
    }

    [Fact]
    public async Task ChangeDecision_RejectedToApproved_WhenBalanceNoLongerCoversIt_AllowsNegativeBalance()
    {
        // Entitlement is 20h; 15h already used, so 8h no longer fits.
        var harness = Harness.Create(LeaveRequestStatuses.Rejected, paidHours: 8m, pendingHours: 0m, usedHours: 15m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Rejected;

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "approve", null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
        harness.Entitlement.UsedHours.Should().Be(23m);
        result.Value!.RemainingHours.Should().BeNegative();
    }

    [Fact]
    public async Task ChangeDecision_AfterTheLeaveStarted_ReturnsConflict()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, paidHours: 8m, pendingHours: 0m, usedHours: 8m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Approved;
        harness.Request.ApprovedBy = harness.Employee.Id;
        harness.Request.StartAt = new DateTimeOffset(2026, 8, 22, 9, 0, 0, TimeSpan.Zero);

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "reject", "Too late", CancellationToken.None);

        result.StatusCode.Should().Be(409);
        result.Error.Should().Contain("already started");
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
    }

    [Fact]
    public async Task ChangeDecision_WhenSomeoneElseDecided_ReturnsForbidden()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, otherApprover: true, paidHours: 8m, pendingHours: 0m, usedHours: 8m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Approved;
        harness.Request.ApprovedBy = harness.Approver.ApproverEmployeeId;

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "reject", "Not mine", CancellationToken.None);

        result.StatusCode.Should().Be(403);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
    }

    [Fact]
    public async Task ChangeDecision_ToTheSameDecision_ReturnsConflict()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, paidHours: 8m, pendingHours: 0m, usedHours: 8m);
        harness.Approver.Status = LeaveRequestApproverStatuses.Approved;
        harness.Request.ApprovedBy = harness.Employee.Id;

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "approve", null, CancellationToken.None);

        result.StatusCode.Should().Be(409);
        harness.Entitlement.UsedHours.Should().Be(8m);
    }

    // Task 37: each write path stages the inbox header before its save; removing a stage call fails these.
    [Fact]
    public async Task Approve_stages_an_approved_header_where_nobody_must_act()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, paidHours: 3m, pendingHours: 3m, usedHours: 5m);

        (await harness.Sut.ApproveAsync(harness.Request.Id, "ok", CancellationToken.None)).IsSuccess.Should().BeTrue();

        var header = harness.StagedHeaders.Should().ContainSingle().Subject;
        header.Status.Should().Be(InboxEntryStatuses.Approved);
        header.SubjectId.Should().Be(harness.Request.Id);
        header.Assignees.Should().NotContain(a => a.Status == InboxEntryAssigneeStatuses.Pending);
    }

    [Fact]
    public async Task Reject_stages_a_rejected_header()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, paidHours: 2m, pendingHours: 2m, usedHours: 4m);

        (await harness.Sut.RejectAsync(harness.Request.Id, "coverage", CancellationToken.None)).IsSuccess.Should().BeTrue();

        harness.StagedHeaders.Should().ContainSingle().Which.Status.Should().Be(InboxEntryStatuses.Rejected);
    }

    [Fact]
    public async Task HandOver_stages_the_picked_person_as_must_act_and_the_caller_as_skipped()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending);
        var target = Guid.NewGuid();

        (await harness.Sut.HandOverAsync(harness.Request.Id, target, null, CancellationToken.None)).IsSuccess.Should().BeTrue();

        var header = harness.StagedHeaders.Should().ContainSingle().Subject;
        header.Status.Should().Be(InboxEntryStatuses.Pending);
        header.Assignees.Should().Contain(new InboxEntryAssigneeState(target, InboxEntryAssigneeStatuses.Pending, harness.Approver.SequenceOrder));
        header.Assignees.Single(a => a.EmployeeId == harness.Approver.ApproverEmployeeId).Status.Should().Be(InboxEntryAssigneeStatuses.Skipped);
    }

    [Fact]
    public async Task One_approval_settles_the_others_bells_and_refreshes_their_screens_without_a_new_notification()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending);
        var other = harness.AddApprover(2);

        (await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None)).IsSuccess.Should().BeTrue();

        other.Status.Should().Be(LeaveRequestApproverStatuses.Skipped);
        var bell = harness.Bell(other);
        (bell.Title, bell.IsRead).Should().Be(("Approved by Mgr One", true));
        bell.Body.Should().Be("Priya Nair's Annual Leave, 2026-09-14 to 2026-09-14. No action needed.");
        harness.Refreshed.Should().BeEquivalentTo([harness.Employee.Id, other.ApproverEmployeeId, harness.Request.EmployeeId]);
        harness.VerifyAsked(0);
    }

    [Fact]
    public async Task A_rejection_settles_the_others_bells_too()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, approvalMode: LeaveApprovalModes.AllMustApprove);
        var other = harness.AddApprover(2);

        await harness.Sut.RejectAsync(harness.Request.Id, "No cover", CancellationToken.None);

        harness.Bell(other).Title.Should().Be("Rejected by Mgr One");
    }

    [Fact]
    public async Task All_must_approve_leaves_the_others_waiting_does_not_ask_them_twice_and_marks_the_request_changed()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, approvalMode: LeaveApprovalModes.AllMustApprove);
        var other = harness.AddApprover(2);

        await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None);

        harness.Request.Status.Should().Be(LeaveRequestStatuses.Pending);
        harness.Request.UpdatedAt.Should().NotBeNull("a simultaneous approval has to collide with this one");
        harness.Bell(other).IsRead.Should().BeFalse();
        harness.Refreshed.Should().Contain(other.ApproverEmployeeId);
        harness.VerifyAsked(0);
    }

    [Fact]
    public async Task In_order_asks_the_next_approver_when_it_is_their_turn()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, approvalMode: LeaveApprovalModes.InOrder);
        harness.AddApprover(2);
        harness.AddApprover(3);

        await harness.Sut.ApproveAsync(harness.Request.Id, null, CancellationToken.None);

        harness.VerifyAsked(1);
    }

    [Fact]
    public async Task Changing_a_rejection_asks_the_waiting_approvers_again_but_not_someone_who_passed_it_on()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Rejected, approvalMode: LeaveApprovalModes.AllMustApprove);
        var rejectedAt = new DateTimeOffset(2026, 8, 22, 9, 0, 0, TimeSpan.Zero);
        harness.Approver.Status = LeaveRequestApproverStatuses.Rejected;
        harness.Approver.DecidedAt = rejectedAt;
        var passedOn = harness.AddApprover(1, LeaveRequestApproverStatuses.Skipped, rejectedAt.AddHours(-1));
        var waiting = harness.AddApprover(2, LeaveRequestApproverStatuses.Skipped, rejectedAt);

        var result = await harness.Sut.ChangeDecisionAsync(harness.Request.Id, "approve", null, CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Pending);
        passedOn.Status.Should().Be(LeaveRequestApproverStatuses.Skipped);
        waiting.Status.Should().Be(LeaveRequestApproverStatuses.Pending);
        harness.VerifyAsked(1);
    }

    [Fact]
    public async Task NotifySubmitted_tells_every_actionable_approver_but_not_later_in_order_ones()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, otherApprover: true);
        var first = NewApprover(harness, sequence: 1);
        var second = NewApprover(harness, sequence: 2);
        var state = State(harness, LeaveApprovalModes.InOrder, [first, second]);

        await harness.Sut.NotifySubmittedAsync(state, default);

        harness.Notifications.Verify(x => x.SendTemplatedAsync(
            harness.Request.TenantId, It.IsAny<Guid>(), "leave_request_submitted",
            It.Is<IReadOnlyDictionary<string, string>>(p => p["employeeName"] == "Priya Nair" && p["leaveTypeName"] == "Annual Leave"),
            "inbox:leave:request", harness.Request.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NotifySubmitted_any_one_mode_tells_every_approver_but_never_the_employee_on_leave()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, otherApprover: true);
        var a = NewApprover(harness, sequence: 1);
        var b = NewApprover(harness, sequence: 1);
        var subject = NewApprover(harness, sequence: 1, employeeId: harness.Request.EmployeeId);

        await harness.Sut.NotifySubmittedAsync(State(harness, LeaveApprovalModes.AnyOne, [a, b, subject]), default);

        harness.Notifications.Verify(x => x.SendTemplatedAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), "leave_request_submitted", It.IsAny<IReadOnlyDictionary<string, string>>(),
            It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private static LeaveRequestApprover NewApprover(Harness harness, int sequence, Guid? employeeId = null) => new()
    {
        Id = Guid.NewGuid(), TenantId = harness.Request.TenantId, LeaveRequestId = harness.Request.Id,
        ApproverEmployeeId = employeeId ?? Guid.NewGuid(), SequenceOrder = sequence, Status = LeaveRequestApproverStatuses.Pending
    };

    private static LeaveApprovalState State(Harness harness, string mode, IReadOnlyList<LeaveRequestApprover> approvers) =>
        new(harness.Request, harness.Entitlement,
            new Employee { Id = harness.Request.EmployeeId, TenantId = harness.Request.TenantId, UserId = Guid.NewGuid(), FirstName = "Priya", LastName = "Nair", HireDate = new DateOnly(2024, 1, 1) },
            "Annual Leave", "AL", mode, approvers);

    private sealed class Harness
    {
        public Mock<ICurrentUser> CurrentUser { get; } = new();
        public LeaveRequest Request { get; }
        public LeaveRequestApprover Approver { get; }
        public LeaveEntitlement Entitlement { get; }
        public Employee Employee { get; }
        public List<LeaveBalanceAudit> Audits { get; } = [];
        public List<LeaveRequestApprover> AddedApprovers { get; } = [];
        /// <summary>Task 37: every inbox header the service staged, in order.</summary>
        public List<InboxEntryState> StagedHeaders { get; } = [];
        public Mock<ONEVO.Application.Features.Leave.Blackout.Services.ILeaveBlackoutWarningService> Blackouts { get; } = new();
        public LeaveApprovalDecisionService Sut { get; }
        public Mock<INotificationDispatcher> Notifications { get; } = new();

        private IInboxEntryStore InboxStore()
        {
            var store = new Mock<IInboxEntryStore>();
            store.Setup(s => s.StageAsync(It.IsAny<InboxEntryState>(), It.IsAny<CancellationToken>()))
                .Callback<InboxEntryState, CancellationToken>((h, _) => StagedHeaders.Add(h))
                .Returns(Task.CompletedTask);
            return store.Object;
        }

        private Harness(
            string status,
            bool otherApprover,
            bool selfApprove,
            decimal paidHours,
            decimal pendingHours,
            decimal usedHours,
            string approvalMode)
        {
            var tenantId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            Employee = new Employee
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                UserId = userId,
                FirstName = "Mgr",
                LastName = "One",
                EmployeeNumber = "M1",
                HireDate = new DateOnly(2020, 1, 1)
            };
            var subjectId = selfApprove ? Employee.Id : Guid.NewGuid();
            Request = new LeaveRequest
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                EmployeeId = subjectId,
                LeaveTypeId = Guid.NewGuid(),
                StartAt = new DateTimeOffset(2026, 9, 14, 9, 0, 0, TimeSpan.Zero),
                EndAt = new DateTimeOffset(2026, 9, 14, 18, 0, 0, TimeSpan.Zero),
                TotalHours = paidHours,
                PaidHours = paidHours,
                UnpaidHours = 0m,
                Status = status
            };
            Approver = new LeaveRequestApprover
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                LeaveRequestId = Request.Id,
                ApproverEmployeeId = otherApprover ? Guid.NewGuid() : Employee.Id,
                SequenceOrder = 1,
                Status = LeaveRequestApproverStatuses.Pending
            };
            Entitlement = new LeaveEntitlement
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                EmployeeId = Request.EmployeeId,
                LeaveTypeId = Request.LeaveTypeId,
                Year = 2026,
                TotalHours = 20m,
                UsedHours = usedHours,
                PendingHours = pendingHours,
                CarriedForwardHours = 0m,
                Source = LeaveEntitlementSources.Auto
            };

            var currentUser = CurrentUser;
            currentUser.Setup(x => x.HasPermission("leave:approve")).Returns(true);
            currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
            currentUser.SetupGet(x => x.TenantId).Returns(tenantId);
            currentUser.SetupGet(x => x.UserId).Returns(userId);
            var clock = new Mock<IDateTimeProvider>();
            clock.SetupGet(x => x.UtcNow).Returns(new DateTimeOffset(2026, 8, 22, 10, 0, 0, TimeSpan.Zero));
            var employees = new Mock<IEmployeeRepository>();
            employees.Setup(x => x.ListByIdsAsync(tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) => ids.ToDictionary(
                    id => id, id => id == Employee.Id ? Employee : new Employee { Id = id, UserId = id, FirstName = "Other" }));
            employees.Setup(x => x.GetByUserIdAsync(tenantId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(Employee);
            employees.Setup(x => x.GetByIdAsync(tenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns((Guid _, Guid id, CancellationToken _) => Task.FromResult<Employee?>(new Employee
                {
                    Id = id,
                    UserId = Guid.NewGuid(),
                    TenantId = tenantId,
                    FirstName = "A",
                    LastName = "B",
                    EmployeeNumber = "A1",
                    HireDate = new DateOnly(2020, 1, 1)
                }));

            var repo = new Mock<ILeaveApprovalRepository>();
            repo.Setup(x => x.GetStateAsync(tenantId, Request.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new LeaveApprovalState(
                    Request, Entitlement, new Employee
                    {
                        Id = Request.EmployeeId,
                        TenantId = tenantId,
                        UserId = Guid.NewGuid(),
                        FirstName = "Priya",
                        LastName = "Nair",
                        HireDate = new DateOnly(2024, 1, 1)
                    },
                    "Annual Leave", "AL", approvalMode,
                    approvalMode == LeaveApprovalModes.None ? [] : [Approver, .. Others]));
            repo.Setup(x => x.AddBalanceAuditAsync(It.IsAny<LeaveBalanceAudit>(), It.IsAny<CancellationToken>()))
                .Callback<LeaveBalanceAudit, CancellationToken>((a, _) => Audits.Add(a))
                .Returns(Task.CompletedTask);
            repo.Setup(x => x.AreAvailableFileRecordsAsync(tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            repo.Setup(x => x.AddApproverAsync(It.IsAny<LeaveRequestApprover>(), It.IsAny<CancellationToken>()))
                .Callback<LeaveRequestApprover, CancellationToken>((a, _) => AddedApprovers.Add(a))
                .Returns(Task.CompletedTask);
            repo.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

            var outbox = new Mock<IOutboxWriter>();
            outbox.Setup(x => x.EnqueueAsync(
                    It.IsAny<string>(),
                    It.IsAny<LeaveRequestApprovedPayload>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            outbox.Setup(x => x.EnqueueAsync(
                    It.IsAny<string>(),
                    It.IsAny<LeaveRequestRejectedPayload>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            var notifications = Notifications;
            notifications.Setup(x => x.SendTemplatedAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            var conflicts = new Mock<ILeaveRequestConflictProvider>();
            conflicts.Setup(x => x.ListConflictsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
            Blackouts.Setup(x => x.FindMatchingAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);

            var bells = new Mock<INotificationRepository>();
            bells.Setup(x => x.ListTrackedForItemAsync(tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(),
                    "inbox:leave:request", Request.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> users, IReadOnlyCollection<string> _, string _, Guid _, CancellationToken _) =>
                    Bells.Where(b => users.Contains(b.RecipientUserId)).ToList());
            var refresh = new Mock<ONEVO.Application.Features.Inbox.Services.IInboxChangeNotifier>();
            refresh.Setup(x => x.EnqueueAsync(tenantId, It.IsAny<IEnumerable<Guid>>(), new ItemRef("leave", "request", Request.Id), It.IsAny<CancellationToken>()))
                .Callback((Guid _, IEnumerable<Guid> people, ItemRef _, CancellationToken _) => Refreshed.AddRange(people))
                .Returns(Task.CompletedTask);
            var updates = new LeaveApproverUpdates(
                notifications.Object, bells.Object, outbox.Object, refresh.Object, employees.Object, currentUser.Object, clock.Object);

            Sut = new LeaveApprovalDecisionService(
                currentUser.Object, clock.Object, employees.Object, repo.Object,
                outbox.Object, notifications.Object, conflicts.Object,
                Options.Create(new LeaveApprovalOptions { AllowSelfApproval = false }),
                new LeaveInboxEntrySync(InboxStore(), repo.Object),
                Blackouts.Object,
                Informed.Object, updates);
        }

        /// <summary>The request's other approvers.</summary>
        public List<LeaveRequestApprover> Others { get; } = [];
        /// <summary>The "your approval is needed" bells already sent about the request. Here an approver's user id is their employee id.</summary>
        public List<Notification> Bells { get; } = [];
        public List<Guid> Refreshed { get; } = [];

        public LeaveRequestApprover AddApprover(int order, string status = LeaveRequestApproverStatuses.Pending, DateTimeOffset? decidedAt = null)
        {
            var row = new LeaveRequestApprover
            {
                Id = Guid.NewGuid(), TenantId = Request.TenantId, LeaveRequestId = Request.Id, ApproverEmployeeId = Guid.NewGuid(),
                SequenceOrder = order, Status = status, DecidedAt = decidedAt,
            };
            Others.Add(row);
            Bells.Add(new Notification { RecipientUserId = row.ApproverEmployeeId, Title = "Your approval is needed" });
            return row;
        }

        public Notification Bell(LeaveRequestApprover row) => Bells.Single(b => b.RecipientUserId == row.ApproverEmployeeId);

        public void VerifyAsked(int times) => Notifications.Verify(x => x.SendTemplatedAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), LeaveApproverUpdates.NextApprovalTemplate, It.IsAny<IReadOnlyDictionary<string, string>>(),
            It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Exactly(times));

        public Mock<ONEVO.Application.Features.Leave.Informing.ITimeOffInformNotifier> Informed { get; } = new();

        public void VerifyTold(ONEVO.Application.Features.Leave.Informing.TimeOffChange change) =>
            Informed.Verify(x => x.TellAboutChangeAsync(Request, It.IsAny<Employee>(), change, It.IsAny<CancellationToken>()), Times.Once);

        public static Harness Create(
            string status,
            bool otherApprover = false,
            bool selfApprove = false,
            decimal paidHours = 1m,
            decimal pendingHours = 1m,
            decimal usedHours = 0m,
            string approvalMode = LeaveApprovalModes.AnyOne) =>
            new(status, otherApprover, selfApprove, paidHours, pendingHours, usedHours, approvalMode);
    }
}
