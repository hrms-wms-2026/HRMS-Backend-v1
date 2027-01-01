using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.Storage.File.ServiceInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

public sealed record BulkImportUpload(string FileName, byte[] Content, string? SheetName, int? HeaderRow);

/// <summary>Reads an uploaded roster into a revision and keeps the original file.</summary>
public sealed class BulkImportFileService(
    IBulkImportRepository repository, BulkImportCodec codec, ICurrentUser currentUser, IDateTimeProvider clock,
    IUploadPurposePolicy uploadPolicy, IFileStorageService storage, IEntityAssetRepository assets,
    BulkImportLimits limits, ILogger<BulkImportFileService> logger)
{
    /// <summary>No access policy is registered for this owner, so the general file endpoint refuses these files. Only
    /// the import's own download, which checks the employee permission, serves them.</summary>
    public const string AssetOwnerType = "bulk_onboarding_revision";

    public Result<RosterFile> Read(BulkImportUpload upload)
    {
        var extension = Path.GetExtension(upload.FileName).ToLowerInvariant();
        if (extension is ".csv" or ".xlsx")
        {
            using var probe = new MemoryStream(upload.Content, writable: false);
            var signature = uploadPolicy.ValidateSignature(upload.FileName, probe);
            if (!signature.IsSuccess)
                return Result<RosterFile>.Failure(signature.Error!, signature.StatusCode ?? 400);
        }
        return RosterFileReader.Read(upload.Content, extension, limits, upload.SheetName, upload.HeaderRow);
    }

    public static string Checksum(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    public BulkOnboardingRevision NewRevision(BulkOnboardingBatch run, int number, string uploadMode) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = run.TenantId,
        BatchId = run.Id,
        RevisionNumber = number,
        UploadMode = uploadMode,
        UploadedById = currentUser.UserId,
        CreatedById = currentUser.UserId,
        CreatedAt = clock.UtcNow,
    };

    /// <summary>Puts the file's description and rows into the revision. The rows are returned, not linked to anyone yet.</summary>
    public List<BulkOnboardingRevisionRow> Fill(BulkOnboardingRevision revision, BulkImportUpload upload, RosterFile roster)
    {
        revision.Status = BulkOnboardingRevisionStatus.Uploaded;
        revision.FileName = Path.GetFileName(upload.FileName);
        revision.FileSizeBytes = upload.Content.LongLength;
        revision.FileFormat = Path.GetExtension(upload.FileName).TrimStart('.').ToLowerInvariant();
        revision.ChecksumSha256 = Checksum(upload.Content);
        revision.SheetNamesJson = BulkImportJson.Write(roster.SheetNames);
        revision.SheetName = roster.SheetName;
        revision.HeaderRowNumber = roster.HeaderRowNumber;
        revision.ColumnsJson = BulkImportJson.Write(roster.Headers);
        revision.MappingJson = null;
        revision.FileRowCount = roster.Rows.Count;

        return roster.Rows.Select((row, index) => new BulkOnboardingRevisionRow
        {
            Id = Guid.NewGuid(),
            TenantId = revision.TenantId,
            BatchId = revision.BatchId,
            RevisionId = revision.Id,
            RowNumber = index + 1,
            SheetRowNumber = row.SheetRowNumber,
            CellsEncrypted = codec.Write(row.Cells),
            CreatedById = currentUser.UserId,
            CreatedAt = clock.UtcNow,
        }).ToList();
    }

    /// <summary>Keeps the original file. An import never fails because file storage does: the run then says the original
    /// is unavailable.</summary>
    public async Task KeepOriginalAsync(BulkOnboardingRevision revision, BulkImportUpload upload, CancellationToken ct)
    {
        try
        {
            using var content = new MemoryStream(upload.Content, writable: false);
            var stored = await storage.UploadAsync(
                revision.TenantId, currentUser.UserId, revision.FileName, ContentType(revision.FileFormat),
                UploadPurposeCatalog.BulkOnboardingSource, content, ct);
            if (!stored.IsSuccess)
            {
                logger.LogWarning("The original file of bulk import revision {RevisionId} was not kept: {Reason}", revision.Id, stored.Error);
                return;
            }
            revision.FileRecordId = stored.Value!.Id;
            await assets.AddAsync(new EntityAsset
            {
                Id = Guid.NewGuid(),
                TenantId = revision.TenantId,
                OwnerType = AssetOwnerType,
                OwnerId = revision.Id,
                AssetPurpose = UploadPurposeCatalog.BulkOnboardingSource,
                FileRecordId = stored.Value.Id,
                IsPrimary = true,
                CreatedByType = "user",
                CreatedById = currentUser.UserId,
                CreatedAt = clock.UtcNow,
            }, ct);
            await repository.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The original file of bulk import revision {RevisionId} was not kept.", revision.Id);
        }
    }

    public async Task<byte[]?> OpenOriginalAsync(BulkOnboardingRevision revision, CancellationToken ct)
    {
        if (revision.FileRecordId is not { } fileId)
            return null;
        try
        {
            var opened = await storage.OpenReadAsync(revision.TenantId, fileId, ct);
            if (!opened.IsSuccess)
                return null;
            await using var stream = opened.Value!.Content;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The original file of bulk import revision {RevisionId} could not be read.", revision.Id);
            return null;
        }
    }

    public static string ContentType(string format) => format == "xlsx"
        ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        : "text/csv";
}
