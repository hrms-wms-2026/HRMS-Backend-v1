using ONEVO.Application.Features.Leave.Blackout.Helpers;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Application.Features.Leave.Blackout.Services;

/// <summary>Finds the company blackouts a leave request falls in. Used by the submission evaluator (employee warning)
/// and the approval detail / decision paths (approver warning). Never a failure (DEC-130).</summary>
public interface ILeaveBlackoutWarningService
{
    Task<IReadOnlyList<LeaveBlackoutPeriod>> FindMatchingAsync(
        Guid tenantId,
        Guid? legalEntityId,
        Guid? departmentId,
        Guid leaveTypeId,
        DateOnly start,
        DateOnly end,
        CancellationToken ct);
}

public sealed class LeaveBlackoutWarningService : ILeaveBlackoutWarningService
{
    private readonly ILeaveBlackoutRepository _blackouts;

    public LeaveBlackoutWarningService(ILeaveBlackoutRepository blackouts)
    {
        _blackouts = blackouts;
    }

    public async Task<IReadOnlyList<LeaveBlackoutPeriod>> FindMatchingAsync(
        Guid tenantId,
        Guid? legalEntityId,
        Guid? departmentId,
        Guid leaveTypeId,
        DateOnly start,
        DateOnly end,
        CancellationToken ct)
    {
        var overlapping = await _blackouts.ListActiveOverlappingAsync(tenantId, start, end, ct);
        return LeaveBlackoutRules.Matching(overlapping, legalEntityId, departmentId, leaveTypeId, start, end);
    }
}
