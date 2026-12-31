namespace ONEVO.Application.Features.Leave.Approval.DTOs.Responses;

public sealed record LeaveApprovalDecisionResponse(
    Guid RequestId,
    string Status,
    string CurrentApproverState,
    decimal PaidHoursMovedFromPending,
    decimal UnpaidHours,
    decimal RemainingHours,
    IReadOnlyList<LeaveApprovalWarningResponse> CurrentWarnings,
    /// <summary>The approval is final and the time off is not over: ask whether to let others know.</summary>
    bool CanInformOthers = false);

public sealed record LeaveApprovalWarningResponse(string Code, string Message);

public sealed record LeavePendingApprovalListItemResponse(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeName,
    Guid LeaveTypeId,
    string LeaveTypeName,
    string LeaveTypeCode,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    decimal TotalHours,
    decimal PaidHours,
    decimal UnpaidHours,
    string Status,
    DateTimeOffset SubmittedAt);

public sealed record LeaveRequestAllListItemResponse(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid LeaveTypeId,
    string LeaveTypeName,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    decimal TotalHours,
    string Status,
    DateTimeOffset SubmittedAt,
    IReadOnlyList<string> ApproverNames);

public sealed record LeaveApprovalDetailResponse(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeName,
    Guid LeaveTypeId,
    string LeaveTypeName,
    string LeaveTypeCode,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    decimal TotalHours,
    decimal PaidHours,
    decimal UnpaidHours,
    string Status,
    string? Reason,
    IReadOnlyList<LeaveApprovalApproverResponse> Approvers,
    string? SubmissionConflictSnapshotJson,
    IReadOnlyList<LeaveApprovalWarningResponse> CurrentWarnings,
    decimal RemainingHours,
    bool CanDecide,
    bool CanChangeDecision,
    bool CanInformOthers = false,
    // How several approvers decide (LeaveApprovalModes), so the screen can say who it waits for.
    string? ApprovalMode = null,
    // Who covers their tasks, and whether they are covering for someone else on these days.
    IReadOnlyList<ONEVO.Application.Features.Inbox.Contracts.InboxFact>? TaskCover = null);

public sealed record LeaveApprovalApproverResponse(
    Guid ApproverEmployeeId,
    string ApproverName,
    int SequenceOrder,
    string Status,
    string? Comment,
    Guid? DelegatedFromApproverId,
    DateTimeOffset? DecidedAt);
