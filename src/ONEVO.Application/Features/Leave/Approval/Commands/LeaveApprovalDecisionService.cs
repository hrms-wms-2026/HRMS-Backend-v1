using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Approval.DTOs.Responses;
using ONEVO.Application.Features.Leave.Approval.Helpers;
using ONEVO.Application.Features.Leave.Approval.Mappers;
using ONEVO.Application.Features.Leave.Approval.Options;
using ONEVO.Application.Features.Leave.Approval.OutboxHandlers;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Approval.Services;
using ONEVO.Application.Features.Leave.Blackout.Services;
using ONEVO.Application.Features.Leave.Inbox;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Approval.Commands;

public sealed class LeaveApprovalDecisionService
{
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IEmployeeRepository _employees;
    private readonly ILeaveApprovalRepository _repository;
    private readonly IOutboxWriter _outbox;
    private readonly INotificationDispatcher _notifications;
    private readonly ILeaveRequestConflictProvider _conflicts;
    private readonly LeaveApprovalOptions _options;
    private readonly LeaveInboxEntrySync _inboxEntries;
    private readonly ILeaveBlackoutWarningService _blackouts;
    private readonly ITimeOffInformNotifier _informNotifier;
    private readonly ILeaveApproverUpdates _approverUpdates;
    private readonly ONEVO.Application.Features.Leave.Covering.TaskCoverService? _covers;

    public LeaveApprovalDecisionService(
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        IEmployeeRepository employees,
        ILeaveApprovalRepository repository,
        IOutboxWriter outbox,
        INotificationDispatcher notifications,
        ILeaveRequestConflictProvider conflicts,
        IOptions<LeaveApprovalOptions> options,
        LeaveInboxEntrySync inboxEntries,
        ILeaveBlackoutWarningService blackouts,
        ITimeOffInformNotifier informNotifier,
        ILeaveApproverUpdates approverUpdates,
        ONEVO.Application.Features.Leave.Covering.TaskCoverService? covers = null)
    {
        _currentUser = currentUser;
        _clock = clock;
        _employees = employees;
        _repository = repository;
        _outbox = outbox;
        _notifications = notifications;
        _conflicts = conflicts;
        _options = options.Value;
        _inboxEntries = inboxEntries;
        _blackouts = blackouts;
        _informNotifier = informNotifier;
        _approverUpdates = approverUpdates;
        _covers = covers;
    }

    public Task<Result<LeaveApprovalDecisionResponse>> ApproveAsync(Guid requestId, string? comment, CancellationToken ct) =>
        DecideAsync(requestId, comment, ct);

    /// <summary>Finalises a request governed by the explicit no-approval policy mode. This is the
    /// same balance/audit/outbox finalisation used by an approved request, without inventing an
    /// approver row or requiring a human approver identity.</summary>
    public async Task<Result<LeaveApprovalDecisionResponse>> FinalizeNoApprovalAsync(
        Guid requestId, CancellationToken ct)
    {
        var state = await _repository.GetStateAsync(_currentUser.TenantId, requestId, ct);
        if (state is null)
            return Result<LeaveApprovalDecisionResponse>.NotFound(LeaveApprovalMessages.NotFound);
        if (state.ApprovalMode != LeaveApprovalModes.None)
            return Result<LeaveApprovalDecisionResponse>.Conflict("The request requires approval.");
        if (state.Entitlement is null)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.MissingPolicy);

        var now = _clock.UtcNow;
        state.Request.Status = LeaveRequestStatuses.Approved;
        state.Request.ApprovedAt = now;
        state.Request.ApprovedBy = null;
        state.Request.UpdatedAt = now;
        state.Entitlement.PendingHours -= state.Request.PaidHours;
        state.Entitlement.UsedHours += state.Request.PaidHours;
        state.Entitlement.UpdatedAt = now;

