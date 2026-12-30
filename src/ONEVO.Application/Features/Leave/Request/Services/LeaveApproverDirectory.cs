using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Policy.Commands.Common;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;

namespace ONEVO.Application.Features.Leave.Request.Services;

/// <summary>Who in the company can approve time off now: employees who hold leave:approve and have not left.</summary>
public interface ILeaveApproverDirectory
{
    Task<IReadOnlyDictionary<Guid, Employee>> ListEligibleAsync(Guid tenantId, CancellationToken ct = default);
}

public sealed class LeaveApproverDirectory : ILeaveApproverDirectory
{
    private readonly IPermissionRepository _permissions;
    private readonly IEmployeeRepository _employees;
    private readonly IDateTimeProvider _clock;

    public LeaveApproverDirectory(IPermissionRepository permissions, IEmployeeRepository employees, IDateTimeProvider clock)
    {
        _permissions = permissions;
        _employees = employees;
        _clock = clock;
    }

    public async Task<IReadOnlyDictionary<Guid, Employee>> ListEligibleAsync(Guid tenantId, CancellationToken ct = default)
    {
        var userIds = await _permissions.ListUserIdsWithPermissionCodeAsync(tenantId, PermissionCatalog.Leave.Approve, _clock.UtcNow, ct);
        if (userIds.Count == 0)
            return new Dictionary<Guid, Employee>();
        var today = _clock.Today;
        var employees = await _employees.GetByUserIdsAsync(tenantId, userIds.Distinct().ToList(), ct);
        return employees
            .Where(e => e.TerminationDate is null || e.TerminationDate > today)
            .DistinctBy(e => e.Id)
            .ToDictionary(e => e.Id);
    }
}

/// <summary>The check for named approvers that needs the database, run wherever policy rules are saved.</summary>
public static class LeavePolicyNamedApprovers
{
    public const string NotEligible =
        "Some of the chosen approvers can't approve time off. Choose someone else, or give them the permission first.";

    public static async Task<bool> AreEligibleAsync(
        ILeaveApproverDirectory directory, Guid tenantId, LeavePolicyRulesInput rules, CancellationToken ct)
    {
        if (rules.ApprovalMode == LeaveApprovalModes.None)
            return true;
        var named = rules.Approvers.Select(a => a.EmployeeId).OfType<Guid>().ToList();
        if (named.Count == 0)
            return true;
        var eligible = await directory.ListEligibleAsync(tenantId, ct);
        return named.TrueForAll(eligible.ContainsKey);
    }
}
