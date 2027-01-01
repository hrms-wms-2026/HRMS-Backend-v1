using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Hierarchy;
using ONEVO.Application.Features.WorkManagement.ProjectMembers.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Projects.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Application.Features.WorkManagement.Tasks.Services;

public sealed class TaskAccessResolver : ITaskAccessResolver
{
    private readonly ICallerIdentityResolver _identity;
    private readonly IWorkTaskRepository _tasks;
    private readonly IProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IWorkHierarchyService _hierarchy;
    private readonly IPermissionResolver _permissionResolver;
    private readonly ITaskCoverReader? _covers;

    public TaskAccessResolver(
        ICallerIdentityResolver identity, IWorkTaskRepository tasks, IProjectRepository projects,
        IProjectMemberRepository members, IPermissionResolver permissionResolver,
        IWorkHierarchyService hierarchy, ITaskCoverReader? covers = null)
    {
        _identity = identity;
        _tasks = tasks;
        _projects = projects;
        _members = members;
        _hierarchy = hierarchy;
        _permissionResolver = permissionResolver;
        _covers = covers;
    }

    public async Task<Result<TaskAccessContext>> ResolveViewableTaskAsync(
        Guid tenantId, Guid userId, Guid taskId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
            return Result<TaskAccessContext>.Forbidden("Tenant context missing.");

        var callerEmployeeId = await _identity.ResolveCallerEmployeeIdAsync(tenantId, userId, ct);
        if (callerEmployeeId is null)
            return Result<TaskAccessContext>.Forbidden("No employee record for the current user.");

        var task = await _tasks.GetByIdForTenantAsync(tenantId, taskId, ct);
        if (task is null)
            return Result<TaskAccessContext>.NotFound("Task not found.");

        var project = await _projects.GetByIdForTenantAsync(tenantId, task.ProjectId, ct);
        if (project is null || !project.IsActive)
            return Result<TaskAccessContext>.NotFound("Task not found.");

        var permissions = await _permissionResolver.ResolveAsync(userId, tenantId, null, ct);
        var hasReadPermission = permissions.Contains(PermissionCatalog.SuperAdmin);

        if (task.VisibilityScope == WorkTaskVisibilityScopes.Assignees)
        {
            if (hasReadPermission || task.CreatedById == userId || project.LeadId == callerEmployeeId.Value
                || await _tasks.IsAssignedToEmployeeAsync(task.Id, callerEmployeeId.Value, ct))
                return Result<TaskAccessContext>.Success(new TaskAccessContext(task, callerEmployeeId.Value));

            return await CoveringOrNotFoundAsync(tenantId, task, callerEmployeeId.Value, ct);
        }

        if (!hasReadPermission)
        {
            var accessibleObjectiveIds =
                (await _hierarchy.LoadTreeAsync(tenantId, project.Id, ct)).AtOrBelow(
                    await _members.GetActiveObjectiveIdsForEmployeeInProjectAsync(tenantId, project.Id, callerEmployeeId.Value, ct));
            if (!accessibleObjectiveIds.Contains(task.ObjectiveId))
                return await CoveringOrNotFoundAsync(tenantId, task, callerEmployeeId.Value, ct);
        }

        return Result<TaskAccessContext>.Success(new TaskAccessContext(task, callerEmployeeId.Value));
    }

    /// <summary>Someone covering this task today may open it without being in the project; nothing else opens up.</summary>
    private async Task<Result<TaskAccessContext>> CoveringOrNotFoundAsync(Guid tenantId, WorkTask task, Guid employeeId, CancellationToken ct)
        => _covers is not null && await _covers.IsCoveringAsync(tenantId, task.Id, employeeId, ct)
            ? Result<TaskAccessContext>.Success(new TaskAccessContext(task, employeeId))
            : Result<TaskAccessContext>.NotFound("Task not found.");

