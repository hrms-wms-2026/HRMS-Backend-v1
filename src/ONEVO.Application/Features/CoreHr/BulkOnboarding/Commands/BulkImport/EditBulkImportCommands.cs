using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;

/// <summary>Changes staged values of one or more people and checks everyone again. Nothing outside the import changes.
/// A null value takes the file's value away.</summary>
public sealed record EditBulkImportRecordsCommand(
    Guid RunId, IReadOnlyList<Guid> RecordIds, IReadOnlyDictionary<string, string?> Changes, int? ExpectedVersion)
    : IRequest<Result<BulkImportRunRef>>;

public sealed class EditBulkImportRecordsCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportEditor editor)
    : IRequestHandler<EditBulkImportRecordsCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(EditBulkImportRecordsCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var state = await runs.LoadAsync(run, ct);
        foreach (var recordId in request.RecordIds.Distinct())
        {
            if (state.Candidate(recordId) is not { } candidate)
                return Result<BulkImportRunRef>.NotFound("This person is no longer part of the import.");
            if (editor.Apply(state, candidate, request.Changes) is { } problem)
                return Result<BulkImportRunRef>.UnprocessableEntity(problem);
        }
        var fields = string.Join(", ", request.Changes.Keys.Select(k => BulkImportFieldCatalog.Get(k).Label.ToLowerInvariant()));
        runs.Log(run, BulkOnboardingEventType.Edited, request.RecordIds.Count == 1 ? $"Changed {fields}." : $"Changed {fields} for {request.RecordIds.Count} people.",
            recordId: request.RecordIds.Count == 1 ? request.RecordIds[0] : null);
        runs.Touch(run);
        await runs.EvaluateAsync(state, ct);
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

/// <summary>Says who an unmatched row of a corrected file is: an earlier person of the import, or someone new.</summary>
public sealed record LinkBulkImportRecordCommand(Guid RunId, Guid RecordId, Guid? SameAsRecordId, int? ExpectedVersion)
    : IRequest<Result<BulkImportRunRef>>;

public sealed class LinkBulkImportRecordCommandHandler(IBulkImportRepository repository, BulkImportRunService runs)
    : IRequestHandler<LinkBulkImportRecordCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(LinkBulkImportRecordCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var records = await repository.ListRecordsAsync(run.TenantId, run.Id, ct);
        var rows = await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct);
        var record = records.FirstOrDefault(r => r.Id == request.RecordId);
        var row = rows.FirstOrDefault(r => r.RecordId == request.RecordId);
        if (record is null || row is null || !row.LinkReviewRequired)
            return Result<BulkImportRunRef>.NotFound("This person does not need to be matched.");

        row.LinkReviewRequired = false;
        if (request.SameAsRecordId is { } targetId)
        {
            var target = records.FirstOrDefault(r => r.Id == targetId);
            if (target is null || target.LatestRevisionNumber >= record.LatestRevisionNumber || !BulkImportRunService.IsOutstanding(target))
                return Result<BulkImportRunRef>.UnprocessableEntity("Choose an earlier person of this import who is still unresolved.");
            row.RecordId = target.Id;
            target.LatestRevisionNumber = record.LatestRevisionNumber;
            target.RecordStatus = BulkOnboardingRecordStatus.Unresolved;
            await repository.ForgetRecordsAsync(run.TenantId, [record.Id], ct);
            repository.Remove(record);
        }
        runs.Log(run, BulkOnboardingEventType.Linked, request.SameAsRecordId is null ? "Marked a person of the corrected file as new." : "Matched a corrected row to an earlier person.");
        runs.Touch(run);
        await repository.SaveChangesAsync(ct);
        await runs.LoadAsync(run, ct);
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

public sealed record BulkImportDecisionInput(Guid RecordId, string FieldKey, string Choice);

/// <summary>Keeps or accepts file values for people who already work here. Deciding changes nothing by itself: accepted
/// values are written only when the import is confirmed.</summary>
public sealed record DecideBulkImportDifferencesCommand(
    Guid RunId, IReadOnlyList<BulkImportDecisionInput> Decisions, int? ExpectedVersion) : IRequest<Result<BulkImportRunRef>>;

public sealed class DecideBulkImportDifferencesCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportCodec codec, BulkImportMapper mapper,
    ICurrentUser currentUser, IDateTimeProvider clock) : IRequestHandler<DecideBulkImportDifferencesCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(DecideBulkImportDifferencesCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        // What the reviewer was shown is what the last check stored; the fresh check below may already differ.
        var shown = (await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct)).Where(r => r.RecordId is not null)
            .ToDictionary(r => r.RecordId!.Value, codec.Differences);
        var state = await runs.LoadAsync(run, ct);

        var accepted = new List<BulkOnboardingFieldDecision>();
        foreach (var input in request.Decisions)
        {
            var candidate = state.Candidate(input.RecordId);
            var difference = candidate?.Differences.FirstOrDefault(d => d.FieldKey == input.FieldKey);
            var seen = shown.GetValueOrDefault(input.RecordId)?.FirstOrDefault(d => d.FieldKey == input.FieldKey);
            if (candidate is null || difference is null || seen is null
                || seen.CurrentValue != difference.CurrentValue || seen.ProposedValue != difference.ProposedValue)
            {
                await repository.SaveChangesAsync(ct);
                return Result<BulkImportRunRef>.Conflict("An employee's details changed while you were reviewing. Check the latest values and decide again.");
            }
            if (!difference.CanApply)
                return Result<BulkImportRunRef>.UnprocessableEntity(difference.Reason ?? "This value cannot be changed here.");
            if (BulkImportFieldCatalog.Get(input.FieldKey).Sensitive && !mapper.CanReadSensitive)
                return Result<BulkImportRunRef>.Forbidden("You do not have permission to change bank details.");

            accepted.Add(new BulkOnboardingFieldDecision
            {
                Id = Guid.NewGuid(),
                TenantId = run.TenantId,
                BatchId = run.Id,
                RecordId = input.RecordId,
                RevisionNumber = candidate.Record.LatestRevisionNumber,
                EmployeeId = candidate.Existing!.Id,
                FieldKey = input.FieldKey,
                CurrentValueHash = BulkImportEvaluator.Hash(input.FieldKey, difference.CurrentValue),
                ProposedValueHash = BulkImportEvaluator.Hash(input.FieldKey, difference.ProposedValue),
                ValueSource = difference.Source,
                Choice = input.Choice,
                ReviewedById = currentUser.UserId,
                ReviewedAt = clock.UtcNow,
                CreatedById = currentUser.UserId,
                CreatedAt = clock.UtcNow,
            });
        }

        // Earlier decisions step aside first: the database allows one live decision per field.
        var replaced = state.Decisions.Where(d => accepted.Any(a => a.RecordId == d.RecordId && a.FieldKey == d.FieldKey)).ToList();
        foreach (var old in replaced)
        {
            old.SupersededAt = clock.UtcNow;
            state.Decisions.Remove(old);
        }
        if (replaced.Count > 0)
            await repository.SaveChangesAsync(ct);
        foreach (var decision in accepted)
        {
            repository.Add(decision);
            state.Decisions.Add(decision);
        }

        var people = request.Decisions.Select(d => d.RecordId).Distinct().Count();
        var applied = request.Decisions.Count(d => d.Choice == BulkOnboardingDecisionChoice.ApplyProposal);
        runs.Log(run, BulkOnboardingEventType.Decided, $"Reviewed {BulkImportSummary.Count(request.Decisions.Count, "change")} for {BulkImportSummary.Count(people, "existing employee")}: {applied} accepted, {request.Decisions.Count - applied} kept.");
        runs.Touch(run);
        await runs.EvaluateAsync(state, ct);
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

