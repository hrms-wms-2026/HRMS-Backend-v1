using ONEVO.Application.Features.Leave.Approval.DTOs.Responses;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Helpers;
using ONEVO.Application.Features.Leave.Blackout.Services;

namespace ONEVO.Application.Features.Leave.Approval.Services;

/// <summary>
/// The approver's company blackout warning (MTG-12). Recomputed every time the request is opened or decided, so a
/// request submitted before the blackout existed still shows it (DEC-131). Uses the request's UTC calendar days,
/// like the calendar conflicts next to it.
/// </summary>
public static class LeaveApprovalBlackoutWarnings
{
    public static async Task<IReadOnlyList<LeaveApprovalWarningResponse>> BuildAsync(
        ILeaveBlackoutWarningService blackouts, Guid tenantId, LeaveApprovalState state, CancellationToken ct)
    {
        var matches = await blackouts.FindMatchingAsync(
            tenantId,
            state.Employee.LegalEntityId,
            state.Employee.DepartmentId,
            state.Request.LeaveTypeId,
            DateOnly.FromDateTime(state.Request.StartAt.UtcDateTime),
            DateOnly.FromDateTime(state.Request.EndAt.UtcDateTime),
            ct);
        return matches.Count == 0
            ? []
            : [new LeaveApprovalWarningResponse(LeaveBlackoutRules.WarningCode, LeaveBlackoutRules.ApproverWarning(matches))];
    }
}
