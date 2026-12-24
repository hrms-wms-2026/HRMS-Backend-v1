namespace ONEVO.Api.Contracts.Attendance.Shifts;

public sealed record CreateShiftRequest(string Name, string Colour, TimeOnly Start, TimeOnly End, int BreakMinutes, bool IsActive = true);

/// <summary>Hours is left out when the times stay as they are.</summary>
public sealed record UpdateShiftRequest(string Name, string Colour, bool IsActive, ShiftHoursRequest? Hours);

public sealed record ShiftHoursRequest(DateOnly From, TimeOnly Start, TimeOnly End, int BreakMinutes);

/// <summary>No ShiftId means company hours; no EndsOn means no end date.</summary>
public sealed record PreviewShiftAssignmentRequest(
    Guid? ShiftId, IReadOnlyList<int>? WorkingDays, DateOnly StartsOn, DateOnly? EndsOn, IReadOnlyList<Guid>? EmployeeIds);

public sealed record AssignShiftRequest(
    Guid? ShiftId, IReadOnlyList<int>? WorkingDays, DateOnly StartsOn, DateOnly? EndsOn, IReadOnlyList<AssignShiftEmployee>? Employees);

/// <summary>Version is the value from the preview. Change is false to keep the person's current schedule.</summary>
public sealed record AssignShiftEmployee(Guid EmployeeId, string Version, bool Change, IReadOnlyList<ShiftDayRequest>? Days);

/// <summary>No ShiftId means Off.</summary>
public sealed record ShiftDayRequest(DateOnly Date, Guid? ShiftId);

/// <summary>No ShiftId means Off.</summary>
public sealed record SetShiftDayRequest(Guid? ShiftId);
