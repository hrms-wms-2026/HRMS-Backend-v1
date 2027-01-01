using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.BulkImport;

public sealed record ListBulkImportsQuery(BulkImportRunFilter Filter) : IRequest<Result<BulkImportRunListResponse>>;

public sealed class ListBulkImportsQueryHandler(IBulkImportRepository repository, ICurrentUser currentUser)
    : IRequestHandler<ListBulkImportsQuery, Result<BulkImportRunListResponse>>
{
    public async Task<Result<BulkImportRunListResponse>> Handle(ListBulkImportsQuery request, CancellationToken ct)
    {
        var filter = request.Filter with { Page = Math.Max(1, request.Filter.Page), PageSize = Math.Clamp(request.Filter.PageSize, 1, 100) };
        var (items, total, counts) = await repository.ListRunsAsync(currentUser.TenantId, filter, ct);
        return Result<BulkImportRunListResponse>.Success(new BulkImportRunListResponse(items, total, filter.Page, filter.PageSize, counts));
    }
}

public sealed record GetBulkImportQuery(Guid RunId) : IRequest<Result<BulkImportRunResponse>>;

public sealed class GetBulkImportQueryHandler(IBulkImportRepository repository, BulkImportRunService runs)
    : IRequestHandler<GetBulkImportQuery, Result<BulkImportRunResponse>>
{
    public async Task<Result<BulkImportRunResponse>> Handle(GetBulkImportQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revisions = await repository.ListRevisionsAsync(run.TenantId, run.Id, ct);
        var records = await repository.ListRecordsAsync(run.TenantId, run.Id, ct);
        var proposals = await repository.ListProposalsAsync(run.TenantId, run.Id, ct);
        var outstanding = records.Where(BulkImportRunService.IsOutstanding).Select(r => r.Id).ToHashSet();
        var rows = await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct);
        var names = await repository.GetUserNamesAsync(run.TenantId,
            [run.CreatedByUserId, .. revisions.Select(r => r.UploadedById), .. run.ArchivedById is { } by ? new[] { by } : []], ct);
        string Name(Guid id) => names.GetValueOrDefault(id) ?? string.Empty;

        return Result<BulkImportRunResponse>.Success(new BulkImportRunResponse(
            run.Id, run.RunNumber, run.LegalEntityId, run.OriginalFileName, run.RunStatus, run.CurrentStep, run.CurrentRevisionNumber,
            run.EditVersion, BulkImportMapper.Counts(records), Name(run.CreatedByUserId), run.CreatedAt, run.LastActivityAt,
            run.CompletedAt, run.ArchivedAt, run.ArchivedById is { } archiver ? Name(archiver) : null,
            revisions.Select(r => new BulkImportRevisionResponse(
                r.RevisionNumber, r.UploadMode, r.Status, r.FileName, r.FileSizeBytes, r.FileFormat, r.FileRowCount, r.ReadyNewCount,
                r.IdenticalCount, r.DifferenceCount, r.UnresolvedCount, r.CreatedEmployeeCount, r.UpdatedEmployeeCount,
                r.FileRecordId is not null, Name(r.UploadedById), r.CreatedAt)).ToList(),
            BulkImportMapper.Proposals(proposals),
            BulkImportMapper.Groups(rows.Where(r => r.RecordId is { } id && outstanding.Contains(id)))));
    }
}

public sealed record GetBulkImportHistoryQuery(Guid RunId) : IRequest<Result<IReadOnlyList<BulkImportEventResponse>>>;

public sealed class GetBulkImportHistoryQueryHandler(IBulkImportRepository repository, BulkImportRunService runs)
    : IRequestHandler<GetBulkImportHistoryQuery, Result<IReadOnlyList<BulkImportEventResponse>>>
{
    public async Task<Result<IReadOnlyList<BulkImportEventResponse>>> Handle(GetBulkImportHistoryQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<IReadOnlyList<BulkImportEventResponse>>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var events = await repository.ListEventsAsync(run.TenantId, run.Id, ct);
        var names = await repository.GetUserNamesAsync(run.TenantId, events.Select(e => e.ActorUserId).Distinct().ToList(), ct);
        return Result<IReadOnlyList<BulkImportEventResponse>>.Success(events.Select(e => new BulkImportEventResponse(
            e.Id, e.EventType, e.Summary, e.RevisionNumber, e.RecordId, names.GetValueOrDefault(e.ActorUserId) ?? string.Empty, e.CreatedAt)).ToList());
    }
}

/// <summary>The progress of the import's latest confirmation.</summary>
public sealed record GetBulkImportJobQuery(Guid RunId) : IRequest<Result<BulkImportJobResponse>>;

