using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;
using ONEVO.Application.Features.Leave.Blackout.Helpers;
using ONEVO.Application.Features.Leave.Blackout.Mappers;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Validation;
using ONEVO.Domain.Features.Leave.Blackout.Entities;
using ONEVO.Domain.Features.Leave.Common;

namespace ONEVO.Application.Features.Leave.Blackout.Queries.GetLeaveBlackoutImpact;

/// <summary>DEC-131: before HR saves a blackout, how many approved and pending requests it overlaps. Rejected and
/// cancelled requests are left out. Nothing is changed.</summary>
public record GetLeaveBlackoutImpactQuery(
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyList<Guid>? LegalEntityIds,
    IReadOnlyList<Guid>? DepartmentIds,
    IReadOnlyList<Guid>? LeaveTypeIds) : IRequest<Result<LeaveBlackoutImpactResponse>>;

public sealed class GetLeaveBlackoutImpactQueryHandler
    : IRequestHandler<GetLeaveBlackoutImpactQuery, Result<LeaveBlackoutImpactResponse>>
{
    private readonly ILeaveBlackoutRepository _blackouts;
    private readonly ICurrentUser _currentUser;

    public GetLeaveBlackoutImpactQueryHandler(ILeaveBlackoutRepository blackouts, ICurrentUser currentUser)
    {
        _blackouts = blackouts;
        _currentUser = currentUser;
    }

    public async Task<Result<LeaveBlackoutImpactResponse>> Handle(GetLeaveBlackoutImpactQuery request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeaveBlackoutImpactResponse>.Forbidden("Authentication required.");
        if (request.EndDate < request.StartDate)
            return Result<LeaveBlackoutImpactResponse>.Failure("End date must be on or after the start date.");
        if (request.EndDate.DayNumber - request.StartDate.DayNumber >= LeaveBlackoutLimits.MaxRangeDays)
            return Result<LeaveBlackoutImpactResponse>.Failure($"The range can be at most {LeaveBlackoutLimits.MaxRangeDays} days.");

        // A draft of the blackout being saved, matched with the same rules the warnings use.
        var draft = new LeaveBlackoutPeriod
        {
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            LegalEntityIds = request.LegalEntityIds?.ToArray() ?? [],
            DepartmentIds = request.DepartmentIds?.ToArray() ?? [],
            LeaveTypeIds = request.LeaveTypeIds?.ToArray() ?? []
        };

        var rows = await _blackouts.ListOverlappingRequestsAsync(_currentUser.TenantId, request.StartDate, request.EndDate, ct);
        var hits = rows
            .Where(r => r.Status is LeaveRequestStatuses.Approved or LeaveRequestStatuses.Pending)
            .Where(r => LeaveBlackoutRules.AppliesTo(draft, r.LegalEntityId, r.DepartmentId, r.LeaveTypeId))
            .ToList();

        return Result<LeaveBlackoutImpactResponse>.Success(new LeaveBlackoutImpactResponse(
            hits.Count(r => r.Status == LeaveRequestStatuses.Approved),
            hits.Count(r => r.Status == LeaveRequestStatuses.Pending),
            hits.Select(LeaveBlackoutMapper.ToImpactRequest).ToList()));
    }
}
