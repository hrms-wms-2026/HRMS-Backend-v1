namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>A shift with today's hours. <paramref name="UpcomingTimes"/> are changes that have not started yet.
/// <paramref name="EmployeeCount"/> is null for viewers who can't manage shifts.</summary>
public sealed record ShiftResponse(
    Guid Id, string Name, string Colour, bool IsActive, TimeOnly Start, TimeOnly End, int BreakMinutes,
    IReadOnlyList<ShiftUpcomingTimes> UpcomingTimes, int? EmployeeCount);

public sealed record ShiftUpcomingTimes(DateOnly From, TimeOnly Start, TimeOnly End, int BreakMinutes);

/// <summary>One day in a grid. State is "shift", "hours" (company or own hours), "off", "holiday", "leave" or "none"
/// (not employed that day).</summary>
public sealed record ShiftCell(
    DateOnly Date, string State, string? Name, string? Colour, TimeOnly? Start, TimeOnly? End, Guid? ShiftId,
    bool IsOneDayChange, bool IsPartLeave)
{
    public const string Shift = "shift";
    public const string Hours = "hours";
    public const string Off = "off";
    public const string Holiday = "holiday";
    public const string Leave = "leave";
    public const string None = "none";
}

/// <summary>A schedule in one line. Kind is "company", "regular" or "temporary"; EndsOn is null when it is ongoing.</summary>
public sealed record ShiftScheduleSummary(
    string Kind, string Name, string? Colour, Guid? ShiftId, TimeOnly? Start, TimeOnly? End,
    IReadOnlyList<int> WorkingDays, DateOnly? StartsOn, DateOnly? EndsOn);

public sealed record ShiftWeekResponse(
    DateOnly From, DateOnly To, DateOnly Today, bool CanManage, int Total, int Page, int PageSize,
    IReadOnlyList<ShiftDepartment> Departments, IReadOnlyList<ShiftWeekRow> Rows);

public sealed record ShiftWeekRow(
    Guid EmployeeId, string Name, string EmployeeNumber, string? Department, Guid? AvatarFileId,
    ShiftScheduleSummary Regular, ShiftScheduleSummary? Temporary, IReadOnlyList<ShiftCell> Days);

public sealed record ShiftDepartment(Guid Id, string Name, int EmployeeCount);

public sealed record ShiftPeopleResponse(
    DateOnly Today, IReadOnlyList<ShiftDepartment> Departments, IReadOnlyList<ShiftPersonOption> People);

public sealed record ShiftPersonOption(
    Guid Id, string Name, string EmployeeNumber, Guid? DepartmentId, string? Department, Guid? AvatarFileId);

public sealed record ShiftPreviewResponse(DateOnly Today, IReadOnlyList<ShiftPreviewRow> Rows);

/// <summary>One person in the assignment review. Version must be sent back with the save, so nobody overwrites a
/// schedule they haven't seen.</summary>
public sealed record ShiftPreviewRow(
    Guid EmployeeId, string Name, string? Department, Guid? AvatarFileId, string Version, string SuggestedAction,
    ShiftScheduleSummary Now, int OneDayChanges, bool HasPlannedShift, IReadOnlyList<ShiftLeave> Leave,
    IReadOnlyList<string> Replaced, string? ReturnsTo, IReadOnlyList<string> Kept,
    IReadOnlyList<ShiftCell> NowDays, IReadOnlyList<ShiftCell> WillDays);

public sealed record ShiftLeave(DateOnly From, DateOnly To);

/// <summary>Saved is false when schedules changed since the review: nothing was written and StaleEmployeeIds says whose.</summary>
public sealed record ShiftAssignmentResponse(
    bool Saved, int Changed, int Unchanged, int Skipped, IReadOnlyList<Guid> StaleEmployeeIds);

public sealed record ShiftHistoryResponse(string Name, string? Department, Guid? AvatarFileId, IReadOnlyList<ShiftHistoryEntry> Entries);

public sealed record ShiftHistoryEntry(
    Guid Id, string Kind, string Before, string After, DateOnly StartsOn, DateOnly? EndsOn, string? Details,
    string ChangedBy, DateTimeOffset ChangedAt);
