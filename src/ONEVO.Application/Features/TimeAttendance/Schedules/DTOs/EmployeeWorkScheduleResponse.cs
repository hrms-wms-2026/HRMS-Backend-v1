namespace ONEVO.Application.Features.TimeAttendance.Schedules.DTOs;

/// <summary>An employee's work schedule card: what applies today, every change (past, current, future),
/// the legal entity hours a "company default" change falls back to, and whether the caller may edit.</summary>
public sealed record EmployeeWorkScheduleResponse(
    EmployeeWorkScheduleDay Current,
    IReadOnlyList<EmployeeWorkScheduleVersionDto> Versions,
    EmployeeWorkScheduleDay CompanyDefault,
    DateOnly Today,
    bool CanEdit);

/// <summary>Hours for one day. Source is "employee" or "legal_entity"; EffectiveFrom is the date of the
/// change that applies (null when no change applies). The shift fields are set when the hours come from a shift; EndsOn
/// only for a temporary one.</summary>
public sealed record EmployeeWorkScheduleDay(
    TimeOnly? Start,
    TimeOnly? End,
    int? BreakMinutes,
    IReadOnlyList<int> WorkingDays,
    string Source,
    DateOnly? EffectiveFrom,
    string? ShiftName = null,
    string? ShiftColour = null,
    DateOnly? EndsOn = null);

/// <summary>One stored change. IsEditable = EffectiveFrom is today or later (a change that started
/// before today is history and can't be edited or deleted).</summary>
public sealed record EmployeeWorkScheduleVersionDto(
    Guid Id,
    DateOnly EffectiveFrom,
    bool UsesCompanyDefault,
    TimeOnly? Start,
    TimeOnly? End,
    int? BreakMinutes,
    IReadOnlyList<int> WorkingDays,
    bool IsEditable,
    string? ShiftName = null,
    string? ShiftColour = null);
