using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Labels.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Projects.DTOs.Responses;
using ONEVO.Application.Features.WorkManagement.Projects.Helpers;
using ONEVO.Application.Features.WorkManagement.Projects.Mappers;
using ONEVO.Application.Features.WorkManagement.Projects.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.ProjectMembers.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Meetings.Services;

namespace ONEVO.Application.Features.WorkManagement.Projects.Queries.GetProjectById;

public class GetProjectByIdQueryHandler : IRequestHandler<GetProjectByIdQuery, Result<ProjectDetailResponse>>
{
    private const int MaxLabels = 5;
    private const int MaxMembers = 50;

    private readonly ICurrentUser _currentUser;
    private readonly ICallerIdentityResolver _identity;
    private readonly IProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IPermissionResolver _permissionResolver;
    private readonly IEntityAssetRepository _entityAssets;
    private readonly ILabelRepository _labels;

    private const string NotFoundForDelegate = "Project not found.";
    private readonly IDelegateAccess? _delegateAccess;

    public GetProjectByIdQueryHandler(
        ICurrentUser currentUser,
        ICallerIdentityResolver identity,
        IProjectRepository projects,
        IProjectMemberRepository members,
        IPermissionResolver permissionResolver,
        IEntityAssetRepository entityAssets,
        ILabelRepository labels,
        IDelegateAccess? delegateAccess = null)
    {
        _currentUser = currentUser;
        _identity = identity;
        _projects = projects;
        _members = members;
        _permissionResolver = permissionResolver;
        _entityAssets = entityAssets;
        _labels = labels;
        _delegateAccess = delegateAccess;
    }

    public async Task<Result<ProjectDetailResponse>> Handle(GetProjectByIdQuery request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<ProjectDetailResponse>.Forbidden("Authentication required.");

        var tenantId = _currentUser.TenantId;
        var userId = _currentUser.UserId;
        if (tenantId == Guid.Empty)
            return Result<ProjectDetailResponse>.Forbidden("Tenant context missing.");

        var callerEmployeeId = await _identity.ResolveCallerEmployeeIdAsync(tenantId, userId, ct);
        if (callerEmployeeId is null)
            return Result<ProjectDetailResponse>.Forbidden("No employee record for the current user.");

        // Delegate task planning (2026-11-11): a planning delegate reads as the principal (their ids go into the access
        // checks below; the signed-in user is unchanged), and only within the principal's assigned work.
        var subjectEmployeeId = callerEmployeeId.Value;
        var subjectUserId = userId;
        if (request.ForEmployeeId is Guid forEmployeeId && forEmployeeId != callerEmployeeId.Value)
        {
            if (_delegateAccess is null
                || await _delegateAccess.PlanningSubjectAsync(tenantId, callerEmployeeId.Value, forEmployeeId, ct) is not { } principal
                || !await _delegateAccess.CanReadProjectAsync(tenantId, principal.EmployeeId, request.ProjectId, ct))
                return Result<ProjectDetailResponse>.NotFound(NotFoundForDelegate);
            (subjectEmployeeId, subjectUserId) = (principal.EmployeeId, principal.UserId);
        }

        var project = await _projects.GetByIdForTenantAsync(tenantId, request.ProjectId, ct);
        if (project is null || !project.IsActive)
            return Result<ProjectDetailResponse>.NotFound("Project not found.");

        var permissions = await _permissionResolver.ResolveAsync(subjectUserId, tenantId, null, ct);
        var hasReadPermission = permissions.Contains(PermissionCatalog.SuperAdmin);

        if (!hasReadPermission)
        {
            var isMember = await _members.HasActiveMembershipAsync(tenantId, project.Id, subjectEmployeeId, ct);
            if (!isMember)
                return Result<ProjectDetailResponse>.Forbidden("You do not have access to this project.");
        }

        var logos = await _entityAssets.GetPrimaryFileIdsByOwnerAsync(
            tenantId, EntityAssetOwnerTypes.Project, [project.Id], UploadPurposeCatalog.ProjectCover, ct);
        var logoFileId = logos.TryGetValue(project.Id, out var fileId) ? fileId : (Guid?)null;

        var labels = await _labels.GetByProjectIdsAsync(tenantId, [project.Id], MaxLabels, ct);
        var projectLabels = labels.TryGetValue(project.Id, out var found) ? found : null;

        var memberEmployeeIdsByProject = await _members.ListDistinctActiveMemberEmployeeIdsAsync(tenantId, [project.Id], MaxMembers, ct);
        var memberCounts = await _members.CountDistinctActiveMembersAsync(tenantId, [project.Id], ct);
        var displayNames = await ProjectMemberAvatarResolver.ResolveDisplayNamesAsync(_identity, tenantId, memberEmployeeIdsByProject, ct);
        var avatarFileIds = await ProjectMemberAvatarResolver.ResolveAvatarFileIdsAsync(_entityAssets, tenantId, memberEmployeeIdsByProject, ct);
        var members = ProjectMemberAvatarResolver.BuildAvatars(project.Id, memberEmployeeIdsByProject, displayNames, avatarFileIds);
        var memberCount = memberCounts.TryGetValue(project.Id, out var count) ? count : 0;

        var isLead = project.LeadId == subjectEmployeeId;
        return Result<ProjectDetailResponse>.Success(ProjectMapper.ToDetail(project, isLead, logoFileId, projectLabels, members, memberCount));
    }
}
