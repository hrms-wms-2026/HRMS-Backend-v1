namespace ONEVO.Application.Features.TimeAttendance.DTOs.Responses;

public sealed record AttendanceCorrectionApproverResponse(
    Guid EmployeeId,
    string DisplayName,
    string? PositionName);

public sealed record AttendanceCorrectionResponse(
    Guid Id,
    Guid EmployeeId,
    Guid LegalEntityId,
    string Timezone,
    DateOnly WorkDate,
    string CorrectionType,
    DateTimeOffset? RequestedClockInAt,
    DateTimeOffset? RequestedClockOutAt,
    IReadOnlyList<AttendanceCorrectionBreakResponse>? RequestedBreaks,
    string Reason,
    string Status,
    bool ApprovalRequired,
    Guid RequestedById,
    Guid? ReviewedById,
    DateTimeOffset? ReviewedAt,
    string? ReviewComment,
    AttendanceCorrectionApproverResponse? Approver,
    string? RequesterDisplayName);

public sealed record AttendanceCorrectionBreakResponse(
    DateTimeOffset BreakStart,
    DateTimeOffset BreakEnd,
    string BreakType);

/// <summary>Company-local "HH:mm" times, null when there is nothing to suggest.</summary>
public sealed record AttendanceCorrectionSuggestedTimesResponse(
    DateOnly WorkDate,
    string? ClockInTime,
    string? ClockOutTime);

public sealed record AttendanceCorrectionPreviewResponse(
    bool ApprovalRequired,
    AttendanceCorrectionApproverResponse? Approver);
