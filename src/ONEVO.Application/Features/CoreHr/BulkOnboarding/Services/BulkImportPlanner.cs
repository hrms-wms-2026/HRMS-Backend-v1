using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

public sealed record BulkImportSelection(
    IReadOnlyList<BulkImportCandidate> Creates, IReadOnlyList<BulkImportCandidate> Updates, IReadOnlyList<BulkOnboardingOrgProposal> OrgChanges);

/// <summary>Decides what a confirmation would do. The confirm popup and the confirmation itself both ask here, so what
/// is shown is what is done.</summary>
public sealed class BulkImportPlanner(ICurrentUser currentUser)
{
    public static BulkImportSelection Select(BulkImportState state, bool includeCreates = true, bool includeUpdates = true)
    {
        var creates = includeCreates
            ? ManagersFirst(state.Candidates.Where(c => c.Existing is null && !c.Blocked && !c.Locked && c.Record.OnboardedAt is null).ToList())
            : [];
        var updates = includeUpdates
            ? state.Candidates.Where(c => c.Existing is not null && !c.Blocked && !c.Locked && state.ApprovedDifferences(c).Count > 0)
                .OrderBy(c => c.Record.RowNumber).ToList()
            : [];

        // Only changes someone in this confirmation needs are published; the rest stay staged.
        var used = creates.SelectMany(c => new[] { c.Value(Fields.Position), c.Value(Fields.Department) })
            .Concat(updates.SelectMany(c => state.ApprovedDifferences(c).Select(d => d.ProposedValue)))
            .Where(v => v is not null).ToHashSet();
        var open = state.Proposals.Where(p => p.Status is BulkOnboardingProposalStatus.Staged or BulkOnboardingProposalStatus.Failed).ToList();
        var positions = open.Where(p => p.ProposalType == BulkOnboardingProposalType.CreatePosition && used.Contains(BulkImportRef.Proposal(p.Id))).ToList();
        var departments = open.Where(p => p.ProposalType == BulkOnboardingProposalType.CreateDepartment
            && (used.Contains(BulkImportRef.Proposal(p.Id)) || positions.Any(x => x.DepartmentProposalId == p.Id)));
        var capacities = open.Where(p => p.ProposalType == BulkOnboardingProposalType.IncreaseCapacity && used.Contains(p.PositionId?.ToString()));
        return new BulkImportSelection(creates, updates, [.. departments, .. positions, .. capacities]);
    }

    /// <summary>Why this person may not confirm the selection, or null.</summary>
    public string? Refusal(BulkImportSelection selection, BulkImportState state)
    {
        if (selection.Creates.Count == 0 && selection.Updates.Count == 0)
            return "There is nobody to confirm yet. Resolve at least one person or accept a change first.";
        if (selection.OrgChanges.Count > 0 && !currentUser.HasPermission(PermissionCatalog.Org.Manage))
            return "This import creates or changes departments or positions. Someone who can manage the organization has to confirm it.";
        var handlesBank = selection.Creates.Any(c => Fields.BankKeys.Any(c.Values.ContainsKey))
            || selection.Updates.Any(c => state.ApprovedDifferences(c).Any(d => Fields.BankKeys.Contains(d.FieldKey)));
        return handlesBank && !currentUser.HasPermission(PermissionCatalog.Employees.ReadSensitive)
            ? "This import contains bank details. Someone who can see bank details has to confirm it."
            : null;
    }

    private static List<BulkImportCandidate> ManagersFirst(List<BulkImportCandidate> people)
    {
        var byId = people.ToDictionary(p => p.Record.Id);
        var ordered = new List<BulkImportCandidate>(people.Count);
        var visited = new HashSet<Guid>();

        void Visit(BulkImportCandidate person)
        {
            if (!visited.Add(person.Record.Id))
                return;
            if (BulkImportRef.IsRecord(person.Value(Fields.ReportingManager), out var managerId) && byId.TryGetValue(managerId, out var manager))
                Visit(manager);
            ordered.Add(person);
        }

        foreach (var person in people.OrderBy(p => p.Record.RowNumber))
            Visit(person);
        return ordered;
    }
}