public sealed class GetBulkImportJobQueryHandler(IBulkImportRepository repository, BulkImportRunService runs)
    : IRequestHandler<GetBulkImportJobQuery, Result<BulkImportJobResponse>>
{
    public async Task<Result<BulkImportJobResponse>> Handle(GetBulkImportJobQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportJobResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var job = await repository.GetLatestJobAsync(run.TenantId, run.Id, ct);
        if (job is null)
            return Result<BulkImportJobResponse>.NotFound("This import has not been confirmed yet.");

        var actions = await repository.ListActionsAsync(run.TenantId, job.Id, ct);
        var records = (await repository.ListRecordsAsync(run.TenantId, run.Id, ct)).ToDictionary(r => r.Id);
        var proposals = (await repository.ListProposalsAsync(run.TenantId, run.Id, ct)).ToDictionary(p => p.Id);

        int Count(string type, bool done) => actions.Count(a => a.ActionType == type && (!done || a.Status == BulkOnboardingActionStatus.Succeeded));
        return Result<BulkImportJobResponse>.Success(new BulkImportJobResponse(
            job.Id, job.Status, job.RevisionNumber, actions.Count,
            actions.Count(a => a.Status is not (BulkOnboardingActionStatus.Queued or BulkOnboardingActionStatus.Processing)),
            Count(BulkOnboardingActionType.CreateEmployee, false), Count(BulkOnboardingActionType.CreateEmployee, true),
            Count(BulkOnboardingActionType.UpdateEmployee, false), Count(BulkOnboardingActionType.UpdateEmployee, true),
            Count(BulkOnboardingActionType.PublishOrgChange, false), Count(BulkOnboardingActionType.PublishOrgChange, true),
            actions.Count(a => a.Status is BulkOnboardingActionStatus.Failed or BulkOnboardingActionStatus.NeedsReview),
            actions.Count(a => a.Status.StartsWith("waiting", StringComparison.Ordinal)),
            records.Values.Count(r => r.RecordStatus == BulkOnboardingRecordStatus.Unresolved),
            job.CreatedAt, job.StartedAt, job.CompletedAt,
            actions.OrderBy(a => a.Sequence).Select(a =>
            {
                var record = a.RecordId is { } recordId ? records.GetValueOrDefault(recordId) : null;
                var proposal = a.ProposalId is { } proposalId ? proposals.GetValueOrDefault(proposalId) : null;
                return new BulkImportJobActionResponse(
                    a.Id, a.ActionType, a.Status, a.RecordId, a.EmployeeId, record?.DisplayName ?? proposal?.Name ?? string.Empty,
                    record?.WorkEmail ?? proposal?.ProposalType, a.Message, a.CompletedAt);
            }).ToList()));
    }
}

/// <param name="Kind">original, full or unresolved.</param>
/// <param name="Format">csv or xlsx; the original always keeps its own.</param>
public sealed record DownloadBulkImportQuery(Guid RunId, string Kind, int? RevisionNumber, string Format) : IRequest<Result<BulkImportFile>>;

public sealed class DownloadBulkImportQueryHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportFileService files, BulkImportMapper mapper)
    : IRequestHandler<DownloadBulkImportQuery, Result<BulkImportFile>>
{
    public async Task<Result<BulkImportFile>> Handle(DownloadBulkImportQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportFile>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var file = request.Kind switch
        {
            "original" => await OriginalAsync(run, request.RevisionNumber, ct),
            "full" or "unresolved" when request.Format is BulkImportExporter.Csv or BulkImportExporter.Xlsx
                => await RosterAsync(run, request.Kind == "unresolved", request.Format, ct),
            _ => Result<BulkImportFile>.Failure("Choose the original, full or unresolved download, as csv or xlsx."),
        };
        if (file.IsSuccess)
            await repository.SaveChangesAsync(ct);
        return file;
    }

    private async Task<Result<BulkImportFile>> OriginalAsync(BulkOnboardingBatch run, int? number, CancellationToken ct)
    {
        var revisions = await repository.ListRevisionsAsync(run.TenantId, run.Id, ct);
        var revision = number is null ? revisions[^1] : revisions.FirstOrDefault(r => r.RevisionNumber == number);
        if (revision is null)
            return Result<BulkImportFile>.NotFound("This revision could not be found.");
        // The original shows every column exactly as uploaded, bank details included.
        var mapped = BulkImportJson.Read<List<BulkImportColumnMapping>>(revision.MappingJson)
            .Any(m => BulkImportFieldCatalog.Find(m.FieldKey) is { Sensitive: true });
        var suggested = BulkImportMappingSuggester.Suggest(BulkImportJson.Read<List<string>>(revision.ColumnsJson), BulkImportFieldCatalog.All)
            .Any(s => BulkImportFieldCatalog.Get(s.FieldKey).Sensitive);
        if ((mapped || suggested) && !mapper.CanReadSensitive)
            return Result<BulkImportFile>.Forbidden("This file contains bank details, which you do not have permission to see.");
        if (await files.OpenOriginalAsync(revision, ct) is not { } content)
            return Result<BulkImportFile>.NotFound("The original file is not available for this revision.");
        runs.Log(run, BulkOnboardingEventType.Downloaded, $"Downloaded the original file of revision {revision.RevisionNumber}.", revision.RevisionNumber);
        return Result<BulkImportFile>.Success(new BulkImportFile(content, BulkImportFileService.ContentType(revision.FileFormat), revision.FileName));
    }

    private async Task<Result<BulkImportFile>> RosterAsync(BulkOnboardingBatch run, bool unresolvedOnly, string format, CancellationToken ct)
    {
        // Stored results, not a new check: a download must never change the import.
        var records = (await repository.ListRecordsAsync(run.TenantId, run.Id, ct)).OrderBy(r => r.RowNumber)
            .Where(r => !unresolvedOnly || BulkImportRunService.IsOutstanding(r)).ToList();
        if (records.Count == 0)
            return Result<BulkImportFile>.NotFound("Nobody in this import is unresolved.");
        var content = await mapper.ExportAsync(repository, run, records, format, ct);
        var kind = unresolvedOnly ? "unresolved" : "full";
        runs.Log(run, BulkOnboardingEventType.Downloaded, unresolvedOnly
            ? $"Downloaded {records.Count} unresolved people." : $"Downloaded the full list of {records.Count} people.");
        return Result<BulkImportFile>.Success(new BulkImportFile(
            content, BulkImportFileService.ContentType(format), $"BI-{run.RunNumber:D4}-{kind}.{format}"));
    }
}
