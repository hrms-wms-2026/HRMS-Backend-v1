using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;

/// <summary>Checks everyone against the company as it is now and prepares the confirmation: what would be created,
/// changed and left alone. The returned plan can be confirmed once, for a limited time.</summary>
public sealed record PreflightBulkImportCommand(Guid RunId, int? ExpectedVersion) : IRequest<Result<BulkImportPreflightResponse>>;

public sealed class PreflightBulkImportCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportPlanner planner, ISeatEntitlementService seats,
    ICurrentUser currentUser, IDateTimeProvider clock, BulkImportLimits limits)
    : IRequestHandler<PreflightBulkImportCommand, Result<BulkImportPreflightResponse>>
{
    public async Task<Result<BulkImportPreflightResponse>> Handle(PreflightBulkImportCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportPreflightResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var state = await runs.LoadAsync(run, ct);
        if (state.Current.Status == BulkOnboardingRevisionStatus.Uploaded)
            return Result<BulkImportPreflightResponse>.Conflict("Map the columns of the latest file first.");

        var selection = BulkImportPlanner.Select(state);
        var refusal = planner.Refusal(selection, state);
        var seat = await seats.EvaluateAsync(run.TenantId, ct);
        var needsReview = state.Records.Count(r => r.UpdateStatus == BulkOnboardingUpdateStatus.NeedsReview);
        var needsApproval = selection.Creates.Count(c => c.Issues.Any(i => i.Code == BulkImportIssueCodes.PositionApprovalRequired));
        var unresolved = state.Records.Count(r => r.RecordStatus == BulkOnboardingRecordStatus.Unresolved);

        var warnings = new List<string>();
        if (seat.Status == SeatDecisionStatus.Blocked || (seat.AvailableSeats is { } free && !seat.OverageAllowed && free < selection.Creates.Count))
            warnings.Add($"{seat.AvailableSeats ?? 0} seats are free and {selection.Creates.Count} are needed. People without a seat wait until one is added.");
        if (seat.Status == SeatDecisionStatus.Undetermined && selection.Creates.Count > 0)
            refusal ??= "Seats are not set up for this company yet, so nobody can be onboarded. Finish the billing setup first.";
        if (needsApproval > 0)
            warnings.Add($"{needsApproval} {(needsApproval == 1 ? "person needs" : "people need")} a position approval and join once it is given.");
        if (needsReview > 0)
            warnings.Add($"{needsReview} existing {(needsReview == 1 ? "employee has" : "employees have")} changes nobody reviewed. Their current details stay as they are.");

        BulkOnboardingPlan? plan = null;
        if (refusal is null)
        {
            plan = new BulkOnboardingPlan
            {
                Id = Guid.NewGuid(),
                TenantId = run.TenantId,
                BatchId = run.Id,
                RevisionNumber = run.CurrentRevisionNumber,
                EditVersion = run.EditVersion,
                CreateRecordIdsJson = BulkImportJson.Write(selection.Creates.Select(c => c.Record.Id)),
                UpdateRecordIdsJson = BulkImportJson.Write(selection.Updates.Select(c => c.Record.Id)),
                ProposalIdsJson = BulkImportJson.Write(selection.OrgChanges.Select(p => p.Id)),
                RequestedById = currentUser.UserId,
                ExpiresAt = clock.UtcNow.AddMinutes(limits.PlanMinutes),
                CreatedById = currentUser.UserId,
                CreatedAt = clock.UtcNow,
            };
            repository.Add(plan);
        }
        run.CurrentStep = BulkOnboardingStep.Hierarchy;
        await repository.SaveChangesAsync(ct);

        return Result<BulkImportPreflightResponse>.Success(new BulkImportPreflightResponse(
            plan?.Id, plan?.ExpiresAt, selection.Creates.Count, selection.Updates.Count,
            selection.Updates.Sum(c => state.ApprovedDifferences(c).Count),
            state.Records.Count(r => r.UpdateStatus == BulkOnboardingUpdateStatus.Identical),
            state.Records.Count(r => r.UpdateStatus == BulkOnboardingUpdateStatus.Kept),
            unresolved, needsReview, needsApproval,
            new BulkImportSeatCheck(seat.Status.ToString().ToLowerInvariant(), seat.AvailableSeats, selection.Creates.Count),
            BulkImportMapper.Proposals(selection.OrgChanges, state), warnings, refusal));
    }
}

/// <summary>Confirms a plan. A group nobody ticked is left out and can be confirmed later. Pressing Confirm twice
/// returns the same job.</summary>
public sealed record FinalizeBulkImportCommand(Guid RunId, Guid PlanId, bool AcknowledgeCreates, bool AcknowledgeUpdates)
    : IRequest<Result<Guid>>;

