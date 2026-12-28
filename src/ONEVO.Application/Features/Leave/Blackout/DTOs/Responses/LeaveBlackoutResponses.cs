namespace ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;

public sealed record LeaveBlackoutResponse(
    Guid Id,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    IReadOnlyList<Guid> LegalEntityIds,
    IReadOnlyList<Guid> DepartmentIds,
    IReadOnlyList<Guid> LeaveTypeIds,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>Requests that overlap a blackout being saved (DEC-131). Approved ones stay approved; pending ones show the
/// warning to their approver.</summary>
public sealed record LeaveBlackoutImpactResponse(
    int ApprovedCount,
    int PendingCount,
    IReadOnlyList<LeaveBlackoutImpactRequestResponse> Requests);

public sealed record LeaveBlackoutImpactRequestResponse(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeName,
    Guid LeaveTypeId,
    string LeaveTypeName,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string Status);

/// <summary>A blackout that applies to the signed-in employee, for the date picker. <see cref="LeaveTypeIds"/> empty
/// means every leave type; the picker narrows once a type is chosen.</summary>
public sealed record LeaveBlackoutCalendarItemResponse(
    Guid Id,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    IReadOnlyList<Guid> LeaveTypeIds);
