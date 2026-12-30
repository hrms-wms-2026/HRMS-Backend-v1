using ONEVO.Application.Features.Leave.Policy.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Calendar.Services;
using ONEVO.Application.Features.Leave.Cancellation.Commands;
using ONEVO.Application.Features.Leave.Cancellation.Helpers;
using ONEVO.Application.Features.Leave.Cancellation.Options;
using ONEVO.Application.Features.Leave.Cancellation.Outbox;
using ONEVO.Application.Features.Leave.Cancellation.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Policy.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Cancellation;

public class CancelLeaveRequestCommandHandlerTests
{
    [Fact]
    public async Task Handle_EmployeeCancelsOwnPending_ReleasesPendingWithoutAudit()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, paidHours: 2m, pendingHours: 2m, usedHours: 4m);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Entitlement.PendingHours.Should().Be(0m);
        harness.Entitlement.UsedHours.Should().Be(4m);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Cancelled);
        harness.Audits.Should().BeEmpty();
        harness.Approver.Status.Should().Be(LeaveRequestApproverStatuses.Cancelled);
        // Task 37: the cancelled header is staged before the save, with nobody left to act.
        var header = harness.StagedHeaders.Should().ContainSingle().Subject;
        header.Status.Should().Be(ONEVO.Domain.Features.Inbox.Entities.InboxEntryStatuses.Cancelled);
        header.Assignees.Should().OnlyContain(a => a.Status == ONEVO.Domain.Features.Inbox.Entities.InboxEntryAssigneeStatuses.Cancelled);
    }

    [Fact]
    public async Task Handle_EmployeeCannotCancelAnotherEmployeesRequest()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, ownerIsCaller: false);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, "coverage", null, null), CancellationToken.None);
        result.StatusCode.Should().Be(403);
        result.Error.Should().Be(LeaveCancellationMessages.NotOwner);
    }

    [Fact]
    public async Task Handle_HrCancelWithoutReason_Fails()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, ownerIsCaller: false, hrPermission: true);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, "  ", null, null), CancellationToken.None);
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(LeaveCancellationMessages.HrReasonRequired);
    }

    [Fact]
    public async Task Handle_HrCancelNotifiesEmployee()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending, ownerIsCaller: false, hrPermission: true);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, "coverage", null, null), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Notifications.Verify(x => x.SendTemplatedAsync(
            harness.TenantId, harness.Subject.UserId, "leave_request_cancelled_by_hr",
            It.IsAny<IReadOnlyDictionary<string, string>>(), "inbox:leave:request", harness.Request.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_FullCancel_TellsThePeopleWhoWereTold_WhoeverCancels(bool byHr)
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, ownerIsCaller: !byHr, hrPermission: byHr, pendingHours: 0m, usedHours: 1m);

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, "Plans changed", null, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        harness.Informed.Verify(x => x.TellAboutChangeAsync(harness.Request, harness.Subject,
            ONEVO.Application.Features.Leave.Informing.TimeOffChange.Cancelled, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_AlreadyCancelled_ReturnsProductMessage()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Cancelled);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.Error.Should().Be(LeaveCancellationMessages.AlreadyCancelled);
    }

    [Fact]
    public async Task Handle_Rejected_ReturnsProductMessage()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Rejected);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.Error.Should().Be(LeaveCancellationMessages.Rejected);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(9, true)]
    [InlineData(11, false)]
    public async Task Handle_OneDayOffToday_CanBeCancelledOnlyUntilItEnds(int endHour, bool ended)
    {
        // The harness clock is 10:00 on the business date.
        var today = new DateOnly(2026, 8, 22);
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved, paidHours: 8m, pendingHours: 0m, usedHours: 8m,
            start: today, end: today, businessDate: today);
        harness.Request.EndAt = new DateTimeOffset(today, new TimeOnly(endHour, 0), TimeSpan.Zero);

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);

        result.IsSuccess.Should().Be(!ended);
        harness.Entitlement.UsedHours.Should().Be(ended ? 8m : 0m);
        harness.Request.Status.Should().Be(ended ? LeaveRequestStatuses.Approved : LeaveRequestStatuses.Cancelled);
        if (ended)
            result.Error.Should().Be(LeaveCancellationMessages.PeriodPassed);
    }

    [Fact]
    public async Task Handle_FullyPassed_ReturnsProductMessage()
    {
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            start: new DateOnly(2026, 8, 1),
            end: new DateOnly(2026, 8, 3),
            businessDate: new DateOnly(2026, 8, 22));
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.Error.Should().Be(LeaveCancellationMessages.PeriodPassed);
    }

    [Fact]
    public async Task Handle_RevertOfAnApproverBackdatedLeave_CancelsThePastLeaveForTheApproverWhoCreatedIt()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, ownerIsCaller: false, paidHours: 8m, pendingHours: 0m, usedHours: 8m,
            start: new DateOnly(2026, 8, 14), end: new DateOnly(2026, 8, 14), businessDate: new DateOnly(2026, 8, 22));
        harness.Request.ApprovedBy = harness.Caller.Id;
        harness.Request.SubmittedOnBehalfOfBy = harness.Caller.UserId;

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, "Reverted from Inbox", null, null,
            RevertOfApproverBackdatedLeave: true), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Cancelled);
        harness.Entitlement.UsedHours.Should().Be(0m);
        harness.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Adjustment && a.HoursChanged == 8m);
        harness.OutboxTypes.Should().Contain(OutboxMessageTypes.LeaveRequestCancelled);
    }

    [Fact]
    public async Task Handle_RevertOfAnApproverBackdatedLeave_IsRefusedForAnyoneButTheApproverWhoCreatedIt()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, ownerIsCaller: false, hrPermission: true, paidHours: 8m, usedHours: 8m,
            start: new DateOnly(2026, 8, 14), end: new DateOnly(2026, 8, 14), businessDate: new DateOnly(2026, 8, 22));
        harness.Request.ApprovedBy = Guid.NewGuid(); // someone else created it - even HR cannot use the past-period bypass
        harness.Request.SubmittedOnBehalfOfBy = Guid.NewGuid();

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, "Reverted from Inbox", null, null,
            RevertOfApproverBackdatedLeave: true), CancellationToken.None);

        result.StatusCode.Should().Be(403);
        harness.Request.Status.Should().Be(LeaveRequestStatuses.Approved);
        harness.Entitlement.UsedHours.Should().Be(8m);
    }

    [Theory]
    [InlineData(false, 8)] // 19-21 Aug, cancelled on the 21st: the 19th was given back, the 20th was taken
    [InlineData(true, 16)] // the whole request undone: only the two days not given back yet
    public async Task Handle_ADayAlreadyGivenBackIsNotRefundedTwice(bool undoWhole, int refunded)
    {
        var harness = Harness.Create(LeaveRequestStatuses.Approved, ownerIsCaller: !undoWhole, paidHours: 24m, pendingHours: 0m, usedHours: 16m,
            start: new DateOnly(2026, 8, 19), end: new DateOnly(2026, 8, 21), businessDate: new DateOnly(2026, 8, 21));
        harness.Request.ApprovedBy = harness.Caller.Id;
        harness.Request.SubmittedOnBehalfOfBy = harness.Caller.UserId;
        harness.Allocations.AddRange(
            [Allocation(harness, new(2026, 8, 19), 8m), Allocation(harness, new(2026, 8, 20), 8m), Allocation(harness, new(2026, 8, 21), 8m)]);
        harness.Allocations[0].Status = LeaveRequestDayAllocationStatuses.Cancelled;

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(
            harness.Request.Id, "Reverted", null, null, RevertOfApproverBackdatedLeave: undoWhole), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.RestoredUsedHours.Should().Be(refunded);
        harness.Entitlement.UsedHours.Should().Be(16m - refunded);
    }

    [Fact]
    public async Task Handle_ApprovedFuture_RestoresUsedHoursAndWritesAdjustment()
    {
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            paidHours: 3m,
            pendingHours: 0m,
            usedHours: 8m,
            start: new DateOnly(2026, 9, 14),
            end: new DateOnly(2026, 9, 16),
            businessDate: new DateOnly(2026, 8, 22));
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Entitlement.UsedHours.Should().Be(5m);
        harness.Audits.Should().ContainSingle(a => a.ChangeType == LeaveBalanceChangeTypes.Adjustment && a.HoursChanged == 3m);
        harness.OutboxTypes.Should().Contain(OutboxMessageTypes.LeaveRequestCancelled);
    }

    [Fact]
    public async Task Handle_ApprovedInProgress_RestoresOnlyFuturePaidAllocations()
    {
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            paidHours: 24m,
            pendingHours: 0m,
            usedHours: 24m,
            start: new DateOnly(2026, 8, 20),
            end: new DateOnly(2026, 8, 22),
            businessDate: new DateOnly(2026, 8, 21));
        harness.Allocations.AddRange(
        [
            Allocation(harness, new DateOnly(2026, 8, 20), 8m),
            Allocation(harness, new DateOnly(2026, 8, 21), 8m),
            Allocation(harness, new DateOnly(2026, 8, 22), 8m)
        ]);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.IsPartialCancellation.Should().BeTrue();
        result.Value.RestoredUsedHours.Should().Be(16m);
        harness.Informed.Verify(x => x.TellAboutChangeAsync(harness.Request, harness.Subject,
            ONEVO.Application.Features.Leave.Informing.TimeOffChange.Shortened, It.IsAny<CancellationToken>()), Times.Once);
        harness.Entitlement.UsedHours.Should().Be(8m);
        harness.Allocations.Count(a => a.Status == LeaveRequestDayAllocationStatuses.Cancelled).Should().Be(2);
        harness.Allocations.Single(a => a.LeaveDate == new DateOnly(2026, 8, 20)).Status.Should().Be(LeaveRequestDayAllocationStatuses.Active);
    }

    [Fact]
    public async Task Handle_PartialUnpaidOnlyFutureDays_DoesNotWriteZeroAudit()
    {
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            paidHours: 8m,
            pendingHours: 0m,
            usedHours: 8m,
            start: new DateOnly(2026, 8, 20),
            end: new DateOnly(2026, 8, 21),
            businessDate: new DateOnly(2026, 8, 21));
        harness.Allocations.AddRange(
        [
            Allocation(harness, new DateOnly(2026, 8, 20), 8m),
            new LeaveRequestDayAllocation
            {
                Id = Guid.NewGuid(),
                TenantId = harness.TenantId,
                LeaveRequestId = harness.Request.Id,
                LeaveDate = new DateOnly(2026, 8, 21),
                HoursUnit = 8m,
                PaidHoursUnit = 0m,
                UnpaidHoursUnit = 8m,
                Status = LeaveRequestDayAllocationStatuses.Active
            }
        ]);
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Audits.Should().BeEmpty();
        harness.OutboxTypes.Should().Contain(OutboxMessageTypes.LeaveRequestCancelled);
    }

    [Fact]
    public async Task Handle_StaleVersion_ReturnsConcurrencyMessage()
    {
        var harness = Harness.Create(LeaveRequestStatuses.Pending);
        harness.ThrowConcurrency = true;
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, "9"), CancellationToken.None);
        result.Error.Should().Be(LeaveCancellationMessages.Concurrency);
    }

    [Fact]
    public async Task Handle_EmployeeApprovedCancel_NotifiesApprovers()
    {
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            start: new DateOnly(2026, 9, 14),
            end: new DateOnly(2026, 9, 14),
            businessDate: new DateOnly(2026, 8, 22));
        harness.Approver.Status = LeaveRequestApproverStatuses.Approved;
        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        harness.Notifications.Verify(x => x.SendTemplatedAsync(
            harness.TenantId, harness.ApproverUserId, "leave_request_cancelled_by_employee",
            It.IsAny<IReadOnlyDictionary<string, string>>(), "inbox:leave:request", harness.Request.Id, It.IsAny<CancellationToken>()), Times.Once);
        // Their "your approval is needed" bells are settled in the same save.
        harness.ApproverUpdates.Verify(x => x.ChangedAsync(
            harness.Request, It.IsAny<Employee>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<LeaveRequestApprover>>(), harness.Request.EmployeeId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Cancel_WithDayAllocations_RefundsChargedHours_IgnoringLaterOverride()
    {
        // Charged 8h/day with stored day rows; a 4h personal schedule was added afterwards.
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            paidHours: 24m,
            pendingHours: 0m,
            usedHours: 24m,
            start: new DateOnly(2026, 8, 19),
            end: new DateOnly(2026, 8, 21),
            businessDate: new DateOnly(2026, 8, 20));
        harness.Allocations.AddRange(
        [
            Allocation(harness, new DateOnly(2026, 8, 19), 8m),
            Allocation(harness, new DateOnly(2026, 8, 20), 8m),
            Allocation(harness, new DateOnly(2026, 8, 21), 8m)
        ]);
        harness.UseOverride(new DateOnly(2026, 8, 1), new TimeOnly(10, 0), new TimeOnly(14, 0));

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsPartialCancellation.Should().BeTrue();
        result.Value.RestoredUsedHours.Should().Be(16m);
        harness.Entitlement.UsedHours.Should().Be(8m);
        harness.WorkSchedules.Verify(x => x.LoadAsync(
            It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Cancel_WithoutDayAllocations_RebuildsDaysFromEffectiveSchedule()
    {
        // Legacy request (no stored day rows), charged 4h/day under the employee's own 10-14 schedule.
        // The legal entity in this harness has no hours, so only the personal schedule can rebuild the days.
        var harness = Harness.Create(
            LeaveRequestStatuses.Approved,
            paidHours: 12m,
            pendingHours: 0m,
            usedHours: 12m,
            start: new DateOnly(2026, 8, 19),
            end: new DateOnly(2026, 8, 21),
            businessDate: new DateOnly(2026, 8, 20));
        harness.UseOverride(new DateOnly(2026, 8, 1), new TimeOnly(10, 0), new TimeOnly(14, 0));

        var result = await harness.Sut.Handle(new CancelLeaveRequestCommand(harness.Request.Id, null, null, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsPartialCancellation.Should().BeTrue();
        result.Value.RestoredUsedHours.Should().Be(8m);
        harness.Allocations.Select(a => a.HoursUnit).Should().Equal(4m, 4m, 4m);
        harness.Entitlement.UsedHours.Should().Be(4m);
    }

    private static LeaveRequestDayAllocation Allocation(Harness harness, DateOnly date, decimal hours) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = harness.TenantId,
        LeaveRequestId = harness.Request.Id,
        LeaveDate = date,
        HoursUnit = hours,
        PaidHoursUnit = hours,
        UnpaidHoursUnit = 0m,
        Status = LeaveRequestDayAllocationStatuses.Active
    };

    private sealed class Harness
    {
        public Guid TenantId { get; }
        public LeaveRequest Request { get; }
        public LeaveRequestApprover Approver { get; }
        public LeaveEntitlement Entitlement { get; }
        public Employee Caller { get; }
        public Employee Subject { get; }
        public Guid ApproverUserId { get; } = Guid.NewGuid();
        public List<LeaveBalanceAudit> Audits { get; } = [];
        public List<LeaveRequestDayAllocation> Allocations { get; } = [];
        public List<string> OutboxTypes { get; } = [];
        public Mock<INotificationDispatcher> Notifications { get; } = new();
        public Mock<IEmployeeWorkScheduleProvider> WorkSchedules { get; } = new();
        public bool ThrowConcurrency { get; set; }
        public CancelLeaveRequestCommandHandler Sut { get; }
        /// <summary>Task 37: every inbox header the handler staged.</summary>
        public List<ONEVO.Application.Features.Inbox.Contracts.InboxEntryState> StagedHeaders { get; } = [];

        /// <summary>The sync reloads the approval state from the same unit of work: here, the harness rows as the handler left them.</summary>
        private ONEVO.Application.Features.Leave.Inbox.LeaveInboxEntrySync InboxSync()
        {
            var store = new Mock<ONEVO.Application.Features.Inbox.Contracts.IInboxEntryStore>();
            store.Setup(s => s.StageAsync(It.IsAny<ONEVO.Application.Features.Inbox.Contracts.InboxEntryState>(), It.IsAny<CancellationToken>()))
                .Callback<ONEVO.Application.Features.Inbox.Contracts.InboxEntryState, CancellationToken>((h, _) => StagedHeaders.Add(h))
                .Returns(Task.CompletedTask);
            var approvals = new Mock<ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces.ILeaveApprovalRepository>();
            approvals.Setup(a => a.GetStateAsync(TenantId, Request.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces.LeaveApprovalState(
                    Request, Entitlement, Subject, "Annual Leave", "AL", LeaveApprovalModes.AnyOne, [Approver]));
            return new ONEVO.Application.Features.Leave.Inbox.LeaveInboxEntrySync(store.Object, approvals.Object);
        }

        private Harness(
            string status,
            bool ownerIsCaller,
            bool hrPermission,
            decimal paidHours,
            decimal pendingHours,
            decimal usedHours,
            DateOnly start,
            DateOnly end,
            DateOnly businessDate)
        {
            TenantId = Guid.NewGuid();
            var userId = Guid.NewGuid();
            Caller = new Employee
            {
                Id = Guid.NewGuid(),
                TenantId = TenantId,
                UserId = userId,
                FirstName = "Mgr",
                LastName = "One",
                EmployeeNumber = "M1",
                HireDate = new DateOnly(2020, 1, 1),
                LegalEntityId = Guid.NewGuid()
            };
            Subject = ownerIsCaller
                ? Caller
                : new Employee
                {
                    Id = Guid.NewGuid(),
                    TenantId = TenantId,
                    UserId = Guid.NewGuid(),
                    FirstName = "Priya",
                    LastName = "Nair",
                    EmployeeNumber = "E1",
                    HireDate = new DateOnly(2024, 1, 1),
                    LegalEntityId = Caller.LegalEntityId
                };
            Request = new LeaveRequest
            {
                Id = Guid.NewGuid(),
                TenantId = TenantId,
                EmployeeId = Subject.Id,
                LeaveTypeId = Guid.NewGuid(),
                StartAt = new DateTimeOffset(start, TimeOnly.MinValue, TimeSpan.Zero),
                EndAt = new DateTimeOffset(end, new TimeOnly(18, 0), TimeSpan.Zero),
                TotalHours = paidHours,
                PaidHours = paidHours,
                UnpaidHours = 0m,
                Status = status
            };
            Approver = new LeaveRequestApprover
            {
                Id = Guid.NewGuid(),
                TenantId = TenantId,
                LeaveRequestId = Request.Id,
                ApproverEmployeeId = Guid.NewGuid(),
                SequenceOrder = 1,
                Status = LeaveRequestApproverStatuses.Pending
            };
            Entitlement = new LeaveEntitlement
            {
                Id = Guid.NewGuid(),
                TenantId = TenantId,
                EmployeeId = Request.EmployeeId,
                LeaveTypeId = Request.LeaveTypeId,
                Year = start.Year,
                TotalHours = 20m,
                UsedHours = usedHours,
                PendingHours = pendingHours,
                CarriedForwardHours = 0m,
                Source = LeaveEntitlementSources.Auto
            };

            var currentUser = new Mock<ICurrentUser>();
            currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
            currentUser.SetupGet(x => x.TenantId).Returns(TenantId);
            currentUser.SetupGet(x => x.UserId).Returns(userId);
            currentUser.Setup(x => x.HasPermission("leave:manage")).Returns(hrPermission);

            var employees = new Mock<IEmployeeRepository>();
            employees.Setup(x => x.GetByUserIdAsync(TenantId, userId, It.IsAny<CancellationToken>())).ReturnsAsync(Caller);

            var repo = new Mock<ILeaveCancellationRepository>();
            repo.Setup(x => x.GetStateAsync(TenantId, Request.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new LeaveCancellationState(
                    Request,
                    Entitlement,
                    Subject,
                    new LegalEntity { Id = Subject.LegalEntityId!.Value, TenantId = TenantId, Name = "Acme", Timezone = "UTC", CountryCode = "LKA", CurrencyCode = "LKR" },
                    "Annual Leave",
                    "AL",
                    [Approver],
                    [new LeaveCancellationRecipient(Approver.ApproverEmployeeId, ApproverUserId, "Boss One")]));
            repo.Setup(x => x.ListAllocationsAsync(TenantId, Request.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => Allocations);
            repo.Setup(x => x.AddBalanceAuditAsync(It.IsAny<LeaveBalanceAudit>(), It.IsAny<CancellationToken>()))
                .Callback<LeaveBalanceAudit, CancellationToken>((a, _) => Audits.Add(a))
                .Returns(Task.CompletedTask);
            repo.Setup(x => x.AddAllocationsAsync(It.IsAny<IReadOnlyList<LeaveRequestDayAllocation>>(), It.IsAny<CancellationToken>()))
                .Callback<IReadOnlyList<LeaveRequestDayAllocation>, CancellationToken>((rows, _) => Allocations.AddRange(rows))
                .Returns(Task.CompletedTask);
            repo.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Returns(() => ThrowConcurrency ? Task.FromException(new ConcurrencyConflictException()) : Task.CompletedTask);

            var clock = new Mock<IDateTimeProvider>();
            clock.SetupGet(x => x.UtcNow).Returns(new DateTimeOffset(businessDate, TimeOnly.Parse("10:00"), TimeSpan.Zero));
            clock.SetupGet(x => x.Today).Returns(businessDate);

            var outbox = new Mock<IOutboxWriter>();
            outbox.Setup(x => x.EnqueueAsync(
                    It.IsAny<string>(),
                    It.IsAny<LeaveRequestCancelledPayload>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()))
                .Callback<string, LeaveRequestCancelledPayload, Guid?, CancellationToken>((type, _, _, _) => OutboxTypes.Add(type))
                .Returns(Task.CompletedTask);
            Notifications.Setup(x => x.SendTemplatedAsync(
                    It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                    It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var holidays = new Mock<ILeaveCalendarHolidayProvider>();
            holidays.Setup(x => x.ListHolidaysAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<IReadOnlyCollection<Guid>>(),
                    It.IsAny<DateOnly>(),
                    It.IsAny<DateOnly>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
            var policies = new Mock<ILeavePolicyResolver>();
            WorkSchedules.Setup(x => x.LoadAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(EmployeeWorkScheduleLookup.Empty);
            

            Sut = new CancelLeaveRequestCommandHandler(
                currentUser.Object,
                employees.Object,
                repo.Object,
                new LeaveBusinessDateResolver(clock.Object, Options.Create(new LeaveCancellationOptions { FallbackTimezone = "UTC" })),
                new LeaveCancellationClassifier(),
                new LeaveRequestDayAllocationBuilder(),
                new LeaveRequestHourCalculator(),
                holidays.Object,
                policies.Object,
                WorkSchedules.Object,
                outbox.Object,
                Notifications.Object,
                clock.Object,
                Options.Create(new LeaveCancellationOptions { FallbackTimezone = "UTC" }),
                InboxSync(),
                Informed.Object, ApproverUpdates.Object);
        }

        public Mock<ONEVO.Application.Features.Leave.Approval.Services.ILeaveApproverUpdates> ApproverUpdates { get; } = new();
        public Mock<ONEVO.Application.Features.Leave.Informing.ITimeOffInformNotifier> Informed { get; } = new();

        /// <summary>Gives the subject their own Mon-Fri work schedule (no break) from <paramref name="from"/>.</summary>
        public void UseOverride(DateOnly from, TimeOnly start, TimeOnly end)
        {
            var version = new EmployeeWorkSchedule
            {
                Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = Subject.Id, EffectiveFrom = from,
                Start = start, End = end, BreakMinutes = 0, WorkingDays = "[1,2,3,4,5]"
            };
            WorkSchedules.Setup(x => x.LoadAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new EmployeeWorkScheduleLookup(new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>>
                {
                    [Subject.Id] = [version]
                }));
        }

        public static Harness Create(
            string status,
            bool ownerIsCaller = true,
            bool hrPermission = false,
            decimal paidHours = 1m,
            decimal pendingHours = 1m,
            decimal usedHours = 0m,
            DateOnly? start = null,
            DateOnly? end = null,
            DateOnly? businessDate = null)
            => new(
                status,
                ownerIsCaller,
                hrPermission,
                paidHours,
                pendingHours,
                usedHours,
                start ?? new DateOnly(2026, 9, 14),
                end ?? new DateOnly(2026, 9, 14),
                businessDate ?? new DateOnly(2026, 8, 22));
    }
}
