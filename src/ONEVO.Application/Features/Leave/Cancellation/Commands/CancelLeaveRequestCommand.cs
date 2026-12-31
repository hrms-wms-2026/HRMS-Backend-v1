using FluentValidation;
using MediatR;
using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Calendar.Helpers;
using ONEVO.Application.Features.Leave.Calendar.Services;
using ONEVO.Application.Features.Leave.Cancellation.DTOs.Responses;
using ONEVO.Application.Features.Leave.Cancellation.Helpers;
using ONEVO.Application.Features.Leave.Cancellation.Mappers;
using ONEVO.Application.Features.Leave.Cancellation.Options;
using ONEVO.Application.Features.Leave.Cancellation.Outbox;
using ONEVO.Application.Features.Leave.Cancellation.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Entitlement.Helpers;
using ONEVO.Application.Features.Leave.Entitlement.Mappers;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Application.Features.Leave.Approval.Services;
using ONEVO.Application.Features.Leave.Inbox;
using ONEVO.Application.Features.Leave.Informing;

namespace ONEVO.Application.Features.Leave.Cancellation.Commands;

public sealed record CancelLeaveRequestCommand(
    Guid RequestId,
    string? Reason,
    DateOnly? EffectiveDate,
    string? ExpectedVersion,
    // Inbox undo of an alert converted to leave (plan E2): the approver who created that past-day leave may cancel it
    // in full although its period has passed. Never bound from the API; only the creating approver qualifies.
    bool RevertOfApproverBackdatedLeave = false)
    : IRequest<Result<CancelLeaveRequestResponse>>;

public sealed class CancelLeaveRequestCommandValidator : AbstractValidator<CancelLeaveRequestCommand>
{
    public CancelLeaveRequestCommandValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(2000);
        RuleFor(x => x.ExpectedVersion).MaximumLength(32);
    }
}

