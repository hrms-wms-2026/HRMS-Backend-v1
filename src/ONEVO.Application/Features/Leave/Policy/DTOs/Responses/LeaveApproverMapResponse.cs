namespace ONEVO.Application.Features.Leave.Policy.DTOs.Responses;

public sealed record LeaveApproverMapResponse(
    Guid LeaveTypeId,
    IReadOnlyList<LeaveApproverMapPerson> People,
    IReadOnlyList<LeaveApproverMapRoute> Routes);

/// <summary><paramref name="CanApprove"/>: they have permission to approve time off, whether or not anyone's requests go to them.</summary>
public sealed record LeaveApproverMapPerson(Guid EmployeeId, string Name, string? PositionName, Guid? AvatarFileId, bool CanApprove);

/// <summary>What happens to one person's request. <paramref name="CanNoLongerApprove"/> are people the policy names who
/// left or lost the permission; HR stands in for them.</summary>
public sealed record LeaveApproverMapRoute(
    Guid EmployeeId,
    string Outcome,
    Guid? PolicyId,
    string? PolicyName,
    string? ApprovalMode,
    IReadOnlyList<LeaveApproverMapStep> Approvers,
    IReadOnlyList<Guid> CanNoLongerApprove);

/// <summary>One approver, in order. <paramref name="Reason"/> is one of LeaveApproverReasons.</summary>
public sealed record LeaveApproverMapStep(Guid EmployeeId, string Reason, Guid? CoversForEmployeeId);

public static class LeaveApproverMapOutcomes
{
    public const string Approvers = "approvers";
    /// <summary>The policy needs no approval.</summary>
    public const string Automatic = "automatic";
    /// <summary>No policy gives them this time off, so they cannot ask for it.</summary>
    public const string NoPolicy = "no_policy";
    /// <summary>The type is limited to another gender.</summary>
    public const string NotOffered = "not_offered";
    /// <summary>A policy asks for approval but nobody can give it: a problem to fix.</summary>
    public const string Nobody = "nobody";
}
