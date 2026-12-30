using TaskStatusEntity = ONEVO.Domain.Features.WorkManagement.Tasks.Entities.TaskStatus;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.WorkManagement.Tasks.Services;

public static class DefaultTaskStatusTemplate
{
    public static List<TaskStatusEntity> BuildRows(
        Guid tenantId, Guid projectId, Guid? objectiveId, Guid createdById, DateTimeOffset now)
    {
        return new List<TaskStatusEntity>
        {
            new() { Id = SequentialGuid.NewId(), TenantId = tenantId, ProjectId = projectId, ObjectiveId = objectiveId, Name = "To Do", DisplayOrder = 0, Category = TaskStatusCategories.NotStarted, Color = "#94A3B8", Visibility = TaskStatusVisibilities.Public, CreatedById = createdById, CreatedAt = now },
            new() { Id = SequentialGuid.NewId(), TenantId = tenantId, ProjectId = projectId, ObjectiveId = objectiveId, Name = "In Process", DisplayOrder = 1, Category = TaskStatusCategories.Active, Color = "#2563EB", Visibility = TaskStatusVisibilities.Public, CreatedById = createdById, CreatedAt = now },
            new() { Id = SequentialGuid.NewId(), TenantId = tenantId, ProjectId = projectId, ObjectiveId = objectiveId, Name = "Review", DisplayOrder = 2, Category = TaskStatusCategories.Active, Color = "#7C3AED", Visibility = TaskStatusVisibilities.Public, CreatedById = createdById, CreatedAt = now },
            new() { Id = SequentialGuid.NewId(), TenantId = tenantId, ProjectId = projectId, ObjectiveId = objectiveId, Name = "Done", DisplayOrder = 3, Category = TaskStatusCategories.Done, Color = "#16A34A", MarksTaskComplete = true, Visibility = TaskStatusVisibilities.Private, CreatedById = createdById, CreatedAt = now }
        };
    }
}
