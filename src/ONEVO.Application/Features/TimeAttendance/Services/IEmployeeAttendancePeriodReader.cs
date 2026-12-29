using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Services;

/// <summary>Everything the attendance Overview cards need for one employee and period, loaded once.</summary>
public sealed record AttendancePeriodData(
    IReadOnlyList<AttendanceRecord> Records,
    TimeZoneInfo Timezone,
    DateTimeOffset Now,
    DateOnly Today,
    int? BreakAllowanceMinutes,
    IReadOnlyDictionary<DateOnly, int> BreakMinutesByDate,
    IReadOnlyList<LeaveRequest> ApprovedLeaves,
    DateTimeOffset RangeStartUtc,
    DateTimeOffset RangeEndUtc,
    ExpectedWorkdays Workdays,
    // Per alert signal, the dates whose alert was resolved as excused or converted to leave (plan E1).
    // Null = nothing excused, as in the raw classification the alert materialiser runs on.
    IReadOnlyDictionary<string, IReadOnlySet<DateOnly>>? Excused = null,
    // The employee's clock-in policy threshold: a day is late/early only from this many minutes (the policy's first
    // deduction row). 0 = no policy rows: any lateness counts, as before.
    int LateEarlyThresholdMinutes = 0,
    // Per-date break allowance (the employee's effective schedule on that date). When null,
    // BreakAllowanceMinutes applies to every date.
    Func<DateOnly, int?>? BreakAllowanceForDate = null,
    // Dates on which the employee's work mode needed no clock-in. Null = clock-in always required.
    Func<DateOnly, bool>? ClockInExemptOn = null,
    // Time off cancelled only from a later day on: its earlier days were still time off. Read for work done during
    // time off; null = not loaded.
    IReadOnlyList<LeaveRequest>? PartlyCancelledLeaves = null)
{
    /// <summary>True when the employee did not have to clock in on <paramref name="date"/>.</summary>
    public bool IsClockInExempt(DateOnly date) => ClockInExemptOn?.Invoke(date) == true;

    /// <summary>The break allowance that applied on <paramref name="date"/>; null = not configured.</summary>
    public int? BreakAllowanceOn(DateOnly date) =>
        BreakAllowanceForDate is null ? BreakAllowanceMinutes : BreakAllowanceForDate(date);
}

public interface IEmployeeAttendancePeriodReader
{
    Task<AttendancePeriodData> LoadAsync(
        Guid tenantId, Guid employeeId, Guid? legalEntityId, EmployeePeriod period, CancellationToken ct = default);
}