public sealed class FinalizeBulkImportCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportPlanner planner, ICurrentUser currentUser, IDateTimeProvider clock)
    : IRequestHandler<FinalizeBulkImportCommand, Result<Guid>>
{
    private const string ChangedMessage = "Something changed since you opened this confirmation. Check the new numbers and confirm again.";

    public async Task<Result<Guid>> Handle(FinalizeBulkImportCommand request, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var plan = await repository.GetPlanAsync(tenantId, request.PlanId, ct);
        if (plan is null || plan.BatchId != request.RunId)
            return Result<Guid>.NotFound("This confirmation could not be found. Open it again.");
        if (await repository.GetJobByPlanAsync(tenantId, plan.Id, ct) is { } confirmed)
            return Result<Guid>.Success(confirmed.Id);

        var opened = await runs.OpenForChangeAsync(request.RunId, null, ct);
        if (!opened.IsSuccess)
            return Result<Guid>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        if (plan.ExpiresAt <= clock.UtcNow || plan.EditVersion != run.EditVersion || plan.RevisionNumber != run.CurrentRevisionNumber)
            return Result<Guid>.Conflict(ChangedMessage);

        var state = await runs.LoadAsync(run, ct);
        if (!SamePlan(plan, BulkImportPlanner.Select(state)))
        {
            await repository.SaveChangesAsync(ct);
            return Result<Guid>.Conflict(ChangedMessage);
        }
        var selection = BulkImportPlanner.Select(state, request.AcknowledgeCreates, request.AcknowledgeUpdates);
        if (planner.Refusal(selection, state) is { } refusal)
            return Result<Guid>.UnprocessableEntity(refusal);

        var job = new BulkOnboardingJob
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BatchId = run.Id,
            PlanId = plan.Id,
            RevisionNumber = run.CurrentRevisionNumber,
            RequestedById = currentUser.UserId,
            CreatedById = currentUser.UserId,
            CreatedAt = clock.UtcNow,
        };
        repository.Add(job);
        var sequence = 0;
        void Queue(string type, Guid? recordId, Guid? proposalId) => repository.Add(new BulkOnboardingAction
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BatchId = run.Id,
            JobId = job.Id,
            RecordId = recordId,
            ProposalId = proposalId,
            ActionType = type,
            Sequence = ++sequence,
            CreatedById = currentUser.UserId,
            CreatedAt = clock.UtcNow,
        });

        foreach (var proposal in selection.OrgChanges)
            Queue(BulkOnboardingActionType.PublishOrgChange, null, proposal.Id);
        foreach (var person in selection.Creates)
        {
            Queue(BulkOnboardingActionType.CreateEmployee, person.Record.Id, null);
            person.Record.RecordStatus = BulkOnboardingRecordStatus.Queued;
            person.Record.ErrorMessage = null;
        }
        foreach (var person in selection.Updates)
        {
            Queue(BulkOnboardingActionType.UpdateEmployee, person.Record.Id, null);
            person.Record.UpdateStatus = BulkOnboardingUpdateStatus.Queued;
            person.Record.ErrorMessage = null;
        }

        state.Current.Status = BulkOnboardingRevisionStatus.Frozen;
        run.RunStatus = BulkOnboardingRunStatus.Processing;
        run.CurrentStep = BulkOnboardingStep.Finalize;
        run.UnresolvedCount = state.Records.Count(BulkImportRunService.IsOutstanding);
        runs.Touch(run);
        runs.Log(run, BulkOnboardingEventType.Confirmed, BulkImportSummary.Sentence(
            ("confirmed", selection.Creates.Count, "new employee"),
            (selection.Creates.Count > 0 ? "" : "confirmed", selection.Updates.Count, "employee update"),
            (selection.Creates.Count + selection.Updates.Count > 0 ? "" : "confirmed", selection.OrgChanges.Count, "organization change")) + ".");
        try
        {
            await repository.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is UniqueConstraintConflictException or ConcurrencyConflictException)
        {
            // Confirm was pressed twice at the same moment, or something else changed the run: the first one wins.
            return Result<Guid>.Conflict(BulkImportRunService.ProcessingMessage);
        }
        return Result<Guid>.Success(job.Id);
    }

    private static bool SamePlan(BulkOnboardingPlan plan, BulkImportSelection now) =>
        Same(plan.CreateRecordIdsJson, now.Creates.Select(c => c.Record.Id))
        && Same(plan.UpdateRecordIdsJson, now.Updates.Select(c => c.Record.Id))
        && Same(plan.ProposalIdsJson, now.OrgChanges.Select(p => p.Id));

    private static bool Same(string json, IEnumerable<Guid> ids) => BulkImportJson.Read<List<Guid>>(json).ToHashSet().SetEquals(ids);
}
