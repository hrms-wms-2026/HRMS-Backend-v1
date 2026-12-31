namespace ONEVO.Api.Contracts.Leave.Requests;

public sealed record SubmitLeaveRequestRequest(
    Guid LeaveTypeId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string? Reason,
    IReadOnlyList<Guid>? FileRecordIds,
    ONEVO.Application.Features.Leave.Covering.TaskCoverChoice? Cover = null);

public sealed record SubmitLeaveRequestOnBehalfRequest(
    Guid EmployeeId,
    Guid LeaveTypeId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string? Reason,
    IReadOnlyList<Guid>? FileRecordIds,
    ONEVO.Application.Features.Leave.Covering.TaskCoverChoice? Cover = null);

public sealed record ChooseTaskCoverRequest(IReadOnlyList<ONEVO.Application.Features.Leave.Covering.TaskCoverPick> Picks,
    IReadOnlyList<ONEVO.Application.Features.Leave.Covering.TaskCoverReplacement>? Replacements = null);
