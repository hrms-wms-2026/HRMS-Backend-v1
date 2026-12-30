using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Policy.DTOs.Responses;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using IEmployeeProfileRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.Leave.Policy.Queries.ListLeaveApproverOptions;

/// <summary>Everyone who can be named as an approver on a policy, by name.</summary>
public sealed record ListLeaveApproverOptionsQuery : IRequest<Result<IReadOnlyList<LeaveApproverOption>>>;

public sealed class ListLeaveApproverOptionsQueryHandler
    : IRequestHandler<ListLeaveApproverOptionsQuery, Result<IReadOnlyList<LeaveApproverOption>>>
{
    private readonly ILeaveApproverDirectory _directory;
    private readonly IEmployeeProfileRepository _profiles;
    private readonly ICallerIdentityResolver _identity;
    private readonly ICurrentUser _currentUser;

    public ListLeaveApproverOptionsQueryHandler(
        ILeaveApproverDirectory directory, IEmployeeProfileRepository profiles, ICallerIdentityResolver identity, ICurrentUser currentUser)
    {
        _directory = directory;
        _profiles = profiles;
        _identity = identity;
        _currentUser = currentUser;
    }

    public async Task<Result<IReadOnlyList<LeaveApproverOption>>> Handle(ListLeaveApproverOptionsQuery request, CancellationToken ct)
    {
        var tenantId = _currentUser.TenantId;
        var eligible = await _directory.ListEligibleAsync(tenantId, ct);
        if (eligible.Count == 0)
            return Result<IReadOnlyList<LeaveApproverOption>>.Success([]);

        var ids = eligible.Keys.ToList();
        var positions = await _profiles.ListPositionNamesAsync(tenantId, ids, ct);
        var identities = await _identity.ResolveIdentitiesByEmployeeIdAsync(tenantId, ids, ct);
        return Result<IReadOnlyList<LeaveApproverOption>>.Success(eligible.Values
            .Select(e => new LeaveApproverOption(
                e.Id, $"{e.FirstName} {e.LastName}".Trim(), positions.GetValueOrDefault(e.Id), identities.GetValueOrDefault(e.Id)?.AvatarFileId))
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }
}
