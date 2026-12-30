using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Objectives.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Projects.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.DTOs.Responses;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Domain.Features.WorkManagement.Projects.Entities;
using TaskStatusEntity = ONEVO.Domain.Features.WorkManagement.Tasks.Entities.TaskStatus;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.WorkManagement.Tasks.Commands.CreateTaskStatus;

public class CreateTaskStatusCommandHandler : IRequestHandler<CreateTaskStatusCommand, Result<TaskStatusResponse>>
{
    private readonly ICurrentUser _currentUser;
    private readonly ICallerIdentityResolver _identity;
    private readonly IObjectiveRepository _objectives;
    private readonly IProjectRepository _projects;
    private readonly ITaskStatusRepository _statuses;
    private readonly IUnitOfWork _unitOfWork;

    public CreateTaskStatusCommandHandler(
        ICurrentUser currentUser, ICallerIdentityResolver identity, IObjectiveRepository objectives,
        IProjectRepository projects, ITaskStatusRepository statuses, IUnitOfWork unitOfWork)
    {
        _currentUser = currentUser;
        _identity = identity;
        _objectives = objectives;
        _projects = projects;
        _statuses = statuses;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<TaskStatusResponse>> Handle(CreateTaskStatusCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<TaskStatusResponse>.Forbidden("Authentication required.");

        var tenantId = _currentUser.TenantId;
        var callerEmployeeId = await _identity.ResolveCallerEmployeeIdAsync(tenantId, _currentUser.UserId, ct);
        if (callerEmployeeId is null)
            return Result<TaskStatusResponse>.Forbidden("No employee record for the current user.");

        var project = await _projects.GetByIdForTenantAsync(tenantId, request.ProjectId, ct);
        if (project is null || !project.IsActive)
            return Result<TaskStatusResponse>.NotFound("Project not found.");
        if (project.SystemPurpose == ProjectSystemPurposes.Office)
            return Result<TaskStatusResponse>.Conflict("The Office project workflow is system-managed.");

        var defaultObjective = await _objectives.GetDefaultByProjectIdAsync(tenantId, project.Id, ct);
        if (defaultObjective is null)
            return Result<TaskStatusResponse>.NotFound("Project has no default milestone.");

        if (defaultObjective.OwnerId != callerEmployeeId.Value)
            return Result<TaskStatusResponse>.Forbidden("Only the project's top module owner can change task statuses directly. Others can send a change request.");

        if (request.Category == TaskStatusCategories.Done)
        {
            var existing = await _statuses.GetProjectTemplateAsync(tenantId, project.Id, ct);
            if (existing.Any(s => s.Category == TaskStatusCategories.Done))
                return Result<TaskStatusResponse>.Conflict("This project already has a Done status; edit or delete it first.");
        }

        return await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var now = DateTimeOffset.UtcNow;
            var status = new TaskStatusEntity
            {
                Id = SequentialGuid.NewId(), TenantId = tenantId, ProjectId = project.Id, ObjectiveId = null,
                Name = request.Name.Trim(), DisplayOrder = request.DisplayOrder, Visibility = request.Visibility,
                Category = request.Category, Color = request.Color,
                MarksTaskComplete = request.Category == TaskStatusCategories.Done,
                RequiresApproval = request.RequiresApproval,
                ApproverId = request.ApproverId, CreatedById = _currentUser.UserId, CreatedAt = now
            };

            await _statuses.AddAsync(status, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            return Result<TaskStatusResponse>.Success(new TaskStatusResponse(
                status.Id, status.Name, status.DisplayOrder, status.RequiresApproval, status.ApproverId,
                status.MarksTaskComplete, status.Visibility, status.Category, status.Color));
        }, ct);
    }
}