/// <summary>Stages a department, a position or a bigger capacity. Nothing in the organization changes until the import
/// is confirmed. <paramref name="ApplyToRecordIds"/> are moved to it right away, in the import only.</summary>
public sealed record StageBulkImportOrgChangeCommand(
    Guid RunId, string Type, string? Name, string? Code, string? DepartmentRef, Guid? ParentDepartmentId, Guid? ReportsToPositionId,
    Guid? PositionId, int? Capacity, IReadOnlyList<Guid> ApplyToRecordIds, int? ExpectedVersion) : IRequest<Result<BulkImportRunRef>>;

public sealed class StageBulkImportOrgChangeCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportEditor editor, ICurrentUser currentUser, IDateTimeProvider clock)
    : IRequestHandler<StageBulkImportOrgChangeCommand, Result<BulkImportRunRef>>
{
    public const string PermissionMessage = "You need permission to manage the organization to propose this change.";

    public async Task<Result<BulkImportRunRef>> Handle(StageBulkImportOrgChangeCommand request, CancellationToken ct)
    {
        if (!currentUser.HasPermission(PermissionCatalog.Org.Manage))
            return Result<BulkImportRunRef>.Forbidden(PermissionMessage);
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var state = await runs.LoadAsync(run, ct);

        var proposal = new BulkOnboardingOrgProposal
        {
            Id = Guid.NewGuid(),
            TenantId = run.TenantId,
            BatchId = run.Id,
            ProposalType = request.Type,
            Name = request.Name?.Trim() ?? string.Empty,
            Code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim(),
            RequestedById = currentUser.UserId,
            CreatedById = currentUser.UserId,
            CreatedAt = clock.UtcNow,
        };
        if (Fill(proposal, request, state) is { } problem)
            return Result<BulkImportRunRef>.UnprocessableEntity(problem);

        if (request.Type == BulkOnboardingProposalType.IncreaseCapacity)
            foreach (var older in state.Proposals.Where(p => p.ProposalType == request.Type && p.PositionId == request.PositionId
                         && p.Status is BulkOnboardingProposalStatus.Staged or BulkOnboardingProposalStatus.Failed))
                older.Status = BulkOnboardingProposalStatus.Removed;
        repository.Add(proposal);
        state.Proposals.Add(proposal);

        var reference = BulkImportRef.Proposal(proposal.Id);
        var changes = request.Type switch
        {
            BulkOnboardingProposalType.CreateDepartment => new Dictionary<string, string?> { [BulkImportFieldCatalog.Department] = reference },
            BulkOnboardingProposalType.CreatePosition => new Dictionary<string, string?>
            {
                [BulkImportFieldCatalog.Department] = request.DepartmentRef,
                [BulkImportFieldCatalog.Position] = reference,
            },
            _ => [],
        };
        if (changes.Count > 0)
            foreach (var recordId in request.ApplyToRecordIds.Distinct())
                if (state.Candidate(recordId) is { } candidate && editor.Apply(state, candidate, changes) is { } notApplied)
                    return Result<BulkImportRunRef>.UnprocessableEntity(notApplied);

        runs.Log(run, BulkOnboardingEventType.OrgChangeStaged, request.Type switch
        {
            BulkOnboardingProposalType.CreateDepartment => $"Proposed the department {proposal.Name}.",
            BulkOnboardingProposalType.CreatePosition => $"Proposed the position {proposal.Name}.",
            _ => $"Proposed {proposal.Capacity} places for {proposal.Name}.",
        });
        runs.Touch(run);
        await runs.EvaluateAsync(state, ct);
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }

    private static string? Fill(BulkOnboardingOrgProposal proposal, StageBulkImportOrgChangeCommand request, BulkImportState state)
    {
        bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
        var data = state.Reference;
        switch (request.Type)
        {
            case BulkOnboardingProposalType.CreateDepartment:
                if (proposal.Name.Length == 0)
                    return "Enter a department name.";
                if (data.Departments.Any(d => Same(d.Name, proposal.Name)))
                    return $"The department \"{proposal.Name}\" already exists. Choose it from the list instead.";
                if (proposal.Code is not null && data.Departments.Any(d => Same(d.Code, proposal.Code)))
                    return $"The department code \"{proposal.Code}\" is already in use.";
                if (request.ParentDepartmentId is { } parentId && data.Departments.All(d => d.Ref != parentId.ToString()))
                    return "The parent department could not be found.";
                proposal.ParentDepartmentId = request.ParentDepartmentId;
                return null;

            case BulkOnboardingProposalType.CreatePosition:
                if (proposal.Name.Length == 0)
                    return "Enter a position name.";
                if (proposal.Code is null)
                    return "Enter a position code.";
                if (data.Departments.FirstOrDefault(d => d.Ref == request.DepartmentRef) is not { } department)
                    return "Choose the department this position belongs to.";
                if (data.Positions.Any(p => Same(p.Name, proposal.Name)))
                    return $"The company already has a position named \"{proposal.Name}\". Choose it from the list instead.";
                if (data.Positions.Any(p => Same(p.Code, proposal.Code)))
                    return $"The position code \"{proposal.Code}\" is already in use.";
                if (request.ReportsToPositionId is { } managerId && data.Positions.All(p => p.Ref != managerId.ToString()))
                    return "The position this one reports to could not be found.";
                if (request.Capacity is not >= 1)
                    return "Enter how many people can hold this position.";
                if (BulkImportRef.IsProposal(department.Ref, out var stagedDepartment))
                    proposal.DepartmentProposalId = stagedDepartment;
                else
                    proposal.DepartmentId = Guid.Parse(department.Ref);
                proposal.ReportsToPositionId = request.ReportsToPositionId;
                proposal.Capacity = request.Capacity;
                return null;

            default:
                if (data.Positions.FirstOrDefault(p => p.Ref == request.PositionId?.ToString()) is not { } position)
                    return "Choose the position that needs more places.";
                var staged = state.Proposals.FirstOrDefault(p => p.ProposalType == request.Type && p.PositionId == request.PositionId
                    && p.Status == BulkOnboardingProposalStatus.Staged);
                var live = staged?.BaselineCapacity ?? position.Capacity;
                if (request.Capacity is not { } wanted || wanted <= live)
                    return $"{position.Name} has {live} places now. Enter a higher number.";
                proposal.Name = position.Name;
                proposal.PositionId = request.PositionId;
                proposal.Capacity = wanted;
                proposal.BaselineCapacity = live;
                return null;
        }
    }
}

