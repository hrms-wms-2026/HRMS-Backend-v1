using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.Leave.Request.Entities;

public static class LeaveTaskCoverStatuses
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Declined = "declined";
    /// <summary>No longer needed: the time off was rejected or cancelled before they answered, or after they accepted.</summary>
    public const string Closed = "closed";
}

/// <summary>One person asked to look after someone's tasks while they are away. The task keeps its owner: whether the cover
/// person may work on it today is worked out when it is asked, never stored (see ITaskCoverReader).</summary>
public class LeaveTaskCover : ITenantOwnedEntity
{
    public const int MaxDeclineReasonLength = 300;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LeaveRequestId { get; set; }
    public Guid CoverEmployeeId { get; set; }
    public string Status { get; set; } = LeaveTaskCoverStatuses.Pending;

    /// <summary>First and last day of the cover, in the local dates of the company of the person who is away.</summary>
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }

    /// <summary>The cover this one stands in for, when that cover person is away too on these days.</summary>
    public Guid? ReplacesCoverId { get; set; }
    public string? DeclineReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? AnsweredAt { get; set; }
}

public class LeaveTaskCoverTask : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LeaveTaskCoverId { get; set; }
    public Guid TaskId { get; set; }
}
