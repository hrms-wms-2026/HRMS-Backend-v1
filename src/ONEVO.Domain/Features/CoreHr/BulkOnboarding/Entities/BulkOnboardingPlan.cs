using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>Exactly what the confirm popup showed. Confirming names a plan; one that has expired or was made for an
/// older version of the import is refused.</summary>
public class BulkOnboardingPlan : BaseEntity
{
    public Guid BatchId { get; set; }
    public int RevisionNumber { get; set; }
    public int EditVersion { get; set; }
    public string CreateRecordIdsJson { get; set; } = "[]";
    public string UpdateRecordIdsJson { get; set; } = "[]";
    public string ProposalIdsJson { get; set; } = "[]";
    public Guid RequestedById { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