public sealed record RemoveBulkImportOrgChangeCommand(Guid RunId, Guid ProposalId, int? ExpectedVersion) : IRequest<Result<BulkImportRunRef>>;

public sealed class RemoveBulkImportOrgChangeCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportCodec codec, ICurrentUser currentUser)
    : IRequestHandler<RemoveBulkImportOrgChangeCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(RemoveBulkImportOrgChangeCommand request, CancellationToken ct)
    {
        if (!currentUser.HasPermission(PermissionCatalog.Org.Manage))
            return Result<BulkImportRunRef>.Forbidden(StageBulkImportOrgChangeCommandHandler.PermissionMessage);
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var state = await runs.LoadAsync(run, ct);
        var open = state.Proposals
            .Where(p => p.Status is BulkOnboardingProposalStatus.Staged or BulkOnboardingProposalStatus.Failed).ToList();
        var proposal = open.FirstOrDefault(p => p.Id == request.ProposalId);
        if (proposal is null)
            return Result<BulkImportRunRef>.NotFound("This proposed change could not be found.");
        if (open.Any(p => p.DepartmentProposalId == proposal.Id))
            return Result<BulkImportRunRef>.Conflict("A proposed position uses this department. Remove that position first.");

        proposal.Status = BulkOnboardingProposalStatus.Removed;
        var reference = BulkImportRef.Proposal(proposal.Id);
        foreach (var candidate in state.Candidates)
        {
            var edits = codec.Edits(candidate.Row);
            var affected = edits.Where(e => e.Value.Value == reference).Select(e => e.Key).ToList();
            if (affected.Count == 0)
                continue;
            foreach (var key in affected)
                edits.Remove(key);
            candidate.Row.EditsEncrypted = edits.Count == 0 ? null : codec.Write(edits);
        }
        runs.Log(run, BulkOnboardingEventType.OrgChangeRemoved, $"Removed the proposal for {proposal.Name}.");
        runs.Touch(run);
        await runs.EvaluateAsync(state, ct);
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}
