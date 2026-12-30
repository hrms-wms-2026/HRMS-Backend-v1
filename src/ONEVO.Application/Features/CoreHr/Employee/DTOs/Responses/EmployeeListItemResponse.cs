namespace ONEVO.Application.Features.CoreHr.Employee.DTOs.Responses;

public sealed record EmployeeListAttendanceSummaryResponse(
    bool ShowNotClockedInWarning,
    bool ShouldHaveClockedIn,
    bool HasClockedInToday,
    DateOnly WorkDate,
    string Timezone,
    string? ScheduledStartTime,
    string? WarningLabel,
    string? AttendanceStatus = null,
    string? AttendanceStatusLabel = null,
    string? AttentionType = null,
    string? AttentionSeverity = null,
    string? AttentionLabel = null,
    int BreakUsedMinutes = 0,
    int? BreakAllowanceMinutes = null,
    int BreakOverageMinutes = 0,
    bool IsOverBreakAllowance = false,
    // Open attendance alerts awaiting review (plan E1, D-a).
    int OpenAlertCount = 0);

public record EmployeeListItemResponse(
    Guid Id,
    string EmployeeNumber,
    string FullName,
    string Email,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? PositionId,
    string? PositionName,
    Guid? LegalEntityId,
    string? LegalEntityName,
    string EmploymentTypeLabel,
    string Status,
    Guid? ReportingManagerId,
    string? ReportingManagerName,
    /// <summary>
    /// "pending" | "accepted" | "expired" | "revoked" | null (no invitation ever issued).
    /// Only populated on the single-employee detail read (GetEmployeeQueryHandler) - always null
    /// on the list read, which does not join invitation_tokens for performance.
    /// </summary>
    string? InvitationStatus = null,
    DateTimeOffset? InvitationExpiresAt = null,
    EmployeeListAttendanceSummaryResponse? AttendanceSummary = null,
    string? WorkModeLabel = null,
    Guid? AvatarFileId = null,
    /// <summary>
    /// True when PositionName/ReportingManager come from a still-planned assignment - an invited
    /// employee who hasn't accepted yet. The seat is reserved but not active.
    /// </summary>
    bool PositionPending = false,
    /// <summary>The employee's tray app is connected right now (see IEmployeeOnlineStatusReader).</summary>
    bool IsOnline = false,
    /// <summary>The last day of the time off the employee is on right now; null when they are not away. Everyone who sees
    /// the list sees it, so it never says what kind of time off it is.</summary>
    DateOnly? TimeOffUntil = null);
