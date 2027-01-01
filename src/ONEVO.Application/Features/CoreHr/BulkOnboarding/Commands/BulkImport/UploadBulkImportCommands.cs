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

/// <summary>Starts a new import run from its first file.</summary>
public sealed record UploadBulkImportCommand(Guid LegalEntityId, string FileName, byte[] Content, string? SheetName, int? HeaderRow)
    : IRequest<Result<BulkImportRunRef>>;

public sealed class UploadBulkImportCommandHandler(
    IBulkImportRepository repository, BulkImportFileService files, BulkImportLinker linker, BulkImportRunService runs,
    ICurrentUser currentUser, IDateTimeProvider clock) : IRequestHandler<UploadBulkImportCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(UploadBulkImportCommand request, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        if (!await repository.LegalEntityExistsAsync(tenantId, request.LegalEntityId, ct))
            return Result<BulkImportRunRef>.NotFound("The selected company could not be found.");
        var upload = new BulkImportUpload(request.FileName, request.Content, request.SheetName, request.HeaderRow);
        var roster = files.Read(upload);
        if (!roster.IsSuccess)
            return Result<BulkImportRunRef>.Failure(roster.Error!, roster.StatusCode ?? 400);

        var run = new BulkOnboardingBatch
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            LegalEntityId = request.LegalEntityId,
            OriginalFileName = Path.GetFileName(request.FileName),
            CreatedByUserId = currentUser.UserId,
            CreatedById = currentUser.UserId,
            CreatedAt = clock.UtcNow,
            LastActivityAt = clock.UtcNow,
            CurrentRevisionNumber = 1,
            CurrentStep = BulkOnboardingStep.Map,
            TotalRows = roster.Value!.Rows.Count,
        };
        var revision = files.NewRevision(run, 1, BulkOnboardingUploadMode.Initial);
        var rows = files.Fill(revision, upload, roster.Value);
        repository.Add(run);
        repository.Add(revision);
        foreach (var row in rows)
        {
            var record = linker.NewRecord(run, row.RowNumber, 1);
            row.RecordId = record.Id;
            repository.Add(record);
            repository.Add(row);
        }
        runs.Log(run, BulkOnboardingEventType.Uploaded, $"Uploaded {revision.FileName} with {BulkImportSummary.Count(rows.Count, "employee")}.");

        // Two people can start an import at the same moment and pick the same number: the unique index decides.
        for (var attempt = 1; ; attempt++)
        {
            run.RunNumber = await repository.NextRunNumberAsync(tenantId, ct);
            try
            {
                await repository.SaveChangesAsync(ct);
                break;
            }
            catch (UniqueConstraintConflictException) when (attempt < 5)
            {
            }
        }
        await files.KeepOriginalAsync(revision, upload, ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

/// <summary>Adds a corrected file to a run as its next revision.</summary>
/// <param name="ReuseMapping">Use the previous file's mapping when the columns have the same headers.</param>
public sealed record UploadBulkImportRevisionCommand(
    Guid RunId, string FileName, byte[] Content, string? SheetName, int? HeaderRow, string? UploadMode, bool ReuseMapping,
    string? DateFormat, bool DetectDifferences, int? ExpectedVersion) : IRequest<Result<BulkImportRunRef>>;

public sealed class UploadBulkImportRevisionCommandHandler(
    IBulkImportRepository repository, BulkImportFileService files, BulkImportRunService runs, BulkImportMappingService mappings,
    ICurrentUser currentUser) : IRequestHandler<UploadBulkImportRevisionCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(UploadBulkImportRevisionCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revisions = await repository.ListRevisionsAsync(run.TenantId, run.Id, ct);
        var previous = revisions[^1];
        if (previous.Status == BulkOnboardingRevisionStatus.Uploaded)
            return Result<BulkImportRunRef>.Conflict("Map the columns of the last file first, or replace that file.");
        if (previous.ChecksumSha256 == BulkImportFileService.Checksum(request.Content))
            return Result<BulkImportRunRef>.Conflict($"This is the same file as revision {previous.RevisionNumber}. Correct it, then upload it again.");

        var upload = new BulkImportUpload(request.FileName, request.Content, request.SheetName, request.HeaderRow);
        var roster = files.Read(upload);
        if (!roster.IsSuccess)
            return Result<BulkImportRunRef>.Failure(roster.Error!, roster.StatusCode ?? 400);

        var revision = files.NewRevision(run, previous.RevisionNumber + 1, request.UploadMode ?? BulkOnboardingUploadMode.Other);
        var rows = files.Fill(revision, upload, roster.Value!);
        revision.DetectDifferences = request.DetectDifferences;
        var options = BulkImportJson.Read<BulkImportOptions>(previous.OptionsJson);
        if (BulkImportDateFormats.IsChoice(request.DateFormat))
            foreach (var field in BulkImportFieldCatalog.All.Where(f => f.DataType == BulkImportFieldTypes.Date))
                options.DateFormats[field.Key] = request.DateFormat!;
        revision.OptionsJson = BulkImportJson.Write(options);
        repository.Add(revision);
        foreach (var row in rows)
            repository.Add(row);

        run.CurrentRevisionNumber = revision.RevisionNumber;
        run.CurrentStep = BulkOnboardingStep.Map;
        runs.Touch(run);
        runs.Log(run, BulkOnboardingEventType.RevisionUploaded, $"Uploaded {revision.FileName} with {BulkImportSummary.Count(rows.Count, "employee")} as revision {revision.RevisionNumber}.");
        await repository.SaveChangesAsync(ct);
        await files.KeepOriginalAsync(revision, upload, ct);

        // Same headers as last time: nothing to map, go straight to what the file changes.
        if (request.ReuseMapping && !(roster.Value!.NeedsSheetChoice)
            && BulkImportMappingService.Reuse(previous, revision) is { } mapping
            && mappings.Check(revision, mapping, currentUser.TenantId) is null)
            await mappings.ApplyAsync(run, revision, mapping, options, ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

/// <summary>Reads the current file again from another sheet or header row, or puts another file in its place. Allowed
/// until its people have been confirmed.</summary>
public sealed record ReplaceBulkImportSourceCommand(
    Guid RunId, string? FileName, byte[]? Content, string? SheetName, int? HeaderRow, int? ExpectedVersion)
    : IRequest<Result<BulkImportRunRef>>;

public sealed class ReplaceBulkImportSourceCommandHandler(
    IBulkImportRepository repository, BulkImportFileService files, BulkImportLinker linker, BulkImportRunService runs)
    : IRequestHandler<ReplaceBulkImportSourceCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(ReplaceBulkImportSourceCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revision = (await repository.ListRevisionsAsync(run.TenantId, run.Id, ct))[^1];
        if (revision.Status == BulkOnboardingRevisionStatus.Frozen)
            return Result<BulkImportRunRef>.Conflict("People from this file were already confirmed. Upload a corrected file instead.");

        var content = request.Content ?? await files.OpenOriginalAsync(revision, ct);
        if (content is null)
            return Result<BulkImportRunRef>.Conflict("The original file is not available. Choose the file again.");
        var upload = new BulkImportUpload(request.FileName ?? revision.FileName, content, request.SheetName, request.HeaderRow);
        var roster = files.Read(upload);
        if (!roster.IsSuccess)
            return Result<BulkImportRunRef>.Failure(roster.Error!, roster.StatusCode ?? 400);

        var oldRows = await repository.ListRevisionRowsAsync(run.TenantId, revision.Id, ct);
        await linker.UnlinkAsync(run, revision, oldRows, ct);
        foreach (var row in oldRows)
            repository.Remove(row);
        await repository.SaveChangesAsync(ct);

        var rows = files.Fill(revision, upload, roster.Value!);
        foreach (var row in rows)
        {
            if (revision.RevisionNumber == 1)
            {
                var record = linker.NewRecord(run, row.RowNumber, 1);
                row.RecordId = record.Id;
                repository.Add(record);
            }
            repository.Add(row);
        }
        if (revision.RevisionNumber == 1)
        {
            run.OriginalFileName = revision.FileName;
            run.TotalRows = rows.Count;
            run.UnresolvedCount = 0;
            run.RunStatus = BulkOnboardingRunStatus.Draft;
        }
        run.CurrentStep = BulkOnboardingStep.Map;
        runs.Touch(run);
        runs.Log(run, BulkOnboardingEventType.SourceChanged, $"Read {rows.Count} employees from {revision.FileName}.");
        await repository.SaveChangesAsync(ct);
        if (request.Content is not null)
        {
            revision.FileRecordId = null;
            await files.KeepOriginalAsync(revision, upload, ct);
            await repository.SaveChangesAsync(ct);
        }
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}
