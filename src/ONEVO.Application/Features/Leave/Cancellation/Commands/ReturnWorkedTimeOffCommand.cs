using System.Globalization;
using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Cancellation.Helpers;
using ONEVO.Application.Features.Leave.Cancellation.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Entitlement.Mappers;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Cancellation.Commands;

/// <summary>One day of one time off request that was given back; kept in the inbox journal so the undo is exact.</summary>
public sealed record ReturnedTimeOffDay(Guid LeaveRequestId, Guid AllocationId, string LeaveTypeName, decimal Hours, decimal PaidHours);

/// <summary>
/// Gives one past day of approved time off back because the employee worked on it: only that day's allocation is
/// cancelled and only its paid hours return to the balance, so the rest of the request stands. Sent by the attendance
/// alert decision, which checks that the caller reviews this employee; the caller also needs leave:approve.
/// </summary>
public sealed record ReturnWorkedTimeOffCommand(Guid EmployeeId, DateOnly WorkDate, IReadOnlyList<Guid> LeaveRequestIds)
    : IRequest<Result<IReadOnlyList<ReturnedTimeOffDay>>>;

/// <summary>Which day of which request an undo takes again.</summary>
public sealed record TimeOffDayKey(Guid LeaveRequestId, Guid AllocationId);

/// <summary>The undo of <see cref="ReturnWorkedTimeOffCommand"/>: the same days count as time off again.</summary>
public sealed record UndoReturnWorkedTimeOffCommand(Guid EmployeeId, DateOnly WorkDate, IReadOnlyList<TimeOffDayKey> Days)
    : IRequest<Result<IReadOnlyList<ReturnedTimeOffDay>>>;

