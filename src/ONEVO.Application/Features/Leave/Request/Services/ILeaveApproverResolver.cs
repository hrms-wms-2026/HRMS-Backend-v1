using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.Options;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;

namespace ONEVO.Application.Features.Leave.Request.Services;

public interface ILeaveApproverResolver
{
    /// <summary><paramref name="steps"/> are the policy version's approvers; none means the usual approver.</summary>
    Task<LeaveApproverResolution> ResolveAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<LeavePolicyVersionApprover> steps,
        CancellationToken ct = default);

    /// <summary><see cref="ResolveAsync"/> for many people at once, with the same answer per person.</summary>
    Task<IReadOnlyDictionary<Guid, LeaveApproverResolution>> ResolveManyAsync(
        Guid tenantId,
        IReadOnlyCollection<LeaveApproverQuestion> questions,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default);
}

/// <summary>One person's question for <see cref="ILeaveApproverResolver.ResolveManyAsync"/>.</summary>
public sealed record LeaveApproverQuestion(Employee Employee, IReadOnlyList<LeavePolicyVersionApprover> Steps);

public sealed record LeaveApproverResolution(IReadOnlyList<LeaveApproverResolutionRow> Approvers);

/// <summary><paramref name="Reason"/> says why this person was chosen (LeaveApproverReasons). For a delegate it is why
/// the person they cover for was chosen.</summary>
public sealed record LeaveApproverResolutionRow(
    Guid ApproverEmployeeId,
    int SequenceOrder,
    Guid? DelegatedFromApproverId,
    string Reason = "");

public static class LeaveApproverReasons
{
    public const string Manager = "manager";
    public const string PositionOwner = "position_owner";
    public const string DepartmentOwner = "department_owner";
    public const string Named = "named";
    /// <summary>HR, because the person has no manager or owner who can approve.</summary>
    public const string HrNoApprover = "hr_no_approver";
    /// <summary>HR, because the named person left or can no longer approve.</summary>
    public const string HrForNamed = "hr_for_named";

    public static string For(EmployeeApprovalRoute route) => route switch
    {
        { FromReportingStructure: true } or { Source: EmployeeApprovalRouteSource.ReportingLine } => Manager,
        { Source: EmployeeApprovalRouteSource.DepartmentCoverage } => DepartmentOwner,
        _ => PositionOwner,
    };
}

/// <summary>
/// Turns a policy's approver steps into people, in order. A step is a named person or the employee's usual approver.
/// The usual approver comes from the shared IEmployeeAuthorityResolver (position coverage, then
/// department coverage, then the reporting line - each candidate must hold leave:approve in the
/// employee's legal entity). When that finds nobody (e.g. the top of the org chart), the request
/// routes to one HR manager instead. An active delegation applies to every step.
/// </summary>
public sealed class LeaveApproverResolver : ILeaveApproverResolver
{
    public const string HrFallbackPermission = PermissionCatalog.Leave.Manage;
    public const string ApprovePermission = PermissionCatalog.Leave.Approve;

    private readonly IEmployeeAuthorityResolver _authority;
    private readonly ILeaveRequestRepository _requests;
    private readonly IPermissionRepository _permissions;
    private readonly IEmployeeRepository _employees;
    private readonly IDateTimeProvider _clock;
    private readonly ILeaveApproverDirectory _directory;

    public LeaveApproverResolver(
        IEmployeeAuthorityResolver authority,
        ILeaveRequestRepository requests,
        IPermissionRepository permissions,
        IEmployeeRepository employees,
        IDateTimeProvider clock,
        ILeaveApproverDirectory directory,
        IOptions<LeaveRequestOptions> options)
    {
        _authority = authority;
        _requests = requests;
        _permissions = permissions;
        _employees = employees;
        _clock = clock;
        _directory = directory;
        _ = options;
    }

