using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.OrgStructure.Services;

/// <summary>
/// Walks the position tree that reporting-structure coverage mirrors, so a manager's visibility
/// reaches every position below the ones they cover directly - not only the people the employee
/// hierarchy closure can attach to a single holder. The closure stops at a position with several
/// holders and no chosen manager, so without this walk everyone below it disappears.
/// Only active Position-target rows with Source = ReportingStructure are followed past the first
/// hop: a subordinate position's Manual, department or company coverage stays that owner's grant.
/// </summary>
public static class ManagementCoverageTree
{
    /// <param name="activeCoverage">Active coverage rows of ONE legal entity (any owner).</param>
    /// <param name="directlyCoveredPositionIds">Positions the actor's own rows cover.</param>
    /// <param name="actorPositionId">Never returned, so a cycle cannot lead back to the actor.</param>
    /// <returns>The directly covered positions plus every reporting-structure descendant.</returns>
    public static IReadOnlySet<Guid> ExpandReportingStructure(
        IEnumerable<ManagementCoverageRecord> activeCoverage,
        IEnumerable<Guid> directlyCoveredPositionIds,
        Guid actorPositionId)
    {
        var childrenByOwner = activeCoverage
            .Where(c => c.Status == ManagementCoverageRecord.StatusActive
                && c.CoveredTargetType == ManagementCoverageRecord.TargetPosition
                && c.CoveredPositionId is not null
                && c.Source == ManagementCoverageRecord.SourceReportingStructure)
            .ToLookup(c => c.OwnerPositionId, c => c.CoveredPositionId!.Value);

        var reached = new HashSet<Guid>();
        var pending = new Queue<Guid>();
        foreach (var id in directlyCoveredPositionIds)
        {
            if (id != actorPositionId && reached.Add(id))
                pending.Enqueue(id);
        }

        while (pending.Count > 0)
        {
            foreach (var child in childrenByOwner[pending.Dequeue()])
            {
                if (child != actorPositionId && reached.Add(child))
                    pending.Enqueue(child);
            }
        }

        return reached;
    }
}