public sealed class ReturnWorkedTimeOffCommandHandler(
    ICurrentUser currentUser, IEmployeeRepository employees, ILeaveCancellationRepository repository, IDateTimeProvider clock)
    : IRequestHandler<ReturnWorkedTimeOffCommand, Result<IReadOnlyList<ReturnedTimeOffDay>>>,
      IRequestHandler<UndoReturnWorkedTimeOffCommand, Result<IReadOnlyList<ReturnedTimeOffDay>>>
{
    public const string NotAllowed = "You need permission to approve time off to give this day back.";
    public const string NothingToReturn = "There is no time off left to give back for this day.";
    public const string ChangedSince = "This time off changed after your decision, so it can no longer be undone.";

    public async Task<Result<IReadOnlyList<ReturnedTimeOffDay>>> Handle(ReturnWorkedTimeOffCommand command, CancellationToken ct)
    {
        if (await RefusalAsync(command.EmployeeId, ct) is { } refusal)
            return refusal;

        var changes = new List<(LeaveCancellationState State, LeaveRequestDayAllocation Allocation)>();
        foreach (var requestId in command.LeaveRequestIds.Distinct())
        {
            var state = await repository.GetStateAsync(currentUser.TenantId, requestId, ct);
            if (state is null || state.Request.EmployeeId != command.EmployeeId || !StandsOn(state.Request, command.WorkDate))
                continue;
            var allocations = await repository.ListAllocationsAsync(currentUser.TenantId, requestId, ct);
            if (allocations.Count == 0)
                return Conflict(LeaveCancellationMessages.AllocationUnavailable);
            changes.AddRange(allocations
                .Where(a => a.LeaveDate == command.WorkDate && a.Status == LeaveRequestDayAllocationStatuses.Active)
                .Select(a => (state, a)));
        }
        if (changes.Count == 0)
            return Conflict(NothingToReturn);

        return await ApplyAsync(changes, giveBack: true, command.WorkDate, ct);
    }

    public async Task<Result<IReadOnlyList<ReturnedTimeOffDay>>> Handle(UndoReturnWorkedTimeOffCommand command, CancellationToken ct)
    {
        if (await RefusalAsync(command.EmployeeId, ct) is { } refusal)
            return refusal;

        var changes = new List<(LeaveCancellationState State, LeaveRequestDayAllocation Allocation)>();
        foreach (var day in command.Days)
        {
            var state = await repository.GetStateAsync(currentUser.TenantId, day.LeaveRequestId, ct);
            var allocation = (await repository.ListAllocationsAsync(currentUser.TenantId, day.LeaveRequestId, ct))
                .FirstOrDefault(a => a.Id == day.AllocationId);
            if (state is null || state.Request.EmployeeId != command.EmployeeId || !StandsOn(state.Request, command.WorkDate)
                || allocation is null || allocation.Status != LeaveRequestDayAllocationStatuses.Cancelled)
                return Conflict(ChangedSince);
            changes.Add((state, allocation));
        }

        return await ApplyAsync(changes, giveBack: false, command.WorkDate, ct);
    }

    private async Task<Result<IReadOnlyList<ReturnedTimeOffDay>>?> RefusalAsync(Guid employeeId, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<IReadOnlyList<ReturnedTimeOffDay>>.Forbidden(LeaveCancellationMessages.AuthRequired);
        var caller = await employees.GetByUserIdAsync(currentUser.TenantId, currentUser.UserId, ct);
        if (caller is null)
            return Result<IReadOnlyList<ReturnedTimeOffDay>>.Forbidden(LeaveCancellationMessages.NoEmployee);
        return caller.Id == employeeId || !currentUser.HasPermission(PermissionCatalog.Leave.Approve)
            ? Result<IReadOnlyList<ReturnedTimeOffDay>>.Forbidden(NotAllowed)
            : null;
    }

    private async Task<Result<IReadOnlyList<ReturnedTimeOffDay>>> ApplyAsync(
        IReadOnlyList<(LeaveCancellationState State, LeaveRequestDayAllocation Allocation)> changes, bool giveBack, DateOnly workDate,
        CancellationToken ct)
    {
        var now = clock.UtcNow;
        var day = workDate.ToString("dd MMM", CultureInfo.InvariantCulture);
        var returned = new List<ReturnedTimeOffDay>();
        foreach (var (state, allocation) in changes)
        {
            allocation.Status = giveBack ? LeaveRequestDayAllocationStatuses.Cancelled : LeaveRequestDayAllocationStatuses.Active;
            allocation.CancelledAt = giveBack ? now : null;
            // Touching the request makes its version check catch two reviewers deciding at once.
            state.Request.UpdatedAt = now;

            var hours = giveBack ? allocation.PaidHoursUnit : -allocation.PaidHoursUnit;
            if (state.Entitlement is not null && hours != 0m)
            {
                state.Entitlement.UsedHours = Math.Max(0m, state.Entitlement.UsedHours - hours);
                state.Entitlement.UpdatedAt = now;
                await repository.AddBalanceAuditAsync(new LeaveBalanceAudit
                {
                    Id = SequentialGuid.NewId(), TenantId = currentUser.TenantId, EmployeeId = state.Request.EmployeeId,
                    LeaveTypeId = state.Request.LeaveTypeId, ChangeType = LeaveBalanceChangeTypes.Adjustment, HoursChanged = hours,
                    BalanceAfter = LeaveEntitlementMapper.Remaining(state.Entitlement),
                    Reason = giveBack ? $"Worked on {day}: time off given back" : $"Undone: time off given back for {day}",
                    RelatedRequestId = state.Request.Id, CreatedAt = now, CreatedBy = currentUser.UserId,
                }, ct);
            }
            returned.Add(new ReturnedTimeOffDay(
                state.Request.Id, allocation.Id, state.LeaveTypeName, allocation.HoursUnit, allocation.PaidHoursUnit));
        }

        try
        {
            await repository.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return Conflict(LeaveCancellationMessages.Concurrency);
        }
        return Result<IReadOnlyList<ReturnedTimeOffDay>>.Success(returned);
    }

    /// <summary>Approved, or cancelled only from a later day on, so the time off still holds on this day.</summary>
    private static bool StandsOn(LeaveRequest request, DateOnly date) =>
        request.Status == LeaveRequestStatuses.Approved
        || (request.Status == LeaveRequestStatuses.Cancelled && request.PartialCancelEffectiveDate is DateOnly from && date < from);

    private static Result<IReadOnlyList<ReturnedTimeOffDay>> Conflict(string message) =>
        Result<IReadOnlyList<ReturnedTimeOffDay>>.Conflict(message);
}