        if (state.Request.PaidHours > 0m)
        {
            await _repository.AddBalanceAuditAsync(new LeaveBalanceAudit
            {
                Id = Guid.NewGuid(), TenantId = _currentUser.TenantId,
                EmployeeId = state.Request.EmployeeId, LeaveTypeId = state.Request.LeaveTypeId,
                ChangeType = LeaveBalanceChangeTypes.Deduction,
                HoursChanged = -state.Request.PaidHours,
                BalanceAfter = LeaveApprovalMapper.CalculateRemaining(
                    state.Entitlement.TotalHours, state.Entitlement.CarriedForwardHours,
                    state.Entitlement.UsedHours, state.Entitlement.PendingHours),
                Reason = "Time off request auto-approved (no approval required)",
                RelatedRequestId = state.Request.Id, CreatedAt = now, CreatedBy = _currentUser.UserId
            }, ct);
        }

        await _outbox.EnqueueAsync(OutboxMessageTypes.LeaveRequestApproved, new LeaveRequestApprovedPayload(
            _currentUser.TenantId, state.Request.Id, state.Request.EmployeeId, state.Request.LeaveTypeId,
            state.Request.StartAt, state.Request.EndAt, state.Request.PaidHours, state.Request.UnpaidHours,
            Guid.Empty), _currentUser.TenantId, ct);
        await _outbox.EnqueueAsync(OutboxMessageTypes.CalendarIncidentEvaluate,
            new ONEVO.Application.Features.Calendar.OutboxHandlers.CalendarIncidentEvaluatePayload(
                _currentUser.TenantId, [state.Request.EmployeeId]), _currentUser.TenantId, ct);
        await NotifyEmployeeAsync(state, "leave_request_approved", new Dictionary<string, string>
        {
            ["leaveTypeName"] = state.LeaveTypeName,
            ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
            ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd")
        }, ct);
        if (_covers is not null)
            await _covers.ApprovedAsync(state.Request, state.Employee, [], ct);
        await _inboxEntries.StageAsync(state, ct);
        await _repository.SaveChangesAsync(ct);
        return Result<LeaveApprovalDecisionResponse>.Success(await MapAsync(state, state.Request.PaidHours, ct));
    }

    public async Task<Result<LeaveApprovalDecisionResponse>> RejectAsync(Guid requestId, string reason, CancellationToken ct)
    {
        var loaded = await LoadAsync(requestId, requireActionableApprover: true, ct);
        if (!loaded.IsSuccess)
            return Result<LeaveApprovalDecisionResponse>.Failure(loaded.Error!, loaded.StatusCode ?? 400);

        var (state, currentEmployee, approverRow) = loaded.Value!;
        if (!_options.AllowSelfApproval && state.Request.EmployeeId == currentEmployee.Id)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.SelfApproval);

        approverRow!.Status = LeaveRequestApproverStatuses.Rejected;
        approverRow.Comment = reason.Trim();
        approverRow.DecidedAt = _clock.UtcNow;
        state.Request.Status = LeaveRequestStatuses.Rejected;
        state.Request.UpdatedAt = _clock.UtcNow;

        foreach (var pending in state.Approvers.Where(row => row.Status == LeaveRequestApproverStatuses.Pending))
        {
            pending.Status = LeaveRequestApproverStatuses.Skipped;
            pending.DecidedAt = _clock.UtcNow;
        }

        if (state.Entitlement is not null)
        {
            state.Entitlement.PendingHours -= state.Request.PaidHours;
            state.Entitlement.UpdatedAt = _clock.UtcNow;
        }

        await _outbox.EnqueueAsync(OutboxMessageTypes.LeaveRequestRejected, new LeaveRequestRejectedPayload(
            _currentUser.TenantId, state.Request.Id, state.Request.EmployeeId, state.Request.LeaveTypeId,
            state.Request.StartAt, state.Request.EndAt, state.Request.PaidHours, state.Request.UnpaidHours,
            currentEmployee.Id, reason.Trim()), _currentUser.TenantId, ct);

        await NotifyEmployeeAsync(state, "leave_request_rejected", new Dictionary<string, string>
        {
            ["leaveTypeName"] = state.LeaveTypeName,
            ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
            ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd"),
            ["reason"] = reason.Trim()
        }, ct);
        if (_covers is not null)
            await _covers.EndedAsync(state.Request, state.Employee, ct);

        await _approverUpdates.ChangedAsync(state.Request, state.Employee, state.LeaveTypeName, state.Approvers, currentEmployee.Id, ct);
        await _inboxEntries.StageAsync(state, ct);
        await _repository.SaveChangesAsync(ct);
        return Result<LeaveApprovalDecisionResponse>.Success(await MapAsync(state, 0m, ct));
    }

    /// <summary>
    /// Lets the approver who made a request final flip their decision before the leave starts.
    /// approved -> rejected gives the used paid hours back; rejected -> approved re-checks the balance
    /// and re-runs the approval mode (approvers skipped by the rejection come back as pending).
    /// </summary>
    public async Task<Result<LeaveApprovalDecisionResponse>> ChangeDecisionAsync(
        Guid requestId, string decision, string? comment, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeaveApprovalDecisionResponse>.Forbidden(LeaveApprovalMessages.AuthRequired);
        if (_currentUser.TenantId == Guid.Empty)
            return Result<LeaveApprovalDecisionResponse>.Forbidden(LeaveApprovalMessages.TenantMissing);

        var currentEmployee = await _employees.GetByUserIdAsync(_currentUser.TenantId, _currentUser.UserId, ct);
        if (currentEmployee is null)
            return Result<LeaveApprovalDecisionResponse>.NotFound(LeaveApprovalMessages.NoEmployee);

        var state = await _repository.GetStateAsync(_currentUser.TenantId, requestId, ct);
        if (state is null)
            return Result<LeaveApprovalDecisionResponse>.NotFound(LeaveApprovalMessages.NotFound);

        if (state.Request.Status is not (LeaveRequestStatuses.Approved or LeaveRequestStatuses.Rejected))
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.NoFinalDecision);

        var now = _clock.UtcNow;
        if (LeaveDecisionChangeRules.HasStarted(state, now))
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.LeaveAlreadyStarted);

        var row = LeaveDecisionChangeRules.FindDecidingRow(state, currentEmployee.Id);
        if (row is null)
            return Result<LeaveApprovalDecisionResponse>.Forbidden(LeaveApprovalMessages.NotDecider);

        var wantsApprove = decision == ChangeLeaveDecisionValues.Approve;
        if (wantsApprove == (state.Request.Status == LeaveRequestStatuses.Approved))
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.SameDecision);

        return wantsApprove
            ? await ChangeToApprovedAsync(state, row, currentEmployee, comment, now, ct)
            : await ChangeToRejectedAsync(state, row, currentEmployee, comment!.Trim(), now, ct);
    }

    private async Task<Result<LeaveApprovalDecisionResponse>> ChangeToRejectedAsync(
        LeaveApprovalState state, LeaveRequestApprover row, Employee currentEmployee, string reason, DateTimeOffset now, CancellationToken ct)
    {
        row.Status = LeaveRequestApproverStatuses.Rejected;
        row.Comment = $"Changed from approved: {reason}";
        row.DecidedAt = now;
        state.Request.Status = LeaveRequestStatuses.Rejected;
        state.Request.ApprovedBy = null;
        state.Request.ApprovedAt = null;
        state.Request.UpdatedAt = now;

        if (state.Entitlement is not null && state.Request.PaidHours > 0m)
        {
            state.Entitlement.UsedHours = Math.Max(0m, state.Entitlement.UsedHours - state.Request.PaidHours);
            state.Entitlement.UpdatedAt = now;
            await _repository.AddBalanceAuditAsync(new LeaveBalanceAudit
            {
                Id = Guid.NewGuid(),
                TenantId = _currentUser.TenantId,
                EmployeeId = state.Request.EmployeeId,
                LeaveTypeId = state.Request.LeaveTypeId,
                ChangeType = LeaveBalanceChangeTypes.Adjustment,
                HoursChanged = state.Request.PaidHours,
                BalanceAfter = LeaveApprovalMapper.CalculateRemaining(
                    state.Entitlement.TotalHours, state.Entitlement.CarriedForwardHours,
                    state.Entitlement.UsedHours, state.Entitlement.PendingHours),
                Reason = "Decision changed: approved -> rejected",
                RelatedRequestId = state.Request.Id,
                CreatedAt = now,
                CreatedBy = _currentUser.UserId
            }, ct);
        }

        await _outbox.EnqueueAsync(OutboxMessageTypes.LeaveRequestRejected, new LeaveRequestRejectedPayload(
            _currentUser.TenantId, state.Request.Id, state.Request.EmployeeId, state.Request.LeaveTypeId,
            state.Request.StartAt, state.Request.EndAt, state.Request.PaidHours, state.Request.UnpaidHours,
            currentEmployee.Id, reason), _currentUser.TenantId, ct);

        await NotifyEmployeeAsync(state, "leave_request_rejected", new Dictionary<string, string>
        {
            ["leaveTypeName"] = state.LeaveTypeName,
            ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
            ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd"),
            ["reason"] = reason
        }, ct);

        await _informNotifier.TellAboutChangeAsync(state.Request, state.Employee, TimeOffChange.Cancelled, ct);
        if (_covers is not null)
            await _covers.EndedAsync(state.Request, state.Employee, ct);

        await _approverUpdates.ChangedAsync(state.Request, state.Employee, state.LeaveTypeName, state.Approvers, currentEmployee.Id, ct);
        await _inboxEntries.StageAsync(state, ct);
        await _repository.SaveChangesAsync(ct);
        return Result<LeaveApprovalDecisionResponse>.Success(await MapAsync(state, 0m, ct));
    }

    private async Task<Result<LeaveApprovalDecisionResponse>> ChangeToApprovedAsync(
        LeaveApprovalState state, LeaveRequestApprover row, Employee currentEmployee, string? comment, DateTimeOffset now, CancellationToken ct)
    {
        if (!_options.AllowSelfApproval && state.Request.EmployeeId == currentEmployee.Id)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.SelfApproval);
        if (state.ApprovalMode is null)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.MissingPolicy);
        if (state.Entitlement is null)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.BalanceChanged(0m));

        var rejectedAt = row.DecidedAt;
        row.Status = LeaveRequestApproverStatuses.Approved;
        row.Comment = string.IsNullOrWhiteSpace(comment) ? "Changed from rejected" : $"Changed from rejected: {comment.Trim()}";
        row.DecidedAt = now;

        // A rejection skips every other pending approver. Under any_one this approval completes the
        // request anyway; under the other modes those approvers still have to decide. Someone who passed their step on
        // before the rejection stays out of it.
        if (state.ApprovalMode != LeaveApprovalModes.AnyOne)
        {
            foreach (var skipped in state.Approvers.Where(a => a.Status == LeaveRequestApproverStatuses.Skipped
                         && (a.DecidedAt is null || rejectedAt is null || a.DecidedAt >= rejectedAt)))
            {
                skipped.Status = LeaveRequestApproverStatuses.Pending;
                skipped.DecidedAt = null;
            }
        }

        var rows = state.Approvers
            .Select(a => new ApprovalModeRow(a.ApproverEmployeeId, a.SequenceOrder, a.Status))
            .ToList();
        var decision = LeaveApprovalModeEvaluator.ApplyApproval(state.ApprovalMode, rows, currentEmployee.Id);
        foreach (var skippedId in decision.ApproversToSkip)
        {
            var skipped = state.Approvers.Single(a => a.ApproverEmployeeId == skippedId);
            skipped.Status = LeaveRequestApproverStatuses.Skipped;
            skipped.DecidedAt = now;
        }

        state.Request.UpdatedAt = now;
        state.Entitlement.UpdatedAt = now;
        var paidMoved = 0m;
        if (decision.RequestCompleted)
        {
            state.Request.Status = LeaveRequestStatuses.Approved;
            state.Request.ApprovedBy = currentEmployee.Id;
            state.Request.ApprovedAt = now;
            state.Entitlement.UsedHours += state.Request.PaidHours;
            paidMoved = state.Request.PaidHours;

            if (state.Request.PaidHours > 0m)
            {
                await _repository.AddBalanceAuditAsync(new LeaveBalanceAudit
                {
                    Id = Guid.NewGuid(),
                    TenantId = _currentUser.TenantId,
                    EmployeeId = state.Request.EmployeeId,
                    LeaveTypeId = state.Request.LeaveTypeId,
                    ChangeType = LeaveBalanceChangeTypes.Deduction,
                    HoursChanged = -state.Request.PaidHours,
                    BalanceAfter = LeaveApprovalMapper.CalculateRemaining(
                        state.Entitlement.TotalHours, state.Entitlement.CarriedForwardHours,
                        state.Entitlement.UsedHours, state.Entitlement.PendingHours),
                    Reason = "Decision changed: rejected -> approved",
                    RelatedRequestId = state.Request.Id,
                    CreatedAt = now,
                    CreatedBy = _currentUser.UserId
                }, ct);
            }

            await _outbox.EnqueueAsync(OutboxMessageTypes.LeaveRequestApproved, new LeaveRequestApprovedPayload(
                _currentUser.TenantId, state.Request.Id, state.Request.EmployeeId, state.Request.LeaveTypeId,
                state.Request.StartAt, state.Request.EndAt, state.Request.PaidHours, state.Request.UnpaidHours,
                currentEmployee.Id), _currentUser.TenantId, ct);
            // Meetings during the approved leave become calendar meeting exceptions (plan C2 trigger).
            await _outbox.EnqueueAsync(OutboxMessageTypes.CalendarIncidentEvaluate,
                new ONEVO.Application.Features.Calendar.OutboxHandlers.CalendarIncidentEvaluatePayload(_currentUser.TenantId, [state.Request.EmployeeId]),
                _currentUser.TenantId, ct);

            await NotifyEmployeeAsync(state, "leave_request_approved", new Dictionary<string, string>
            {
                ["leaveTypeName"] = state.LeaveTypeName,
                ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
                ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd")
            }, ct);
            // Only someone told about an earlier approval of this request (undone or changed since) hears it again here.
            await _informNotifier.TellAboutChangeAsync(state.Request, state.Employee, TimeOffChange.Confirmed, ct);
            if (_covers is not null)
                await _covers.ApprovedAsync(state.Request, state.Employee, state.Approvers.Select(a => a.ApproverEmployeeId).ToList(), ct);
        }
        else
        {
            // Back in the approval flow: reserve the hours again until the others decide.
            state.Request.Status = LeaveRequestStatuses.Pending;
            state.Entitlement.PendingHours += state.Request.PaidHours;
            foreach (var nextId in decision.NextApproverIds)
                await _approverUpdates.AskAsync(state, nextId, ct);
        }

        await _approverUpdates.ChangedAsync(state.Request, state.Employee, state.LeaveTypeName, state.Approvers, currentEmployee.Id, ct);
        await _inboxEntries.StageAsync(state, ct);
        await _repository.SaveChangesAsync(ct);
        return Result<LeaveApprovalDecisionResponse>.Success(await MapAsync(state, paidMoved, ct, approvedBy: currentEmployee));
    }

    /// <summary>Escalation: the caller's pending step goes to someone else. Their row is skipped (with the note) and the
    /// new approver gets a pending row at the same place in the order, plus the "your approval is needed" bell.</summary>
    public async Task<Result> HandOverAsync(Guid requestId, Guid targetEmployeeId, string? note, CancellationToken ct)
    {
        var loaded = await LoadAsync(requestId, requireActionableApprover: true, ct);
        if (!loaded.IsSuccess)
            return Result.Failure(loaded.Error!, loaded.StatusCode ?? 400);
        var (state, _, approverRow) = loaded.Value!;
        // One row per approver: the mode evaluator looks rows up by approver.
        if (targetEmployeeId == state.Request.EmployeeId || state.Approvers.Any(a => a.ApproverEmployeeId == targetEmployeeId))
            return Result.Conflict("That person is already on this request.");
        if (await _employees.GetByIdAsync(_currentUser.TenantId, targetEmployeeId, ct) is null)
            return Result.NotFound("Employee not found.");

        var now = _clock.UtcNow;
        approverRow!.Status = LeaveRequestApproverStatuses.Skipped;
        approverRow.Comment = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        approverRow.DecidedAt = now;
        var handedTo = new LeaveRequestApprover
        {
            Id = Guid.NewGuid(), TenantId = _currentUser.TenantId, LeaveRequestId = state.Request.Id, ApproverEmployeeId = targetEmployeeId,
            SequenceOrder = approverRow.SequenceOrder, Status = LeaveRequestApproverStatuses.Pending,
        };
        await _repository.AddApproverAsync(handedTo, ct);
        state.Request.UpdatedAt = now;
        await _approverUpdates.AskAsync(state, targetEmployeeId, ct);
        var handedOver = state with { Approvers = [.. state.Approvers, handedTo] };
        await _approverUpdates.ChangedAsync(
            handedOver.Request, handedOver.Employee, handedOver.LeaveTypeName, handedOver.Approvers, approverRow.ApproverEmployeeId, ct);
        await _inboxEntries.StageAsync(handedOver, ct);
        await _repository.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result<LeaveApprovalDecisionResponse>> DecideAsync(Guid requestId, string? comment, CancellationToken ct)
    {
        var loaded = await LoadAsync(requestId, requireActionableApprover: true, ct);
        if (!loaded.IsSuccess)
            return Result<LeaveApprovalDecisionResponse>.Failure(loaded.Error!, loaded.StatusCode ?? 400);

        var (state, currentEmployee, approverRow) = loaded.Value!;
        if (!_options.AllowSelfApproval && state.Request.EmployeeId == currentEmployee.Id)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.SelfApproval);

        if (state.Entitlement is null)
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.BalanceChanged(0m));

        var remainingBefore = LeaveApprovalMapper.CalculateRemaining(
            state.Entitlement.TotalHours, state.Entitlement.CarriedForwardHours,
            state.Entitlement.UsedHours, state.Entitlement.PendingHours);
        if (state.Request.PaidHours > 0m && state.Entitlement.PendingHours < state.Request.PaidHours)
        {
            return Result<LeaveApprovalDecisionResponse>.Conflict(LeaveApprovalMessages.BalanceChanged(remainingBefore));
        }

        approverRow!.Status = LeaveRequestApproverStatuses.Approved;
        approverRow.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        approverRow.DecidedAt = _clock.UtcNow;

        var rows = state.Approvers
            .Select(row => new ApprovalModeRow(row.ApproverEmployeeId, row.SequenceOrder, row.Status))
            .ToList();
        var decision = LeaveApprovalModeEvaluator.ApplyApproval(state.ApprovalMode!, rows, currentEmployee.Id);

        foreach (var skippedId in decision.ApproversToSkip)
        {
            var skipped = state.Approvers.Single(row => row.ApproverEmployeeId == skippedId);
            skipped.Status = LeaveRequestApproverStatuses.Skipped;
            skipped.DecidedAt = _clock.UtcNow;
        }

        // Every approval touches the request, not only the last one: two approvers deciding at the same moment then collide
        // on its row version, instead of each leaving the request pending for the other.
        state.Request.UpdatedAt = _clock.UtcNow;
        var paidMoved = 0m;
        if (decision.RequestCompleted)
        {
            state.Request.Status = LeaveRequestStatuses.Approved;
            state.Request.ApprovedBy = currentEmployee.Id;
            state.Request.ApprovedAt = _clock.UtcNow;
            paidMoved = state.Request.PaidHours;
            state.Entitlement.PendingHours -= state.Request.PaidHours;
            state.Entitlement.UsedHours += state.Request.PaidHours;
            state.Entitlement.UpdatedAt = _clock.UtcNow;

            var balanceAfter = LeaveApprovalMapper.CalculateRemaining(
                state.Entitlement.TotalHours, state.Entitlement.CarriedForwardHours,
                state.Entitlement.UsedHours, state.Entitlement.PendingHours);
            if (state.Request.PaidHours > 0m)
            {
                await _repository.AddBalanceAuditAsync(new LeaveBalanceAudit
                {
                    Id = Guid.NewGuid(),
                    TenantId = _currentUser.TenantId,
                    EmployeeId = state.Request.EmployeeId,
                    LeaveTypeId = state.Request.LeaveTypeId,
                    ChangeType = LeaveBalanceChangeTypes.Deduction,
                    HoursChanged = -state.Request.PaidHours,
                    BalanceAfter = balanceAfter,
                    Reason = "Time off request approved",
                    RelatedRequestId = state.Request.Id,
                    CreatedAt = _clock.UtcNow,
                    CreatedBy = _currentUser.UserId
                }, ct);
            }

            await _outbox.EnqueueAsync(OutboxMessageTypes.LeaveRequestApproved, new LeaveRequestApprovedPayload(
                _currentUser.TenantId, state.Request.Id, state.Request.EmployeeId, state.Request.LeaveTypeId,
                state.Request.StartAt, state.Request.EndAt, state.Request.PaidHours, state.Request.UnpaidHours,
                currentEmployee.Id), _currentUser.TenantId, ct);
            // Meetings during the approved leave become calendar meeting exceptions (plan C2 trigger).
            await _outbox.EnqueueAsync(OutboxMessageTypes.CalendarIncidentEvaluate,
                new ONEVO.Application.Features.Calendar.OutboxHandlers.CalendarIncidentEvaluatePayload(_currentUser.TenantId, [state.Request.EmployeeId]),
                _currentUser.TenantId, ct);

            await NotifyEmployeeAsync(state, "leave_request_approved", new Dictionary<string, string>
            {
                ["leaveTypeName"] = state.LeaveTypeName,
                ["startDate"] = state.Request.StartAt.ToString("yyyy-MM-dd"),
                ["endDate"] = state.Request.EndAt.ToString("yyyy-MM-dd")
            }, ct);
            // Only someone told about an earlier approval of this request (undone or changed since) hears it again here.
            await _informNotifier.TellAboutChangeAsync(state.Request, state.Employee, TimeOffChange.Confirmed, ct);
            if (_covers is not null)
                await _covers.ApprovedAsync(state.Request, state.Employee, state.Approvers.Select(a => a.ApproverEmployeeId).ToList(), ct);
        }
        else
        {
            // Only an ordered flow has a next person. Under all_must_approve the others were asked when it was submitted.
            if (state.ApprovalMode == LeaveApprovalModes.InOrder)
            {
                foreach (var nextId in decision.NextApproverIds)
                    await _approverUpdates.AskAsync(state, nextId, ct);
            }
        }

        await _approverUpdates.ChangedAsync(state.Request, state.Employee, state.LeaveTypeName, state.Approvers, currentEmployee.Id, ct);
        await _inboxEntries.StageAsync(state, ct);
        await _repository.SaveChangesAsync(ct);
        return Result<LeaveApprovalDecisionResponse>.Success(await MapAsync(state, paidMoved, ct, approvedBy: currentEmployee));
    }

    private async Task<Result<(LeaveApprovalState State, Employee CurrentEmployee, LeaveRequestApprover? Approver)>> LoadAsync(
        Guid requestId, bool requireActionableApprover, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.Forbidden(LeaveApprovalMessages.AuthRequired);
        if (_currentUser.TenantId == Guid.Empty)
            return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.Forbidden(LeaveApprovalMessages.TenantMissing);

        var currentEmployee = await _employees.GetByUserIdAsync(_currentUser.TenantId, _currentUser.UserId, ct);
        if (currentEmployee is null)
            return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.NotFound(LeaveApprovalMessages.NoEmployee);

        var state = await _repository.GetStateAsync(_currentUser.TenantId, requestId, ct);
        if (state is null)
            return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.NotFound(LeaveApprovalMessages.NotFound);

        if (state.Request.Status is LeaveRequestStatuses.Approved or LeaveRequestStatuses.Rejected or LeaveRequestStatuses.Cancelled)
            return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.Conflict(LeaveApprovalMessages.AlreadyFinal);

        if (state.ApprovalMode is null)
            return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.Conflict(LeaveApprovalMessages.MissingPolicy);

        LeaveRequestApprover? approver = null;
        if (requireActionableApprover)
        {
            var modeRows = state.Approvers.Select(x => new ApprovalModeRow(x.ApproverEmployeeId, x.SequenceOrder, x.Status)).ToList();
            if (!LeaveApprovalModeEvaluator.IsActionable(state.ApprovalMode, modeRows, currentEmployee.Id))
                return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.Forbidden(LeaveApprovalMessages.NotAssigned);
            approver = state.Approvers.Single(x => x.ApproverEmployeeId == currentEmployee.Id);
        }

        return Result<(LeaveApprovalState, Employee, LeaveRequestApprover?)>.Success((state, currentEmployee, approver));
    }

    private async Task<LeaveApprovalDecisionResponse> MapAsync(LeaveApprovalState state, decimal paidMoved, CancellationToken ct, Employee? approvedBy = null)
    {
        var remaining = state.Entitlement is null
            ? 0m
            : LeaveApprovalMapper.CalculateRemaining(
                state.Entitlement.TotalHours, state.Entitlement.CarriedForwardHours,
                state.Entitlement.UsedHours, state.Entitlement.PendingHours);
        var warnings = await CurrentWarningsAsync(state, ct);
        var currentState = state.Approvers
            .OrderBy(x => x.SequenceOrder)
            .Select(x => x.Status)
            .FirstOrDefault(status => status == LeaveRequestApproverStatuses.Pending)
            ?? state.Request.Status;
        return LeaveApprovalMapper.ToDecision(state.Request, paidMoved, remaining, currentState, warnings)
            with { CanInformOthers = approvedBy is not null && TimeOffInformRules.CanInform(state, approvedBy.Id, _currentUser, _clock.UtcNow) };
    }

    private async Task<IReadOnlyList<LeaveApprovalWarningResponse>> CurrentWarningsAsync(LeaveApprovalState state, CancellationToken ct)
    {
        var conflicts = await _conflicts.ListConflictsAsync(
            _currentUser.TenantId,
            state.Request.EmployeeId,
            DateOnly.FromDateTime(state.Request.StartAt.UtcDateTime),
            DateOnly.FromDateTime(state.Request.EndAt.UtcDateTime),
            ct);
        var warnings = conflicts.Select(c => new LeaveApprovalWarningResponse("current_conflict", c.Title)).ToList();
        warnings.AddRange(await LeaveApprovalBlackoutWarnings.BuildAsync(_blackouts, _currentUser.TenantId, state, ct));
        return warnings;
    }

    private async Task NotifyEmployeeAsync(LeaveApprovalState state, string template, IReadOnlyDictionary<string, string> placeholders, CancellationToken ct)
    {
        if (state.Employee.UserId == Guid.Empty)
            return;
        await _notifications.SendTemplatedAsync(
            _currentUser.TenantId, state.Employee.UserId, template, placeholders,
            ONEVO.Application.Features.Inbox.Contracts.InboxNotificationNavigation.RelatedEntityType("leave", "request"), state.Request.Id, ct);
    }

    /// <summary>
    /// Tells the approvers who can act on a just-submitted request now (the same rule the Inbox uses: everyone for
    /// any_one/all_must_approve, the first in line for in_order). Later approvers get leave_request_next_approval_required
    /// when their turn comes. The submitter is never notified about their own request. The caller saves.
    /// </summary>
    public async Task NotifySubmittedAsync(LeaveApprovalState state, CancellationToken ct)
    {
        foreach (var approverEmployeeId in state.Approvers.Select(a => a.ApproverEmployeeId).Distinct())
        {
            if (approverEmployeeId == state.Request.EmployeeId || !LeavePendingApprovals.IsActionable(state, approverEmployeeId))
                continue;
            await _approverUpdates.AskAsync(
                state, approverEmployeeId, ct, NotificationEventCatalog.LeaveRequestSubmittedEventKey, skipCurrentUser: true);
        }
    }
}