    public async Task<IReadOnlyList<WorkTask>> ResolveViewableTasksAsync(
        Guid tenantId, Guid userId, IReadOnlyList<WorkTask> tasks, CancellationToken ct = default)
    {
        if (tasks.Count == 0)
            return tasks;
        if (tenantId == Guid.Empty)
            return Array.Empty<WorkTask>();

        var callerEmployeeId = await _identity.ResolveCallerEmployeeIdAsync(tenantId, userId, ct);
        if (callerEmployeeId is null)
            return Array.Empty<WorkTask>();

        var permissions = await _permissionResolver.ResolveAsync(userId, tenantId, null, ct);
        var hasReadPermission = permissions.Contains(PermissionCatalog.SuperAdmin);

        // Projects, memberships and Module trees are each loaded once for every project in the list
        // (Improvements task 14), not once per project.
        var projects = (await _projects.ListByIdsAsync(tenantId, tasks.Select(t => t.ProjectId).Distinct().ToList(), ct))
            .Where(p => p.IsActive)
            .ToDictionary(p => p.Id);
        var accessibleObjectiveIds = new Dictionary<Guid, IReadOnlySet<Guid>>();
        if (!hasReadPermission && projects.Count > 0)
        {
            var activeProjectIds = projects.Keys.ToList();
            var memberObjectiveIds = await _members.GetActiveObjectiveIdsForEmployeeInProjectsAsync(
                tenantId, activeProjectIds, callerEmployeeId.Value, ct);
            var trees = await _hierarchy.LoadTreesAsync(tenantId, activeProjectIds, ct);
            foreach (var projectId in activeProjectIds)
                accessibleObjectiveIds[projectId] = trees[projectId].AtOrBelow(
                    memberObjectiveIds.GetValueOrDefault(projectId) ?? Array.Empty<Guid>());
        }

        var privateTasks = tasks.Where(t => t.VisibilityScope == WorkTaskVisibilityScopes.Assignees).ToList();
        var assignments = privateTasks.Count == 0
            ? new Dictionary<Guid, IReadOnlyList<Guid>>()
            : await _tasks.GetAssignedEmployeeIdsByTaskIdsAsync(privateTasks.Select(t => t.Id).ToList(), ct);

        var visible = new List<WorkTask>();
        foreach (var task in tasks)
        {
            if (!projects.TryGetValue(task.ProjectId, out var project))
                continue;

            if (task.VisibilityScope == WorkTaskVisibilityScopes.Assignees)
            {
                if (hasReadPermission || task.CreatedById == userId || project.LeadId == callerEmployeeId.Value
                    || assignments.GetValueOrDefault(task.Id, Array.Empty<Guid>()).Contains(callerEmployeeId.Value))
                    visible.Add(task);
                continue;
            }

            if (hasReadPermission
                || accessibleObjectiveIds.TryGetValue(task.ProjectId, out var allowed) && allowed.Contains(task.ObjectiveId))
                visible.Add(task);
        }

        return visible;
    }

    public async Task<IReadOnlyList<WorkTask>> FilterViewableTasksAsync(
        Guid tenantId, Guid userId, Guid callerEmployeeId,
        IReadOnlyList<WorkTask> tasks, CancellationToken ct = default)
    {
        if (tasks.Count == 0)
            return tasks;

        var privateTasks = tasks
            .Where(task => task.VisibilityScope == WorkTaskVisibilityScopes.Assignees)
            .ToList();
        if (privateTasks.Count == 0)
            return tasks;

        var permissions = await _permissionResolver.ResolveAsync(userId, tenantId, null, ct);
        if (permissions.Contains(PermissionCatalog.SuperAdmin))
            return tasks;

        var assignments = await _tasks.GetAssignedEmployeeIdsByTaskIdsAsync(
            privateTasks.Select(task => task.Id).ToList(), ct);
        var projectLeads = (await _projects.ListByIdsAsync(
                tenantId, privateTasks.Select(task => task.ProjectId).Distinct().ToList(), ct))
            .ToDictionary(project => project.Id, project => project.LeadId);

        return tasks.Where(task =>
            task.VisibilityScope != WorkTaskVisibilityScopes.Assignees
            || task.CreatedById == userId
            || projectLeads.GetValueOrDefault(task.ProjectId) == callerEmployeeId
            || assignments.GetValueOrDefault(task.Id, Array.Empty<Guid>()).Contains(callerEmployeeId)).ToList();
    }
}
