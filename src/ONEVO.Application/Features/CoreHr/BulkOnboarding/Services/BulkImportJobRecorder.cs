using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

/// <summary>Writes the progress of a job: which step has started, how it ended, and the end of the job. Used in a scope
/// of its own, because a step may leave its database context half changed when it fails.</summary>
public sealed class BulkImportJobRecorder(IBulkImportRepository repository, BulkImportRunService runs, IDateTimeProvider clock)
{
    public const int MaxAttempts = 3;
    public const string StoppedMessage = "Processing stopped unexpectedly. Confirm this person again to retry.";

    /// <summary>The next step to do, marked as started. Null when nothing can be done right now: either every step has
    /// ended (<c>AllDone</c>) or the next one is waiting before it is tried again.</summary>
    public async Task<(BulkOnboardingAction? Action, bool AllDone)> StartNextAsync(BulkOnboardingJob job, CancellationToken ct)
    {
        var tracked = (await repository.GetJobAsync(job.TenantId, job.Id, ct))!;
        if (tracked.StartedAt is null)
        {
            tracked.StartedAt = clock.UtcNow;
            tracked.Status = BulkOnboardingJobStatus.Processing;
        }
        var actions = await repository.ListActionsAsync(job.TenantId, job.Id, ct);
        while (true)
        {
            var next = actions.OrderBy(a => a.Sequence)
                .FirstOrDefault(a => a.Status is BulkOnboardingActionStatus.Queued or BulkOnboardingActionStatus.Processing);
            if (next is null || next.NextAttemptAt > clock.UtcNow)
            {
                await repository.SaveChangesAsync(ct);
                return (null, next is null);
            }
            if (next.AttemptCount >= MaxAttempts)
            {
                // It was running every time the server stopped, so it is not tried a fourth time.
                await repository.SaveChangesAsync(ct);
                await RecordAsync(job, next.Id, BulkImportOutcome.Failed(StoppedMessage), ct);
                continue;
            }
            next.Status = BulkOnboardingActionStatus.Processing;
            next.AttemptCount++;
            next.StartedAt = clock.UtcNow;
            if (next.RecordId is { } recordId
                && (await repository.ListRecordsAsync(job.TenantId, job.BatchId, ct)).FirstOrDefault(r => r.Id == recordId) is { } record)
            {
                if (next.ActionType == BulkOnboardingActionType.CreateEmployee)
                    record.RecordStatus = BulkOnboardingRecordStatus.Processing;
                else
                    record.UpdateStatus = BulkOnboardingUpdateStatus.Processing;
            }
            await repository.SaveChangesAsync(ct);
            return (next, false);
        }
    }

    /// <summary>Something outside this person's data went wrong (a timeout, a lost connection): try again shortly.</summary>
    public async Task RetryLaterAsync(BulkOnboardingJob job, Guid actionId, CancellationToken ct)
    {
        var action = (await repository.ListActionsAsync(job.TenantId, job.Id, ct)).First(a => a.Id == actionId);
        if (action.AttemptCount >= MaxAttempts)
        {
            await RecordAsync(job, actionId, BulkImportOutcome.Failed("Something went wrong on our side. Confirm this person again to retry."), ct);
            return;
        }
        action.Status = BulkOnboardingActionStatus.Queued;
        action.NextAttemptAt = clock.UtcNow.AddSeconds(15 * action.AttemptCount);
        await repository.SaveChangesAsync(ct);
    }

