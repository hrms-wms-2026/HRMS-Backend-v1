namespace ONEVO.Api.Contracts.CoreHr.Employees;

/// <summary>A work schedule change for POST/PUT employees/{id}/work-schedule. WorkingDays are ISO weekday
/// numbers (1 = Monday ... 7 = Sunday). When UsesCompanyDefault is true the time fields and days are ignored.</summary>
public sealed record EmployeeWorkScheduleRequest(
    DateOnly EffectiveFrom,
    bool UsesCompanyDefault,
    TimeOnly? Start,
    TimeOnly? End,
    int? BreakMinutes,
    IReadOnlyList<int>? WorkingDays);
