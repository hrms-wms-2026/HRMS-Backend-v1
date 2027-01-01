using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;

/// <summary>Hides an import from the active list. Its people, files and history stay, and so do the employees.</summary>
public sealed record ArchiveBulkImportCommand(Guid RunId, bool AcknowledgeUnresolved) : IRequest<Result<BulkImportRunRef>>;

public sealed class ArchiveBulkImportCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, ICurrentUser currentUser, IDateTimeProvider clock)
    : IRequestHandler<ArchiveBulkImportCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(ArchiveBulkImportCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, null, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        if (run.UnresolvedCount > 0 && !request.AcknowledgeUnresolved)
            return Result<BulkImportRunRef>.UnprocessableEntity(
                $"{run.UnresolvedCount} people in this import are unresolved. Confirm that you want to archive it anyway.");
        run.ArchivedAt = clock.UtcNow;
        run.ArchivedById = currentUser.UserId;
        run.LastActivityAt = clock.UtcNow;
        runs.Log(run, BulkOnboardingEventType.Archived, "Archived the import.");
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

public sealed record RestoreBulkImportCommand(Guid RunId) : IRequest<Result<BulkImportRunRef>>;

public sealed class RestoreBulkImportCommandHandler(IBulkImportRepository repository, BulkImportRunService runs)
    : IRequestHandler<RestoreBulkImportCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(RestoreBulkImportCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        if (run.ArchivedAt is not null)
        {
            run.ArchivedAt = null;
            run.ArchivedById = null;
            runs.Touch(run);
            runs.Log(run, BulkOnboardingEventType.Restored, "Restored the import.");
            // The company moved on while the import was archived, so everyone is checked again.
            if (run.CurrentStep != BulkOnboardingStep.Map && run.CurrentStep != BulkOnboardingStep.Upload)
                await runs.LoadAsync(run, ct);
            await repository.SaveChangesAsync(ct);
        }
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

/// <summary>Remembers which step the user is on, so the import can be continued there.</summary>
public sealed record SetBulkImportStepCommand(Guid RunId, string Step) : IRequest<Result<BulkImportRunRef>>;

public sealed class SetBulkImportStepCommandHandler(IBulkImportRepository repository, BulkImportRunService runs)
    : IRequestHandler<SetBulkImportStepCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(SetBulkImportStepCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, null, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revision = (await repository.ListRevisionsAsync(run.TenantId, run.Id, ct))[^1];
        if (revision.Status == BulkOnboardingRevisionStatus.Uploaded && request.Step != BulkOnboardingStep.Map)
            return Result<BulkImportRunRef>.Conflict("Map the columns of the latest file first.");
        run.CurrentStep = request.Step;
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}
