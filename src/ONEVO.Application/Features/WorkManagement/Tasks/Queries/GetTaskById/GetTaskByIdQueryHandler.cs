using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.WorkManagement.Approvals.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.CalendarEvents.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Hierarchy;
using ONEVO.Application.Features.WorkManagement.ProjectMembers.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Projects.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.DTOs.Responses;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.Services;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Domain.Features.WorkManagement.Approvals.Entities;
using ONEVO.Application.Features.WorkManagement.Meetings.Services;

namespace ONEVO.Application.Features.WorkManagement.Tasks.Queries.GetTaskById;

public sealed class GetTaskByIdQueryHandler : IRequestHandler<GetTaskByIdQuery, Result<WorkTaskResponse>>
{
    private readonly ICurrentUser _currentUser;
    private readonly ICallerIdentityResolver _identity;
    private readonly IWorkTaskRepository _tasks;
    private readonly IProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IWorkHierarchyService _hierarchy;
    private readonly IPermissionResolver _permissionResolver;
    private readonly ITaskAssignmentRepository _assignments;
    private readonly ITaskClockingSessionRepository _sessions;
    private readonly ICalendarEventRepository _calendarEvents;
    private readonly IEntityAssetRepository _entityAssets;
    private readonly IWorkApprovalRequestRepository _approvalRequests;
    private readonly ITaskAccessResolver? _taskAccess;

    private const string NotFoundForDelegate = "Task not found.";
    private readonly IDelegateAccess? _delegateAccess;

    public GetTaskByIdQueryHandler(
        ICurrentUser currentUser,
        ICallerIdentityResolver identity,
        IWorkTaskRepository tasks,
        IProjectRepository projects,
        IProjectMemberRepository members,
        IPermissionResolver permissionResolver,
        ITaskAssignmentRepository assignments,
        ITaskClockingSessionRepository sessions,
        ICalendarEventRepository calendarEvents,
        IEntityAssetRepository entityAssets,
        IWorkHierarchyService hierarchy,
        IWorkApprovalRequestRepository approvalRequests,
        ITaskAccessResolver? taskAccess = null,
        IDelegateAccess? delegateAccess = null)
    {
        _currentUser = currentUser;
        _identity = identity;
        _tasks = tasks;
        _projects = projects;
        _members = members;
        _hierarchy = hierarchy;
        _permissionResolver = permissionResolver;
        _assignments = assignments;
        _sessions = sessions;
        _calendarEvents = calendarEvents;
        _entityAssets = entityAssets;
        _approvalRequests = approvalRequests;
        _taskAccess = taskAccess;
        _delegateAccess = delegateAccess;
    }