    public async Task RecordAsync(BulkOnboardingJob job, Guid actionId, BulkImportOutcome outcome, CancellationToken ct)
    {
        var action = (await repository.ListActionsAsync(job.TenantId, job.Id, ct)).First(a => a.Id == actionId);
        var run = (await repository.GetRunAsync(job.TenantId, job.BatchId, ct))!;
        action.Status = outcome.Status;
        action.ResultCode = outcome.Code;
        action.Message = outcome.Message;
        action.EmployeeId = outcome.EmployeeId;
        action.CompletedAt = clock.UtcNow;
        run.LastActivityAt = clock.UtcNow;

        if (action.ActionType == BulkOnboardingActionType.PublishOrgChange)
            await RecordProposalAsync(job, action.ProposalId!.Value, outcome, ct);
        else
        {
            var state = new BulkImportState
            {
                Run = run,
                Revisions = await repository.ListRevisionsAsync(job.TenantId, run.Id, ct),
                Records = await repository.ListRecordsAsync(job.TenantId, run.Id, ct),
                Proposals = [],
                Decisions = action.ActionType == BulkOnboardingActionType.UpdateEmployee
                    ? await repository.ListLiveDecisionsAsync(job.TenantId, run.Id, ct) : [],
            };
            if (state.Records.FirstOrDefault(r => r.Id == action.RecordId) is { } record)
            {
                if (action.ActionType == BulkOnboardingActionType.CreateEmployee)
                    RecordCreate(state, record, outcome);
                else
                    await RecordUpdateAsync(state, record, outcome, ct);
            }
            run.OnboardedCount = state.Records.Count(r => r.OnboardedAt is not null);
            run.UpdatedEmployeeCount = state.Records.Count(r => r.EmployeeUpdatedAt is not null);
            run.UnresolvedCount = state.Records.Count(BulkImportRunService.IsOutstanding);
        }
        await repository.SaveChangesAsync(ct);
    }

    private async Task RecordProposalAsync(BulkOnboardingJob job, Guid proposalId, BulkImportOutcome outcome, CancellationToken ct)
    {
        var proposal = (await repository.ListProposalsAsync(job.TenantId, job.BatchId, ct)).First(p => p.Id == proposalId);
        proposal.UpdatedAt = clock.UtcNow;
        if (outcome.PublishedId is not { } publishedId)
        {
            proposal.Status = BulkOnboardingProposalStatus.Failed;
            proposal.ErrorMessage = outcome.Message;
            return;
        }
        proposal.Status = BulkOnboardingProposalStatus.Published;
        proposal.PublishedId = publishedId;
        proposal.ErrorMessage = null;
        // Someone accepted "move to this proposed position": it is the same choice now that the position is real.
        var staged = BulkImportRef.Proposal(proposalId);
        foreach (var decision in await repository.ListLiveDecisionsAsync(job.TenantId, job.BatchId, ct))
            if (decision.ProposedValueHash == BulkImportEvaluator.Hash(decision.FieldKey, staged))
                decision.ProposedValueHash = BulkImportEvaluator.Hash(decision.FieldKey, publishedId.ToString());
    }

    private void RecordCreate(BulkImportState state, BulkOnboardingBatchRow record, BulkImportOutcome outcome)
    {
        record.UpdatedAt = clock.UtcNow;
        if (outcome is { Status: BulkOnboardingActionStatus.Succeeded, EmployeeId: { } employeeId })
        {
            runs.MarkOnboarded(state, record, employeeId);
            return;
        }
        record.ErrorMessage = outcome.Message;
        record.RecordStatus = outcome.Status switch
        {
            BulkOnboardingActionStatus.WaitingForSeat => BulkOnboardingRecordStatus.WaitingForSeat,
            BulkOnboardingActionStatus.WaitingForPositionApproval => BulkOnboardingRecordStatus.WaitingForPositionApproval,
            BulkOnboardingActionStatus.WaitingForDependency => BulkOnboardingRecordStatus.WaitingForDependency,
            // The check at the end of the job says what exactly is wrong now.
            BulkOnboardingActionStatus.NeedsReview => BulkOnboardingRecordStatus.Unresolved,
            _ => BulkOnboardingRecordStatus.Failed,
        };
    }

