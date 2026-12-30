namespace ONEVO.Application.Features.Leave.Request.DTOs.Responses;

public sealed record LeaveRequestResponse(
    Guid Id,
    Guid EmployeeId,
    Guid LeaveTypeId,
    string LeaveTypeName,
    string LeaveTypeCode,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    decimal TotalHours,
    decimal PaidHours,
    decimal UnpaidHours,
    string Status,
    bool NoticePeriodMissed,
    Guid? SubmittedOnBehalfOfBy,
    LeaveRequestBalanceImpactResponse BalanceImpact,
    IReadOnlyList<LeaveRequestApproverResponse> Approvers,
    LeaveRequestConflictSnapshotResponse ConflictSnapshot,
    DateTimeOffset CreatedAt,
    decimal ExceedsBalanceByHours = 0m,
    // How several approvers decide (LeaveApprovalModes); only the preview fills it in.
    string? ApprovalMode = null);

public sealed record LeaveRequestBalanceImpactResponse(
    decimal CurrentRemainingHours,
    decimal PendingAfterSubmitHours,
    decimal RemainingAfterSubmitHours);

public sealed record LeaveRequestApproverResponse(
    Guid ApproverEmployeeId,
    string ApproverName,
    int SequenceOrder,
    string Status,
    Guid? DelegatedFromApproverId);

public sealed record LeaveRequestConflictSnapshotResponse(
    IReadOnlyList<LeaveRequestWarningResponse> Warnings,
    IReadOnlyList<LeaveRequestCalendarConflictResponse> CalendarConflicts,
    decimal? TeamAbsencePercent);

public sealed record LeaveRequestWarningResponse(
    string Code,
    string Message);

public sealed record LeaveRequestCalendarConflictResponse(
    string Source,
    string Title,
    DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt);

public sealed record LeaveRequestListItemResponse(
    Guid Id,
    Guid EmployeeId,
    Guid LeaveTypeId,
    string LeaveTypeName,
    string LeaveTypeCode,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    decimal TotalHours,
    decimal PaidHours,
    decimal UnpaidHours,
    string Status,
    bool NoticePeriodMissed,
    string? ApprovedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    decimal ExceedsBalanceByHours = 0m,
    // Multi-step approval progress ("1 of 2 approved"); skipped and cancelled approver rows are not counted.
    int ApprovedApproverCount = 0,
    int ApproverCount = 0);
