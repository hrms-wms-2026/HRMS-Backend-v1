using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>A run with everything staged in it, checked against the company as it is now.</summary>
public sealed class BulkImportState
{
    public required BulkOnboardingBatch Run { get; init; }
    public required List<BulkOnboardingRevision> Revisions { get; init; }
    public required List<BulkOnboardingBatchRow> Records { get; init; }
    public required List<BulkOnboardingOrgProposal> Proposals { get; init; }
    public required List<BulkOnboardingFieldDecision> Decisions { get; init; }
    public BulkImportReferenceData Reference { get; set; } = new();
    public List<BulkImportCandidate> Candidates { get; set; } = [];

    public BulkOnboardingRevision Current => Revisions[^1];
    public BulkImportCandidate? Candidate(Guid recordId) => Candidates.FirstOrDefault(c => c.Record.Id == recordId);

    public string DecisionOf(Guid recordId, BulkImportDifference difference) =>
        BulkImportDecisions.Of(difference, Decisions.FirstOrDefault(d => d.RecordId == recordId && d.FieldKey == difference.FieldKey));

    public IReadOnlyList<BulkImportDifference> ApprovedDifferences(BulkImportCandidate candidate) =>
        candidate.Differences.Where(d => DecisionOf(candidate.Record.Id, d) == BulkOnboardingDecisionChoice.ApplyProposal).ToList();
}

public static class BulkImportDecisions
{
    /// <summary>The field cannot be changed from here, so there is nothing to decide.</summary>
    public const string Locked = "locked";
    public const string Undecided = "undecided";
    /// <summary>Someone decided, but the system value or the proposal has changed since.</summary>
    public const string Changed = "changed";

    public static string Of(BulkImportDifference difference, BulkOnboardingFieldDecision? decision)
    {
        if (!difference.CanApply)
            return Locked;
        if (decision is null)
            return Undecided;
        return decision.CurrentValueHash == BulkImportEvaluator.Hash(difference.FieldKey, difference.CurrentValue)
            && decision.ProposedValueHash == BulkImportEvaluator.Hash(difference.FieldKey, difference.ProposedValue)
            ? decision.Choice
            : Changed;
    }

    public static bool NeedsReview(string decision) => decision is Undecided or Changed;
}
