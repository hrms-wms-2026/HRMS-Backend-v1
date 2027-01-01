using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>The background work of one confirmed plan. At most one unfinished job per run (unique index).</summary>
public class BulkOnboardingJob : BaseEntity
{
    public Guid BatchId { get; set; }
    public Guid PlanId { get; set; }
    public int RevisionNumber { get; set; }
    public string Status { get; set; } = BulkOnboardingJobStatus.Queued;
    public Guid RequestedById { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public static class BulkOnboardingJobStatus
{
    public const string Queued = "queued";
    public const string Processing = "processing";
    public const string Completed = "completed";
}