public sealed class CancelLeaveRequestCommandHandler
    : IRequestHandler<CancelLeaveRequestCommand, Result<CancelLeaveRequestResponse>>
{
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeRepository _employees;
    private readonly ILeaveCancellationRepository _repository;
    private readonly LeaveBusinessDateResolver _businessDateResolver;
    private readonly LeaveCancellationClassifier _classifier;
    private readonly LeaveRequestDayAllocationBuilder _allocationBuilder;
    private readonly LeaveRequestHourCalculator _hourCalculator;
    private readonly ILeaveCalendarHolidayProvider _holidays;
    private readonly ILeavePolicyResolver _policies;
    private readonly IEmployeeWorkScheduleProvider _workSchedules;
    private readonly IOutboxWriter _outbox;
    private readonly INotificationDispatcher _notifications;
    private readonly IDateTimeProvider _clock;
    private readonly LeaveCancellationOptions _options;
    private readonly LeaveInboxEntrySync _inboxEntries;
    private readonly ITimeOffInformNotifier _informNotifier;
    private readonly ILeaveApproverUpdates _approverUpdates;
    private readonly ONEVO.Application.Features.Leave.Covering.TaskCoverService? _covers;

    public CancelLeaveRequestCommandHandler(
        ICurrentUser currentUser,
        IEmployeeRepository employees,
        ILeaveCancellationRepository repository,
        LeaveBusinessDateResolver businessDateResolver,
        LeaveCancellationClassifier classifier,
        LeaveRequestDayAllocationBuilder allocationBuilder,
        LeaveRequestHourCalculator hourCalculator,
        ILeaveCalendarHolidayProvider holidays,
        ILeavePolicyResolver policies,
        IEmployeeWorkScheduleProvider workSchedules,
        IOutboxWriter outbox,
        INotificationDispatcher notifications,
        IDateTimeProvider clock,
        IOptions<LeaveCancellationOptions> options,
        LeaveInboxEntrySync inboxEntries,
        ITimeOffInformNotifier informNotifier,
        ILeaveApproverUpdates approverUpdates,
        ONEVO.Application.Features.Leave.Covering.TaskCoverService? covers = null)
    {
        _currentUser = currentUser;
        _employees = employees;
        _repository = repository;
        _businessDateResolver = businessDateResolver;
        _classifier = classifier;
        _allocationBuilder = allocationBuilder;
        _hourCalculator = hourCalculator;
        _holidays = holidays;
        _policies = policies;
        _workSchedules = workSchedules;
        _outbox = outbox;
        _notifications = notifications;
        _clock = clock;
        _inboxEntries = inboxEntries;
        _informNotifier = informNotifier;
        _approverUpdates = approverUpdates;
        _covers = covers;
        _options = options.Value;
    }

    public async Task<Result<CancelLeaveRequestResponse>> Handle(CancelLeaveRequestCommand command, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<CancelLeaveRequestResponse>.Forbidden(LeaveCancellationMessages.AuthRequired);

        var currentEmployee = await _employees.GetByUserIdAsync(_currentUser.TenantId, _currentUser.UserId, ct);
        if (currentEmployee is null)
            return Result<CancelLeaveRequestResponse>.Forbidden(LeaveCancellationMessages.NoEmployee);

        var state = await _repository.GetStateAsync(_currentUser.TenantId, command.RequestId, ct);
        if (state is null)
            return Result<CancelLeaveRequestResponse>.NotFound(LeaveCancellationMessages.NotFound);

        var isOwner = state.Request.EmployeeId == currentEmployee.Id;
        var isHrCancel = !isOwner;
        if (command.RevertOfApproverBackdatedLeave
            && (state.Request.Status != LeaveRequestStatuses.Approved || state.Request.ApprovedBy != currentEmployee.Id
                || state.Request.SubmittedOnBehalfOfBy != _currentUser.UserId))
            return Result<CancelLeaveRequestResponse>.Forbidden(LeaveCancellationMessages.NotOwner);
        if (isHrCancel && !command.RevertOfApproverBackdatedLeave && !_currentUser.HasPermission(PermissionCatalog.Leave.Manage))
            return Result<CancelLeaveRequestResponse>.Forbidden(LeaveCancellationMessages.NotOwner);

        if (isHrCancel && string.IsNullOrWhiteSpace(command.Reason))
            return Result<CancelLeaveRequestResponse>.Failure(LeaveCancellationMessages.HrReasonRequired);
        if (!isHrCancel && _options.RequireEmployeeReason && string.IsNullOrWhiteSpace(command.Reason))
            return Result<CancelLeaveRequestResponse>.Failure(LeaveCancellationMessages.EmployeeReasonRequired);

        var businessDate = _businessDateResolver.Today(state.LegalEntity?.Timezone);
        var startDate = DateOnly.FromDateTime(state.Request.StartAt.UtcDateTime);
        var endDate = DateOnly.FromDateTime(state.Request.EndAt.UtcDateTime);
        var classificationResult = command.RevertOfApproverBackdatedLeave
            ? Result<LeaveCancellationClassification>.Success(new LeaveCancellationClassification(LeaveCancellationKind.ApprovedFull, businessDate, null))
            : _classifier.Classify(
            state.Request.Status,
            startDate,
            endDate,
            businessDate,
            command.EffectiveDate);
        if (!classificationResult.IsSuccess)
            return Result<CancelLeaveRequestResponse>.Failure(
                classificationResult.Error!, classificationResult.StatusCode ?? 400);

        var classification = classificationResult.Value!;
        var now = _clock.UtcNow;
        // The classifier compares dates only, so a day off that ended earlier today still passed as "not started"
        // and refunded in full. Once it has ended it is taken (same rule as the Inbox cancel action).
        if (!command.RevertOfApproverBackdatedLeave && state.Request.EndAt <= now)
            return Result<CancelLeaveRequestResponse>.Conflict(LeaveCancellationMessages.PeriodPassed);
        var trimmedReason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();

        _repository.SetExpectedVersion(state.Request, command.ExpectedVersion);

        var openApproverIds = state.Approvers
            .Where(a => a.Status == LeaveRequestApproverStatuses.Pending)
            .Select(a => a.ApproverEmployeeId)
            .ToHashSet();

        var allocations = (await _repository.ListAllocationsAsync(_currentUser.TenantId, state.Request.Id, ct)).ToList();
        if (allocations.Count == 0)
        {
            var backfilled = await BuildLegacyAllocationsAsync(state, now, ct);
            if (classification.Kind == LeaveCancellationKind.ApprovedPartial
                && backfilled.Sum(x => x.HoursUnit) != state.Request.TotalHours)
            {
                return Result<CancelLeaveRequestResponse>.Conflict(LeaveCancellationMessages.AllocationUnavailable);
            }

            if (backfilled.Count > 0)
            {
                await _repository.AddAllocationsAsync(backfilled, ct);
                allocations = backfilled.ToList();
            }
        }

        decimal releasedPendingHours = 0m;
        decimal restoredUsedHours = 0m;
        decimal affectedUnpaidHours = 0m;
        var isPartial = classification.Kind == LeaveCancellationKind.ApprovedPartial;

        if (classification.Kind == LeaveCancellationKind.PendingStyle)
        {
            releasedPendingHours = state.Request.PaidHours;
            if (state.Entitlement is not null)
            {
                state.Entitlement.PendingHours = Math.Max(0m, state.Entitlement.PendingHours - releasedPendingHours);
                state.Entitlement.UpdatedAt = now;
            }

            foreach (var approver in state.Approvers.Where(a =>
                a.Status == LeaveRequestApproverStatuses.Pending))
            {
                approver.Status = LeaveRequestApproverStatuses.Cancelled;
                approver.DecidedAt = now;
            }

            CancelAllocations(allocations.Where(a => a.Status == LeaveRequestDayAllocationStatuses.Active), now);
            MarkRequestCancelled(state.Request, trimmedReason, null, now);
        }
        else if (classification.Kind == LeaveCancellationKind.ApprovedFull)
        {
            // A day already given back because it was worked (ReturnWorkedTimeOffCommand) is not refunded again.
            var givenBack = allocations.Where(a => a.Status == LeaveRequestDayAllocationStatuses.Cancelled).ToList();
            restoredUsedHours = state.Request.PaidHours - givenBack.Sum(a => a.PaidHoursUnit);
            affectedUnpaidHours = state.Request.UnpaidHours - givenBack.Sum(a => a.UnpaidHoursUnit);
            if (state.Entitlement is not null)
            {
                state.Entitlement.UsedHours = Math.Max(0m, state.Entitlement.UsedHours - restoredUsedHours);
                state.Entitlement.UpdatedAt = now;
            }

            CancelAllocations(allocations.Where(a => a.Status == LeaveRequestDayAllocationStatuses.Active), now);
            MarkRequestCancelled(state.Request, trimmedReason, null, now);
            await AddAdjustmentAuditAsync(state, restoredUsedHours, isHrCancel, trimmedReason, false, now, ct);
        }
        else
        {
            var effectiveDate = classification.EffectiveDate!.Value;
            var futureAllocations = allocations
                .Where(a => a.Status == LeaveRequestDayAllocationStatuses.Active && a.LeaveDate >= effectiveDate)
                .ToList();
            restoredUsedHours = futureAllocations.Sum(a => a.PaidHoursUnit);
            affectedUnpaidHours = futureAllocations.Sum(a => a.UnpaidHoursUnit);
            if (restoredUsedHours <= 0m && affectedUnpaidHours <= 0m)
                return Result<CancelLeaveRequestResponse>.Conflict(LeaveCancellationMessages.NoRestorableDays);

            if (state.Entitlement is not null && restoredUsedHours > 0m)
            {
                state.Entitlement.UsedHours = Math.Max(0m, state.Entitlement.UsedHours - restoredUsedHours);
                state.Entitlement.UpdatedAt = now;
            }

            CancelAllocations(futureAllocations, now);
            MarkRequestCancelled(state.Request, trimmedReason, effectiveDate, now);
            if (restoredUsedHours > 0m)
                await AddAdjustmentAuditAsync(state, restoredUsedHours, isHrCancel, trimmedReason, true, now, ct);
        }

        await _outbox.EnqueueAsync(
            OutboxMessageTypes.LeaveRequestCancelled,
            new LeaveRequestCancelledPayload(
                _currentUser.TenantId,
                state.Request.Id,
                state.Request.EmployeeId,
                state.Request.LeaveTypeId,
                state.LeaveTypeName,
                state.Request.StartAt,
                state.Request.EndAt,
                isPartial,
                state.Request.PartialCancelEffectiveDate,
                releasedPendingHours,
                restoredUsedHours,
                affectedUnpaidHours,
                _currentUser.UserId,
                currentEmployee.Id,
                isHrCancel,
                trimmedReason,
                now),
            _currentUser.TenantId,
            ct);

        await NotifyAsync(state, currentEmployee.Id, isHrCancel, isPartial, openApproverIds, restoredUsedHours, trimmedReason, ct);
        await _approverUpdates.ChangedAsync(state.Request, state.Employee, state.LeaveTypeName, state.Approvers, currentEmployee.Id, ct);
        // A pending request can still have been told about: its earlier approval was undone. Those people already heard that
        // it is not confirmed, and hear now that it will not happen.
        await _informNotifier.TellAboutChangeAsync(
            state.Request, state.Employee, isPartial ? TimeOffChange.Shortened : TimeOffChange.Cancelled, ct);
        if (_covers is not null)
            await (isPartial ? _covers.ShortenedAsync(state.Request, state.Employee, ct) : _covers.EndedAsync(state.Request, state.Employee, ct));

        await _inboxEntries.StageAsync(_currentUser.TenantId, state.Request.Id, ct);
        try
        {
            await _repository.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return Result<CancelLeaveRequestResponse>.Conflict(LeaveCancellationMessages.Concurrency);
        }

        var remaining = await RemainingAsync(state, businessDate, ct);
        return Result<CancelLeaveRequestResponse>.Success(LeaveCancellationMapper.ToResponse(
            state.Request, isPartial, releasedPendingHours, restoredUsedHours, remaining, now));
    }

    private async Task<IReadOnlyList<LeaveRequestDayAllocation>> BuildLegacyAllocationsAsync(
        LeaveCancellationState state, DateTimeOffset now, CancellationToken ct)
    {
        var legalEntity = state.LegalEntity;
        if (legalEntity is null)
            return [];

        var zone = LeaveCancellationOptions.ResolveTimezone(legalEntity.Timezone) ?? TimeZoneInfo.Utc;
        // LeaveRequestHourCalculator is a naive clock-time helper: pass local wall time with Offset Zero.
        var startLocal = LeaveRequestHourCalculator.ToNaiveLocalClock(state.Request.StartAt, zone);
        var endLocal = LeaveRequestHourCalculator.ToNaiveLocalClock(state.Request.EndAt, zone);
        var startDate = DateOnly.FromDateTime(startLocal.UtcDateTime);
        var endDate = DateOnly.FromDateTime(endLocal.UtcDateTime);
        // Only requests without stored day allocations get here: rebuild their days from the employee's
        // schedule in force on each day (legal entity hours when they have none). Days without times count
        // as not working, so a schedule with no times yields no allocations, as before.
        var employeeId = state.Request.EmployeeId;
        var workSchedules = await _workSchedules.LoadAsync(_currentUser.TenantId, [employeeId], endDate, ct);
        IReadOnlyCollection<Guid> legalEntityIds = state.Employee.LegalEntityId is Guid id
            ? [id]
            : [];
        var holidayRows = await _holidays.ListHolidaysAsync(
            _currentUser.TenantId, legalEntityIds, startDate, endDate, ct);
        var holidays = LeaveCalendarHolidayDates.DistinctDates(holidayRows);
        var calculated = _hourCalculator.Calculate(new LeaveRequestHourCalculationInput(
            startLocal,
            endLocal,
            date => workSchedules.For(employeeId, legalEntity, date),
            holidays));
        if (calculated.CountedShiftStartDates.Count == 0)
            return [];

        try
        {
            var drafts = _allocationBuilder.Build(
                calculated.CountedShiftStartDates,
                calculated.HoursByShiftStartDate,
                state.Request.PaidHours,
                state.Request.UnpaidHours);
            return _allocationBuilder.ToEntities(_currentUser.TenantId, state.Request.Id, drafts, now);
        }
        catch (InvalidOperationException)
        {
            return [];
        }
    }

    private async Task AddAdjustmentAuditAsync(
        LeaveCancellationState state,
        decimal restoredUsedHours,
        bool isHrCancel,
        string? reason,
        bool isPartial,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (state.Entitlement is null || restoredUsedHours <= 0m)
            return;

        var remaining = LeaveEntitlementMapper.Remaining(state.Entitlement);
        await _repository.AddBalanceAuditAsync(new LeaveBalanceAudit
        {
            Id = Guid.NewGuid(),
            TenantId = _currentUser.TenantId,
            EmployeeId = state.Request.EmployeeId,
            LeaveTypeId = state.Request.LeaveTypeId,
            ChangeType = LeaveBalanceChangeTypes.Adjustment,
            HoursChanged = restoredUsedHours,
            BalanceAfter = remaining,
            Reason = isPartial
                ? (isHrCancel ? "Time off request partially cancelled by HR" : "Time off request partially cancelled")
                : (isHrCancel ? "Time off request cancelled by HR" : "Time off request cancelled"),
            RelatedRequestId = state.Request.Id,
            CreatedAt = now,
            CreatedBy = _currentUser.UserId
        }, ct);
    }

    private async Task NotifyAsync(
        LeaveCancellationState state,
        Guid cancelledByEmployeeId,
        bool isHrCancel,
        bool isPartial,
        HashSet<Guid> openApproverIds,
        decimal restoredDays,
        string? reason,
        CancellationToken ct)
    {
        var employeeName = LeaveEntitlementMapper.EmployeeName(state.Employee.FirstName, state.Employee.LastName);
        var cancelledByName = isHrCancel
            ? "HR"
            : employeeName;
        var placeholders = new Dictionary<string, string>
        {
            ["employeeName"] = employeeName,
            ["cancelledByName"] = cancelledByName,
            ["leaveTypeName"] = state.LeaveTypeName,
            ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
            ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd"),
            ["effectiveDate"] = state.Request.PartialCancelEffectiveDate?.ToString("yyyy-MM-dd") ?? "",
            ["restoredDays"] = restoredDays.ToString("0.#"),
            ["reason"] = reason ?? ""
        };

        var template = isPartial
            ? "leave_request_partially_cancelled"
            : isHrCancel
                ? "leave_request_cancelled_by_hr"
                : "leave_request_cancelled_by_employee";

        if (isHrCancel)
        {
            if (state.Employee.UserId != Guid.Empty)
            {
                await _notifications.SendTemplatedAsync(
                    _currentUser.TenantId, state.Employee.UserId, template, placeholders,
                    ONEVO.Application.Features.Inbox.Contracts.InboxNotificationNavigation.RelatedEntityType("leave", "request"), state.Request.Id, ct);
            }

            return;
        }

        var notifyIds = isPartial || openApproverIds.Count == 0
            ? state.ApproverRecipients.Select(x => x.EmployeeId).ToHashSet()
            : openApproverIds;
        foreach (var recipient in state.ApproverRecipients
                     .Where(x => notifyIds.Contains(x.EmployeeId) && x.UserId is { } userId && userId != Guid.Empty)
                     .GroupBy(x => x.UserId)
                     .Select(g => g.First()))
        {
            await _notifications.SendTemplatedAsync(
                _currentUser.TenantId, recipient.UserId!.Value, template, placeholders,
                ONEVO.Application.Features.Inbox.Contracts.InboxNotificationNavigation.RelatedEntityType("leave", "request"), state.Request.Id, ct);
        }
    }

    private async Task<decimal> RemainingAsync(LeaveCancellationState state, DateOnly businessDate, CancellationToken ct)
    {
        if (state.Entitlement is null)
            return 0m;

        var year = state.Request.StartAt.Year;
        var policy = await _policies.ResolveAsync(
            _currentUser.TenantId, state.Employee.Id, state.Request.LeaveTypeId, LeaveCarryExpiry.ResolutionDate(year), ct);
        var expiry = LeaveCarryExpiry.For(policy, year);
        var carry = LeaveEntitlementMapper.EffectiveCarry(state.Entitlement.CarriedForwardHours, expiry, businessDate);
        return LeaveEntitlementMapper.Remaining(
            state.Entitlement.TotalHours, carry, state.Entitlement.UsedHours, state.Entitlement.PendingHours);
    }

    private static void MarkRequestCancelled(LeaveRequest request, string? reason, DateOnly? effectiveDate, DateTimeOffset now)
    {
        request.Status = LeaveRequestStatuses.Cancelled;
        request.CancellationReason = reason;
        request.PartialCancelEffectiveDate = effectiveDate;
        request.UpdatedAt = now;
    }

    private static void CancelAllocations(IEnumerable<LeaveRequestDayAllocation> allocations, DateTimeOffset now)
    {
        foreach (var allocation in allocations)
        {
            allocation.Status = LeaveRequestDayAllocationStatuses.Cancelled;
            allocation.CancelledAt = now;
        }
    }
}