    public async Task<LeaveApproverResolution> ResolveAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<LeavePolicyVersionApprover> steps,
        CancellationToken ct = default)
    {
        var naming = steps.Where(s => s.Kind == LeavePolicyApproverKinds.Person && s.EmployeeId != employeeId).ToList();
        var eligible = naming.Count == 0 ? NoOne : (await _directory.ListEligibleAsync(tenantId, ct)).Keys.ToHashSet();

        // Only what the steps need is looked up: a request is checked on every change in the form.
        var needsUsual = naming.Count == 0 || steps.Any(s => s.Kind != LeavePolicyApproverKinds.Person);
        var usual = needsUsual ? await ResolveAuthorityApproverAsync(tenantId, employeeId, ct) : null;
        var needsHr = (needsUsual && usual is null) || naming.Exists(s => s.EmployeeId is not { } id || !eligible.Contains(id));
        var hr = needsHr ? await ListHrApproversAsync(tenantId, ct) : [];

        var chosen = Choose(employeeId, steps, usual, eligible, hr);
        if (chosen.Count == 0 && !needsUsual)
        {
            // Every named person lapsed and HR cannot stand in: the usual approver, which was not looked up yet.
            usual = await ResolveAuthorityApproverAsync(tenantId, employeeId, ct);
            chosen = Choose(employeeId, steps, usual, eligible, hr);
        }
        var delegates = await _requests.ListActiveDelegatesAsync(
            tenantId, chosen.Select(c => c.EmployeeId).Distinct().ToList(), startDate, endDate, ct);
        return ApplyDelegates(employeeId, chosen, delegates);
    }

    public async Task<IReadOnlyDictionary<Guid, LeaveApproverResolution>> ResolveManyAsync(
        Guid tenantId,
        IReadOnlyCollection<LeaveApproverQuestion> questions,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default)
    {
        if (questions.Count == 0)
            return new Dictionary<Guid, LeaveApproverResolution>();

        var eligible = (await _directory.ListEligibleAsync(tenantId, ct)).Keys.ToHashSet();
        var hr = await ListHrApproversAsync(tenantId, ct);
        var usual = new Dictionary<Guid, EmployeeApprovalRoute>();
        foreach (var company in questions.Where(q => q.Employee.LegalEntityId is not null).GroupBy(q => q.Employee.LegalEntityId!.Value))
        {
            foreach (var (id, route) in await _authority.ResolveApproversAsync(new EmployeeApprovalRoutesRequest(
                company.Key, ApprovePermission, EmployeeAuthorityPurpose.TimeOffApproval, company.Select(q => q.Employee.Id).ToList()), ct))
                usual[id] = route;
        }

        var chosen = questions.ToDictionary(
            q => q.Employee.Id, q => Choose(q.Employee.Id, q.Steps, usual.GetValueOrDefault(q.Employee.Id), eligible, hr));
        var delegates = await _requests.ListActiveDelegatesAsync(
            tenantId, chosen.Values.SelectMany(c => c).Select(c => c.EmployeeId).Distinct().ToList(), startDate, endDate, ct);
        return chosen.ToDictionary(c => c.Key, c => ApplyDelegates(c.Key, c.Value, delegates));
    }

    private static readonly IReadOnlySet<Guid> NoOne = new HashSet<Guid>();

    private readonly record struct Choice(Guid EmployeeId, string Reason);

    /// <summary>The people the steps stand for, in order. The one place that decides it, for a request and for the map.
    /// <paramref name="hr"/> is in the order they stand in.</summary>
    private static List<Choice> Choose(
        Guid employeeId,
        IReadOnlyList<LeavePolicyVersionApprover> steps,
        EmployeeApprovalRoute? usual,
        IReadOnlySet<Guid> eligible,
        IReadOnlyList<Guid> hr)
    {
        // One HR person per step, never the requester: several would make every HR user approve under "all" or "in order".
        Choice? Hr(string reason) => hr.Where(id => id != employeeId).Select(id => (Choice?)new Choice(id, reason)).FirstOrDefault();
        var usualChoice = usual is null
            ? Hr(LeaveApproverReasons.HrNoApprover)
            : new Choice(usual.ApproverEmployeeId, LeaveApproverReasons.For(usual));

        var chosen = steps.OrderBy(s => s.SequenceOrder)
            // Nobody approves their own time off: a step that names the requester is left out.
            .Where(s => s.EmployeeId != employeeId)
            .Select(s => s.Kind != LeavePolicyApproverKinds.Person
                ? usualChoice
                : s.EmployeeId is { } named && eligible.Contains(named)
                    ? new Choice(named, LeaveApproverReasons.Named)
                    // The named person left or lost the permission: HR stands in, so the request is never stuck.
                    : Hr(LeaveApproverReasons.HrForNamed))
            .OfType<Choice>()
            .ToList();

        // No steps on the policy, or none left (it names only the requester): the usual approver.
        if (chosen.Count == 0 && usualChoice is { } only)
            chosen.Add(only);
        return chosen;
    }

    /// <summary>Duplicates are dropped after delegation: a delegate may be on the policy too, and each person decides once.</summary>
    private static LeaveApproverResolution ApplyDelegates(
        Guid employeeId, IReadOnlyList<Choice> chosen, IReadOnlyList<LeaveApprovalDelegateRow> delegates)
    {
        var byApprover = delegates
            .Where(row => row.DelegateEmployeeId != employeeId)
            .GroupBy(row => row.ApproverEmployeeId)
            .ToDictionary(g => g.Key, g => g.First().DelegateEmployeeId);

        return new LeaveApproverResolution(chosen
            .Select(c => byApprover.TryGetValue(c.EmployeeId, out var delegateId)
                ? (Approver: delegateId, DelegatedFrom: (Guid?)c.EmployeeId, c.Reason)
                : (Approver: c.EmployeeId, DelegatedFrom: null, c.Reason))
            .DistinctBy(row => row.Approver)
            .Select((row, index) => new LeaveApproverResolutionRow(row.Approver, index + 1, row.DelegatedFrom, row.Reason))
            .ToList());
    }

    /// <summary>The shared authority route's approver, or null when it finds none. The resolver
    /// takes tenant context from ICurrentUser, which is the submitting user in this tenant.</summary>
    private async Task<EmployeeApprovalRoute?> ResolveAuthorityApproverAsync(Guid tenantId, Guid employeeId, CancellationToken ct)
    {
        var employee = await _employees.GetByIdAsync(tenantId, employeeId, ct);
        if (employee?.LegalEntityId is not { } legalEntityId)
            return null;

        var route = await _authority.ResolveApproverAsync(new EmployeeApprovalRouteRequest(
            employeeId, legalEntityId, ApprovePermission, EmployeeAuthorityPurpose.TimeOffApproval), ct);
        return route.IsSuccess ? route.Value : null;
    }

    /// <summary>
    /// Everyone in HR who can stand in, lowest employee number first: they hold both leave:manage and leave:approve
    /// (the approve endpoints are gated on the latter) and have not left.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> ListHrApproversAsync(Guid tenantId, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var managers = await _permissions.ListUserIdsWithPermissionCodeAsync(tenantId, HrFallbackPermission, now, ct);
        if (managers.Count == 0)
            return [];

        var approvers = await _permissions.ListUserIdsWithPermissionCodeAsync(tenantId, ApprovePermission, now, ct);
        var userIds = managers.Intersect(approvers).ToList();
        if (userIds.Count == 0)
            return [];

        var today = _clock.Today;
        var employees = await _employees.GetByUserIdsAsync(tenantId, userIds, ct);
        return employees
            .Where(e => e.TerminationDate is null || e.TerminationDate > today)
            .OrderBy(e => e.EmployeeNumber, StringComparer.Ordinal)
            .ThenBy(e => e.Id)
            .Select(e => e.Id)
            .ToList();
    }
}
