using ONEVO.Application.Features.WorkManagement.Tasks.DTOs.Responses;

namespace ONEVO.Api.Contracts.WorkManagement.Tasks;

public static class WorkTaskViewModelMapper
{
    public static WorkTaskViewModel ToViewModel(this WorkTaskResponse dto) => new(
        dto.Id, dto.ObjectiveId, dto.ShortId, dto.Title, dto.Description,
        dto.CategoryId, dto.StatusId, dto.Priority, dto.StoryPoints,
        dto.DueDate, dto.EstimatedHours, dto.CompletedHours, dto.ProgressPercent, dto.SprintId,
        dto.AssigneeEmployeeIds ?? Array.Empty<Guid>(), dto.OpenClockSessionEmployeeId,
        dto.OpenClockSessionClockInAt, dto.TotalLoggedMinutes,
        (dto.Attachments ?? Array.Empty<TaskAttachmentDto>())
            .Select(a => new TaskAttachmentViewModel(a.FileId, a.FileName, a.FileSizeBytes, a.ContentType)).ToList(),
        (dto.Assignees ?? Array.Empty<TaskAssigneeIdentityDto>())
            .Select(a => new TaskAssigneeIdentityViewModel(
                a.EmployeeId, a.Name, a.AvatarFileId, a.AvatarUrl)).ToList(),
        dto.ParentTaskId, dto.SubtaskTotalCount, dto.SubtaskCompletedCount,
        dto.SubtaskAssigneeEmployeeIds ?? Array.Empty<Guid>(), dto.CreatedAt, dto.HasPendingApproval, dto.IsCovering);

    public static TaskStatusViewModel ToViewModel(this TaskStatusResponse dto) => new(
        dto.Id, dto.Name, dto.DisplayOrder, dto.RequiresApproval,
        dto.ApproverId, dto.MarksTaskComplete, dto.Visibility, dto.Category, dto.Color);

    public static ClockInTaskViewModel ToViewModel(this ClockInTaskResponse dto) => new(
        dto.MovedToStatus is null ? null : new TaskStatusMoveInfoViewModel(
            dto.MovedToStatus.Id, dto.MovedToStatus.Name, dto.MovedToStatus.Color));

    public static TaskCategoryViewModel ToViewModel(this TaskCategoryResponse dto) =>
        new(dto.Id, dto.Name, dto.DisplayOrder, dto.SystemKey, dto.IsSystem, dto.Kind, dto.Icon);

    public static MyDeadlinesViewModel ToViewModel(this MyDeadlinesResponse dto) => new(
        dto.ObjectiveDeadlines.Select(o => new ObjectiveDeadlineViewModel(o.ObjectiveId, o.Title, o.EndDate)).ToList(),
        dto.TaskDeadlines.Select(t => new TaskDeadlineViewModel(t.TaskId, t.ShortId, t.Title, t.DueDate)).ToList());

    public static WorkNotificationNavigationViewModel ToViewModel(this WorkNotificationNavigationResponse dto) =>
        new(dto.ProjectId, dto.ObjectiveId, dto.TaskId, dto.TargetTab);

    public static CurrentEmployeeViewModel ToViewModel(this CurrentEmployeeResponse dto) => new(dto.EmployeeId);
}
