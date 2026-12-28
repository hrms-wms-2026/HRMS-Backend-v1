using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;

namespace ONEVO.Application.Features.WorkManagement.Projects.Queries.SearchProjectMemberCandidates;

/// <summary>
/// The "Add members" picker's source for projects. It lists exactly who AddProjectMemberCommand accepts:
/// every active employee in the tenant. The employee directory (GET /employees) is not used because it is
/// relationship-scoped (a creator only saw the people they manage) and paged at 50, so the picker
/// did not show everyone. Name and avatar (the same display data GET /employees/{id}/identity gives any
/// signed-in user) plus position and department names, so the picker can tell people apart.
/// </summary>
public sealed class SearchProjectMemberCandidatesQueryHandler
    : IRequestHandler<SearchProjectMemberCandidatesQuery, Result<IReadOnlyList<ProjectMemberCandidateResponse>>>
{
    /// <summary>Enough for the whole staff list of any current tenant; past it, searching by name still finds everyone.</summary>
    public const int MaxResults = 500;

    private readonly ICurrentUser _currentUser;
    private readonly ICallerIdentityResolver _identity;
    private readonly IConversationPeopleDirectory _directory;
    private readonly IEmployeeRepository _employees;
    private readonly IDepartmentRepository _departments;

    public SearchProjectMemberCandidatesQueryHandler(
        ICurrentUser currentUser,
        ICallerIdentityResolver identity,
        IConversationPeopleDirectory directory,
        IEmployeeRepository employees,
        IDepartmentRepository departments)
    {
        _currentUser = currentUser;
        _identity = identity;
        _directory = directory;
        _employees = employees;
        _departments = departments;
    }

    public async Task<Result<IReadOnlyList<ProjectMemberCandidateResponse>>> Handle(SearchProjectMemberCandidatesQuery query, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<IReadOnlyList<ProjectMemberCandidateResponse>>.Forbidden("Authentication required.");
        var tenantId = _currentUser.TenantId;
        if (tenantId == Guid.Empty)
            return Result<IReadOnlyList<ProjectMemberCandidateResponse>>.Forbidden("Tenant context missing.");

        var ids = await _directory.SearchActiveAsync(tenantId, query.Search?.Trim(), MaxResults, ct);
        if (ids.Count == 0)
            return Result<IReadOnlyList<ProjectMemberCandidateResponse>>.Success([]);

        var people = await _identity.ResolveIdentitiesByEmployeeIdAsync(tenantId, ids, ct);
        var positions = await _employees.ListPositionNamesAsync(tenantId, ids, ct);
        var employees = await _employees.ListByIdsAsync(tenantId, ids, ct);
        var departmentIds = employees.Values
            .Where(e => e.DepartmentId.HasValue)
            .Select(e => e.DepartmentId!.Value)
            .Distinct()
            .ToList();
        var departments = departmentIds.Count == 0
            ? new Dictionary<Guid, ONEVO.Domain.Features.OrgStructure.Entities.Department>()
            : await _departments.GetByIdsAsync(tenantId, departmentIds, ct);

        string? DepartmentOf(Guid id) =>
            employees.TryGetValue(id, out var e) && e.DepartmentId is { } dep && departments.TryGetValue(dep, out var d)
                ? d.Name
                : null;

        return Result<IReadOnlyList<ProjectMemberCandidateResponse>>.Success(ids
            .Where(people.ContainsKey)
            .Select(id => new ProjectMemberCandidateResponse(
                id,
                people[id].Name,
                people[id].AvatarFileId,
                positions.TryGetValue(id, out var position) ? position : null,
                DepartmentOf(id)))
            .ToList());
    }
}
