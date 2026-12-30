using MediatR;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Policy.DTOs.Responses;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Application.Features.Leave.Type.RepositoryInterfaces;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using IEmployeeProfileRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.Leave.Policy.Queries.GetLeaveApproverMap;

/// <summary>Who would approve each person's time off of one type if they asked today, and who else has permission to approve.</summary>
public sealed record GetLeaveApproverMapQuery(Guid LeaveTypeId) : IRequest<Result<LeaveApproverMapResponse>>;

public sealed class GetLeaveApproverMapQueryHandler : IRequestHandler<GetLeaveApproverMapQuery, Result<LeaveApproverMapResponse>>
{
    private readonly ILeaveTypeRepository _types;
    private readonly ILeavePolicyResolver _policies;
    private readonly ILeaveApproverResolver _approvers;
    private readonly ILeaveApproverDirectory _directory;
    private readonly IEmployeeRepository _employees;
    private readonly IEmployeeProfileRepository _profiles;
    private readonly IEntityAssetRepository _assets;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public GetLeaveApproverMapQueryHandler(
        ILeaveTypeRepository types, ILeavePolicyResolver policies, ILeaveApproverResolver approvers, ILeaveApproverDirectory directory,
        IEmployeeRepository employees, IEmployeeProfileRepository profiles, IEntityAssetRepository assets, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _types = types;
        _policies = policies;
        _approvers = approvers;
        _directory = directory;
        _employees = employees;
        _profiles = profiles;
        _assets = assets;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<LeaveApproverMapResponse>> Handle(GetLeaveApproverMapQuery request, CancellationToken ct)
    {
        var tenantId = _currentUser.TenantId;
        var today = _clock.Today;
        var type = await _types.GetByIdAsync(tenantId, request.LeaveTypeId, ct);
        if (type is null)
            return Result<LeaveApproverMapResponse>.NotFound("Time off type not found.");

        var staff = (await _employees.ListActiveByLegalEntityAsync(tenantId, null, ct))
            .Where(e => e.TerminationDate is null || e.TerminationDate > today)
            .ToList();
        var eligible = await _directory.ListEligibleAsync(tenantId, ct);
        var policyByEmployee = (await _policies.ResolveForEmployeesAsync(tenantId, staff.Select(e => e.Id).ToList(), today, ct))
            .Select(p => (p.Key, Policy: p.Value.FirstOrDefault(r => r.LeaveTypeId == type.Id)))
            .Where(p => p.Policy is not null)
            .ToDictionary(p => p.Key, p => p.Policy!);

        var asked = staff
            .Where(e => LeaveGenderRestrictions.Allows(type.ApplicableGender, e.Gender)
                && policyByEmployee.TryGetValue(e.Id, out var policy) && policy.Version.ApprovalMode != LeaveApprovalModes.None)
            .Select(e => new LeaveApproverQuestion(e, policyByEmployee[e.Id].Approvers))
            .ToList();
        var resolutions = await _approvers.ResolveManyAsync(tenantId, asked, today, today, ct);

        var routes = staff.Select(e => ToRoute(
            e, type.ApplicableGender, policyByEmployee.GetValueOrDefault(e.Id), resolutions.GetValueOrDefault(e.Id), eligible)).ToList();
        return Result<LeaveApproverMapResponse>.Success(new LeaveApproverMapResponse(
            type.Id, await PeopleAsync(tenantId, staff, routes, eligible, ct), routes));
    }

    private static LeaveApproverMapRoute ToRoute(
        Employee employee, string applicableGender, ResolvedLeavePolicy? policy, LeaveApproverResolution? resolution,
        IReadOnlyDictionary<Guid, Employee> eligible)
    {
        if (!LeaveGenderRestrictions.Allows(applicableGender, employee.Gender))
            return new LeaveApproverMapRoute(employee.Id, LeaveApproverMapOutcomes.NotOffered, null, null, null, [], []);
        if (policy is null)
            return new LeaveApproverMapRoute(employee.Id, LeaveApproverMapOutcomes.NoPolicy, null, null, null, [], []);

        var steps = (resolution?.Approvers ?? [])
            .Select(a => new LeaveApproverMapStep(a.ApproverEmployeeId, a.Reason, a.DelegatedFromApproverId))
            .ToList();
        var outcome = policy.Version.ApprovalMode == LeaveApprovalModes.None ? LeaveApproverMapOutcomes.Automatic
            : steps.Count == 0 ? LeaveApproverMapOutcomes.Nobody
            : LeaveApproverMapOutcomes.Approvers;
        var lapsed = policy.Approvers
            .Select(a => a.EmployeeId).OfType<Guid>()
            .Where(id => id != employee.Id && !eligible.ContainsKey(id))
            .ToList();
        return new LeaveApproverMapRoute(
            employee.Id, outcome, policy.PolicyId, policy.PolicyName, policy.Version.ApprovalMode, steps, lapsed);
    }

    /// <summary>The staff, plus anyone a route or a policy names who is not among them (such as someone who left).</summary>
    private async Task<IReadOnlyList<LeaveApproverMapPerson>> PeopleAsync(
        Guid tenantId, IReadOnlyList<Employee> staff, IReadOnlyList<LeaveApproverMapRoute> routes,
        IReadOnlyDictionary<Guid, Employee> eligible, CancellationToken ct)
    {
        var known = staff.Concat(eligible.Values).DistinctBy(e => e.Id).ToDictionary(e => e.Id);
        var missing = routes
            .SelectMany(r => r.Approvers.SelectMany(a => new[] { a.EmployeeId, a.CoversForEmployeeId ?? a.EmployeeId }).Concat(r.CanNoLongerApprove))
            .Where(id => !known.ContainsKey(id)).Distinct().ToList();
        if (missing.Count > 0)
        {
            foreach (var (id, employee) in await _employees.ListByIdsAsync(tenantId, missing, ct))
                known[id] = employee;
        }

        var ids = known.Keys.ToList();
        var positions = await _profiles.ListPositionNamesAsync(tenantId, ids, ct);
        var avatars = await _assets.GetPrimaryFileIdsByOwnerAsync(
            tenantId, EntityAssetOwnerTypes.Employee, ids, UploadPurposeCatalog.EmployeeAvatar, ct);
        return known.Values
            .Select(e => new LeaveApproverMapPerson(
                e.Id, $"{e.FirstName} {e.LastName}".Trim(), positions.GetValueOrDefault(e.Id),
                avatars.TryGetValue(e.Id, out var avatar) ? avatar : null, eligible.ContainsKey(e.Id)))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
