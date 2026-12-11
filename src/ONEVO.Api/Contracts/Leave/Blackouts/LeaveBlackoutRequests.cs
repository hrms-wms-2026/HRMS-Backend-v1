namespace ONEVO.Api.Contracts.Leave.Blackouts;

/// <summary>Create or update a company blackout. Empty or missing id lists mean "all".</summary>
public record SaveLeaveBlackoutRequest(
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    IReadOnlyList<Guid>? LegalEntityIds,
    IReadOnlyList<Guid>? DepartmentIds,
    IReadOnlyList<Guid>? LeaveTypeIds);