    private async Task RecordUpdateAsync(BulkImportState state, BulkOnboardingBatchRow record, BulkImportOutcome outcome, CancellationToken ct)
    {
        record.UpdatedAt = clock.UtcNow;
        if (outcome.Changed)
        {
            if (record.EmployeeUpdatedAt is null || record.EmployeeUpdatedAt < state.Current.CreatedAt)
                state.Current.UpdatedEmployeeCount++;
            record.EmployeeId = outcome.EmployeeId;
            record.EmployeeUpdatedAt = clock.UtcNow;
        }
        record.ErrorMessage = outcome.Status == BulkOnboardingActionStatus.Succeeded ? null : outcome.Message;
        record.UpdateStatus = outcome.Status switch
        {
            BulkOnboardingActionStatus.Succeeded => BulkOnboardingUpdateStatus.Updated,
            BulkOnboardingActionStatus.NeedsReview => BulkOnboardingUpdateStatus.NeedsReview,
            _ => BulkOnboardingUpdateStatus.Failed,
        };
        if (!outcome.PositionRequested)
            return;

        // The move is now decided by its approver. The import no longer asks for it, or confirming again would.
        var moves = state.Decisions.Where(d => d.RecordId == record.Id
            && d.FieldKey is BulkImportFieldCatalog.Position or BulkImportFieldCatalog.ReportingManager
            && d.Choice == BulkOnboardingDecisionChoice.ApplyProposal).ToList();
        foreach (var move in moves)
            move.SupersededAt = clock.UtcNow;
        await repository.SaveChangesAsync(ct);
        foreach (var move in moves)
            repository.Add(new BulkOnboardingFieldDecision
            {
                Id = Guid.NewGuid(),
                TenantId = move.TenantId,
                BatchId = move.BatchId,
                RecordId = move.RecordId,
                RevisionNumber = move.RevisionNumber,
                EmployeeId = move.EmployeeId,
                FieldKey = move.FieldKey,
                CurrentValueHash = move.CurrentValueHash,
                ProposedValueHash = move.ProposedValueHash,
                ValueSource = move.ValueSource,
                Choice = BulkOnboardingDecisionChoice.KeepCurrent,
                ReviewedById = move.ReviewedById,
                ReviewedAt = clock.UtcNow,
                CreatedById = move.ReviewedById,
                CreatedAt = clock.UtcNow,
            });
    }

    /// <summary>Ends the job, then checks everyone again so the run shows what is left to do.</summary>
    public async Task CompleteAsync(BulkOnboardingJob job, CancellationToken ct)
    {
        var tracked = (await repository.GetJobAsync(job.TenantId, job.Id, ct))!;
        var run = (await repository.GetRunAsync(job.TenantId, job.BatchId, ct))!;
        var actions = await repository.ListActionsAsync(job.TenantId, job.Id, ct);
        tracked.Status = BulkOnboardingJobStatus.Completed;
        tracked.CompletedAt = clock.UtcNow;
        run.RunStatus = BulkOnboardingRunStatus.InReview;
        runs.Touch(run);
        await runs.LoadAsync(run, ct);
        run.CompletedAt = run.RunStatus == BulkOnboardingRunStatus.Completed ? clock.UtcNow : null;

        int Done(string type) => actions.Count(a => a.ActionType == type && a.Status == BulkOnboardingActionStatus.Succeeded);
        var open = actions.Count(a => a.Status != BulkOnboardingActionStatus.Succeeded);
        runs.Log(run, BulkOnboardingEventType.Processed,
            (BulkImportSummary.Sentence(
                ("onboarded", Done(BulkOnboardingActionType.CreateEmployee), "employee"),
                ("updated", Done(BulkOnboardingActionType.UpdateEmployee), "employee"),
                ("published", Done(BulkOnboardingActionType.PublishOrgChange), "organization change")) ?? "Nothing could be applied")
            + "." + (open > 0 ? $" {open} did not finish." : string.Empty));
        await repository.SaveChangesAsync(ct);
    }
}