    public async Task<Result<WorkTaskResponse>> Handle(GetTaskByIdQuery request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<WorkTaskResponse>.Forbidden("Authentication required.");

        var tenantId = _currentUser.TenantId;
        var userId = _currentUser.UserId;
        if (tenantId == Guid.Empty)
            return Result<WorkTaskResponse>.Forbidden("Tenant context missing.");

        var callerEmployeeId = await _identity.ResolveCallerEmployeeIdAsync(tenantId, userId, ct);
        if (callerEmployeeId is null)
            return Result<WorkTaskResponse>.Forbidden("No employee record for the current user.");

        // Delegate task planning (2026-11-11): a planning delegate reads as the principal (their ids go into the access
        // checks below; the signed-in user is unchanged), and only within the principal's assigned work.
        var subjectEmployeeId = callerEmployeeId.Value;
        var subjectUserId = userId;
        if (request.ForEmployeeId is Guid forEmployeeId && forEmployeeId != callerEmployeeId.Value)
        {
            if (_delegateAccess is null
                || await _delegateAccess.PlanningSubjectAsync(tenantId, callerEmployeeId.Value, forEmployeeId, ct) is not { } principal
                || !await _delegateAccess.CanReadTaskAsync(tenantId, principal.EmployeeId, request.TaskId, ct))
                return Result<WorkTaskResponse>.NotFound(NotFoundForDelegate);
            (subjectEmployeeId, subjectUserId) = (principal.EmployeeId, principal.UserId);
        }

        var task = await _tasks.GetByIdForTenantAsync(tenantId, request.TaskId, ct);
        if (task is null)
            return Result<WorkTaskResponse>.NotFound("Task not found.");

        var project = await _projects.GetByIdForTenantAsync(tenantId, task.ProjectId, ct);
        if (project is null || !project.IsActive)
            return Result<WorkTaskResponse>.NotFound("Task not found.");

        var permissions = await _permissionResolver.ResolveAsync(subjectUserId, tenantId, null, ct);
        var hasReadPermission = permissions.Contains(PermissionCatalog.SuperAdmin);
        if (!hasReadPermission)
        {
            var accessibleObjectiveIds =
                (await _hierarchy.LoadTreeAsync(tenantId, project.Id, ct)).AtOrBelow(
                    await _members.GetActiveObjectiveIdsForEmployeeInProjectAsync(tenantId, project.Id, subjectEmployeeId, ct));
            if (!accessibleObjectiveIds.Contains(task.ObjectiveId))
                return Result<WorkTaskResponse>.NotFound("Task not found.");
        }

        if (_taskAccess is not null && task.VisibilityScope == WorkTaskVisibilityScopes.Assignees)
        {
            var access = await _taskAccess.ResolveViewableTaskAsync(tenantId, subjectUserId, task.Id, ct);
            if (!access.IsSuccess)
                return Result<WorkTaskResponse>.Failure(access.Error!, access.StatusCode ?? 404);
        }

        var assignments = await _assignments.GetByTaskIdsAsync(new[] { task.Id }, ct);
        var assigneeIds = (IReadOnlyList<Guid>)assignments.Select(a => a.EmployeeId).ToList();

        var openSessions = await _sessions.GetOpenSessionsForTasksAsync(tenantId, new[] { task.Id }, ct);
        var totalLoggedMinutes = await _sessions.GetTotalClosedSessionMinutesForTasksAsync(tenantId, new[] { task.Id }, ct);

        var activeEventLink = (await _calendarEvents.ListActiveTaskLinksForTasksAsync(tenantId, new[] { task.Id }, ct))
            .FirstOrDefault();

        var attachments = (await _entityAssets.ListByOwnerAsync(tenantId, EntityAssetOwnerTypes.Task, task.Id, ct))
            .Where(a => a.AssetPurpose == UploadPurposeCatalog.TaskAttachment)
            .Select(a => new TaskAttachmentDto(a.FileRecordId, a.OriginalFileName, a.FileSizeBytes, a.ContentType))
            .ToList();

        var pendingTaskIds = await _approvalRequests.GetPendingTargetIdsAsync(
            tenantId, WorkTargetTypes.Task, new[] { task.Id }, ct) ?? new HashSet<Guid>();

        var response = new WorkTaskResponse(
            task.Id, task.ObjectiveId, task.ShortId, task.Title, task.Description, task.CategoryId, task.StatusId,
            task.Priority, task.StoryPoints, task.DueDate, task.EstimatedHours, task.CompletedHours, task.ProgressPercent, task.SprintId,
            assigneeIds,
            openSessions.TryGetValue(task.Id, out var openSession) ? openSession.EmployeeId : (Guid?)null,
            openSession?.ClockInAt,
            totalLoggedMinutes.GetValueOrDefault(task.Id, 0),
            activeEventLink?.CalendarEventId,
            activeEventLink?.EventName,
            attachments,
            ParentTaskId: task.ParentTaskId, CreatedAt: task.CreatedAt,
            HasPendingApproval: pendingTaskIds.Contains(task.Id),
            TaskKind: task.TaskKind, VisibilityScope: task.VisibilityScope);

        return Result<WorkTaskResponse>.Success(response);
    }
}
