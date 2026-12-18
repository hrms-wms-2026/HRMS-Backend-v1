namespace ONEVO.Application.Features.WorkManagement.WeeklyProgress.DTOs;

/// <summary>Weekly Work Progress widget (2026-10-28 design, section 8): this week and last week for the caller.</summary>
public sealed record WeeklyWorkProgressResponse(
    DateOnly WeekStart,
    DateOnly WeekEnd,
    DateOnly Today,
    string Timezone,
    bool PlannerEnabled,
    WeekProgressDto ThisWeek,
    WeekProgressDto LastWeek,
    WeekTaskWeightsDto Tasks,
    WeeklyWorkScheduleDto Schedule);

/// <summary>
/// The caller's legal entity working schedule, so the widget can draw its day columns and hour axis from settings:
/// <see cref="DailyMinutes"/> = work end - work start - break (0 when the times are not set), and
/// <see cref="WorkingDays"/> = the standard working days (1=Monday..7=Sunday) ordered from <see cref="FirstDayOfWeek"/>.
/// </summary>
public sealed record WeeklyWorkScheduleDto(
    bool Configured,
    int DailyMinutes,
    int BreakMinutes,
    int FirstDayOfWeek,
    IReadOnlyList<int> WorkingDays);

/// <summary>One Monday-Sunday week. Minutes are whole minutes; percentages have one decimal.</summary>
public sealed record WeekProgressDto(
    int ExpectedMinutes,
    int ExpectedToDateMinutes,
    int ScheduledTaskMinutes,
    int ScheduledMeetingMinutes,
    int ScheduledMinutes,
    int LoggedTaskMinutes,
    int CreditedMeetingMinutes,
    int WorkedMinutes,
    int AttendanceMinutes,
    int RemainingMinutes,
    decimal ProgressPercent,
    decimal PlanningCoveragePercent,
    decimal? ScheduleAdherencePercent,
    string Status,
    IReadOnlyList<WeekDayProgressDto> Days);

public sealed record WeekDayProgressDto(
    DateOnly Date,
    bool IsExpected,
    bool IsHoliday,
    int LeaveMinutes,
    int ExpectedMinutes,
    int ScheduledMinutes,
    int WorkedMinutes,
    int AttendanceMinutes);

/// <summary>Estimated hours of the week's tasks by status category; separate from worked hours on purpose.</summary>
public sealed record WeekTaskWeightsDto(decimal CompletedHours, decimal InProgressHours, decimal NotStartedHours, int UnestimatedCount);
