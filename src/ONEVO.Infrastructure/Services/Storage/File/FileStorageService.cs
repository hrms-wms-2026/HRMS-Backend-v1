using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Storage.File.DTOs.Responses;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Features.Storage.File.RepositoryInterfaces;
using ONEVO.Application.Features.Storage.File.ServiceInterfaces;
using ONEVO.Domain.Features.Storage.File.Entities;
using ONEVO.Infrastructure.Configuration;
using ONEVO.Infrastructure.ExternalServices.Storage;
using ONEVO.Domain.Common;

namespace ONEVO.Infrastructure.Services.Storage.File;

public sealed class FileStorageService : IFileStorageService
{
    private readonly IFileUploadReservationRepository _reservations;
    private readonly IFileRecordRepository _fileRecords;
    private readonly IStorageQuotaService _quota;
    private readonly IObjectStorageAdapter _objectStorage;
    private readonly IUploadPurposePolicy _purposePolicy;
    private readonly IAvatarImageProcessor _avatarImageProcessor;
    private readonly IImageSanitizer _imageSanitizer;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDateTimeProvider _clock;
    private readonly FileStorageOptions _options;
    private readonly ILogger<FileStorageService> _logger;

    public FileStorageService(
        IFileUploadReservationRepository reservations,
        IFileRecordRepository fileRecords,
        IStorageQuotaService quota,
        IObjectStorageAdapter objectStorage,
        IUploadPurposePolicy purposePolicy,
        IAvatarImageProcessor avatarImageProcessor,
        IImageSanitizer imageSanitizer,
        IUnitOfWork unitOfWork,
        IDateTimeProvider clock,
        IOptions<FileStorageOptions> options,
        ILogger<FileStorageService> logger)
    {
        _reservations = reservations;
        _fileRecords = fileRecords;
        _quota = quota;
        _objectStorage = objectStorage;
        _purposePolicy = purposePolicy;
        _avatarImageProcessor = avatarImageProcessor;
        _imageSanitizer = imageSanitizer;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<Result<FileUploadReservationDto>> BeginReservationAsync(
        Guid tenantId,
        Guid userId,
        string originalFileName,
        string contentType,
        long fileSizeBytes,
        string purpose,
        CancellationToken ct = default)
    {
        // Step 1: purpose-aware validation happens before any quota or DB work.
        var validation = _purposePolicy.ValidateUpload(purpose, originalFileName, contentType, fileSizeBytes);
        if (!validation.IsSuccess)
        {
            return Result<FileUploadReservationDto>.Failure(validation.Error!, validation.StatusCode ?? 400);
        }

        // Step 2: reserve quota bytes atomically before creating any row.
        var reserveResult = await _quota.ReserveStorageAsync(tenantId, fileSizeBytes, ct);
        if (!reserveResult.IsSuccess)
        {
            return Result<FileUploadReservationDto>.Failure(reserveResult.Error!, reserveResult.StatusCode ?? 409);
        }

        // Step 3: generate a fully server-controlled storage key. The client
        // never influences the path beyond the sanitized file name.
        var now = _clock.UtcNow;

        var reservation = new FileUploadReservation
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            ReservedBytes = fileSizeBytes,
            Status = FileUploadReservationStatus.Active,
            ReservedByUserId = userId,
            ExpiresAt = now.AddMinutes(_options.ReservationTtlMinutes),
            CompletedFileRecordId = null,
            CreatedAt = now,
            UpdatedAt = now
        };

        // Step 4: persist the reservation. If this fails, release the bytes we
        // already reserved so they are not stranded.
        try
        {
            await _reservations.AddAsync(reservation, ct);
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist file upload reservation for tenant {TenantId}.", tenantId);
            await _quota.ReleaseReservedStorageAsync(tenantId, fileSizeBytes, ct);
            return Result<FileUploadReservationDto>.Failure("file_reservation_failed", 500);
        }

        return Result<FileUploadReservationDto>.Success(new FileUploadReservationDto(
            reservation.Id,
            reservation.TenantId,
            reservation.ReservedBytes,
            reservation.Status,
            reservation.ExpiresAt,
            reservation.CreatedAt));
    }

    public async Task<Result<FileRecordDto>> CompleteUploadAsync(
        Guid tenantId,
        Guid reservationId,
        string purpose,
        string originalFileName,
        string contentType,
        string checksumSha256,
        CancellationToken ct = default)
    {
        return await CompleteUploadCoreAsync(
            tenantId,
            reservationId,
            purpose,
            originalFileName,
            originalFileName,
            contentType,
            checksumSha256,
            ct);
    }

    private async Task<Result<FileRecordDto>> CompleteUploadCoreAsync(
        Guid tenantId,
        Guid reservationId,
        string purpose,
        string originalFileName,
        string storageFileName,
        string contentType,
        string checksumSha256,
        CancellationToken ct,
        string? detectedContentType = null)
    {
        // Step 1: load the reservation and confirm it is still active.
        var reservation = await _reservations.GetByIdAsync(tenantId, reservationId, ct);
        if (reservation is null)
        {
            return Result<FileRecordDto>.NotFound("Upload reservation not found.");
        }

        if (reservation.Status != FileUploadReservationStatus.Active)
        {
            return Result<FileRecordDto>.Conflict(
                $"Upload reservation is '{reservation.Status}' and cannot be completed.");
        }

        var now = _clock.UtcNow;
        if (reservation.ExpiresAt <= now)
        {
            return Result<FileRecordDto>.Conflict("Upload reservation has expired and cannot be completed.");
        }

        var validation = _purposePolicy.ValidateUpload(
            purpose, storageFileName, contentType, reservation.ReservedBytes);
        if (!validation.IsSuccess)
        {
            return Result<FileRecordDto>.Failure(validation.Error!, validation.StatusCode ?? 400);
        }

        if (checksumSha256.Length != 64 || !checksumSha256.All(Uri.IsHexDigit))
        {
            return Result<FileRecordDto>.Failure("checksumSha256 must be a 64-character hexadecimal value.", 400);
        }

        var safeFileName = _purposePolicy.SanitizeFileName(storageFileName);
        var storageKey = _purposePolicy.GenerateStorageKey(
            tenantId, reservationId, purpose, safeFileName);

        if (!await _objectStorage.ObjectExistsAsync(storageKey, ct))
        {
            return Result<FileRecordDto>.Conflict("Uploaded object was not found for this reservation.");
        }
        var fileRecord = new FileRecord
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            StorageKey = storageKey,
            OriginalFileName = originalFileName,
            SafeFileName = safeFileName,
            ContentType = contentType,
            DetectedContentType = detectedContentType,
            FileSizeBytes = reservation.ReservedBytes,
            ChecksumSha256 = checksumSha256,
            UploadedByUserId = reservation.ReservedByUserId,
            // No scan pipeline exists in this Phase 1 foundation step. A future
            // scan integration must flip this to Available/Quarantined.
            Status = FileRecordStatus.PendingScan,
            ScanProvider = null,
            ScanResultCode = null,
            ScanCompletedAt = null,
            CreatedAt = now,
            UpdatedAt = now,
            DeletedAt = null,
            StorageDeletedAt = null
        };

        // Step 2: atomically flip the reservation Active -> Completed. This is
        // the guard that makes double-complete impossible under concurrency —
        // only one caller's conditional UPDATE can match status = 'active'.
        // Step 3: persist the file_records row. If this fails, the object is
        // already sitting in R2 orphaned — roll it back, release the bytes, and
        // put the reservation into Cancelled so it is not left stuck at
        // Completed with no matching file record.
        try
        {
            var completed = await _reservations.TryCompleteUploadAsync(reservation, fileRecord, now, ct);
            if (!completed)
            {
                return Result<FileRecordDto>.Conflict(
                    "Upload reservation was already completed, cancelled, or expired.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist file record for tenant {TenantId} after successful upload.", tenantId);

            try
            {
                await _objectStorage.DeleteObjectAsync(storageKey, ct);
            }
            catch (ObjectStorageException deleteEx)
            {
                _logger.LogError(
                    deleteEx,
                    "Failed to roll back an orphaned R2 object for tenant {TenantId}.", tenantId);
            }

            await CancelReservationAsync(tenantId, reservationId, "metadata_completion_failed", ct);

            return Result<FileRecordDto>.Failure("file_metadata_save_failed", 500);
        }

        // Step 4: move the reserved bytes to used bytes now that both the
        // object and the metadata row are durably saved.
        return Result<FileRecordDto>.Success(new FileRecordDto(
            fileRecord.Id,
            fileRecord.TenantId,
            fileRecord.StorageKey,
            fileRecord.OriginalFileName,
            fileRecord.SafeFileName,
            fileRecord.ContentType,
            fileRecord.FileSizeBytes,
            fileRecord.ChecksumSha256,
            fileRecord.Status,
            fileRecord.CreatedAt,
            fileRecord.UploadedByUserId,
            fileRecord.DeletedAt));
    }

    public async Task<Result> CancelReservationAsync(
        Guid tenantId,
        Guid reservationId,
        string reason,
        CancellationToken ct = default)
    {
        var reservation = await _reservations.GetByIdAsync(tenantId, reservationId, ct);
        if (reservation is null)
        {
            return Result.NotFound("Upload reservation not found.");
        }

        // Already cancelled/expired: idempotently safe, no-op success.
        if (reservation.Status == FileUploadReservationStatus.Cancelled
            || reservation.Status == FileUploadReservationStatus.Expired)
        {
            return Result.Success();
        }

        // Already completed: cancelling after completion is rejected, not
        // silently accepted, since bytes have already moved to used.
        if (reservation.Status == FileUploadReservationStatus.Completed)
        {
            return Result.Conflict("Upload reservation was already completed and cannot be cancelled.");
        }

        var transitioned = await _reservations.TryTransitionStatusAsync(
            tenantId, reservationId, FileUploadReservationStatus.Active, FileUploadReservationStatus.Cancelled, null, ct);

        if (!transitioned)
        {
            // Lost a race with a concurrent complete/cancel call — the other
            // caller's outcome stands; treat this call as a safe no-op.
            return Result.Success();
        }

        await _quota.ReleaseReservedStorageAsync(tenantId, reservation.ReservedBytes, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result<string>> GetSignedUrlAsync(
        Guid tenantId,
        Guid fileRecordId,
        TimeSpan expiry,
        CancellationToken ct = default)
    {
        var fileRecord = await _fileRecords.GetByIdAsync(tenantId, fileRecordId, ct);
        if (fileRecord is null)
            return Result<string>.Failure("file_record_not_found", 404);

        var url = await _objectStorage.GetSignedUrlAsync(fileRecord.StorageKey, expiry, ct);
        return Result<string>.Success(url);
    }

    public async Task<Result<FileRecordDto>> UploadAsync(
        Guid tenantId,
        Guid userId,
        string originalFileName,
        string contentType,
        string purpose,
        Stream content,
        CancellationToken ct = default)
    {
        if (content is null || content.Length <= 0)
        {
            return Result<FileRecordDto>.Failure("Upload content is empty.", 400);
        }

        // Task 23: check the file exactly as the client sent it - allow-listed extension and
        // Content-Type for the purpose, size, and the real file signature (magic bytes) - before any
        // decoding, quota or storage work. The stored bytes are checked again below.
        var sourceValidation = _purposePolicy.ValidateUpload(
            purpose, originalFileName, contentType, content.Length);
        if (!sourceValidation.IsSuccess)
        {
            return Result<FileRecordDto>.Failure(
                sourceValidation.Error!, sourceValidation.StatusCode ?? 400);
        }

        using var source = new MemoryStream();
        if (content.CanSeek)
            content.Position = 0;
        await content.CopyToAsync(source, ct);
        source.Position = 0;

        var sourceSignature = _purposePolicy.ValidateSignature(originalFileName, source);
        if (!sourceSignature.IsSuccess)
        {
            return Result<FileRecordDto>.Failure(
                sourceSignature.Error!, sourceSignature.StatusCode ?? 400);
        }

        Stream uploadContent = source;
        Stream? processedContent = null;
        var storageFileName = originalFileName;
        var storedContentType = contentType;

        if (purpose.Equals(UploadPurposeCatalog.EmployeeAvatar, StringComparison.Ordinal))
        {
            // Avatars are cropped and normalized to a 256px WebP, which also strips metadata.
            var processed = await _avatarImageProcessor.ProcessAsync(originalFileName, source, ct);
            if (!processed.IsSuccess)
            {
                return Result<FileRecordDto>.Failure(processed.Error!, processed.StatusCode ?? 400);
            }

            processedContent = processed.Value!.Content;
            uploadContent = processedContent;
            storageFileName = processed.Value.StorageFileName;
            storedContentType = processed.Value.ContentType;
        }
        else if (_imageSanitizer.CanSanitize(originalFileName))
        {
            // Task 23: every other PNG/JPEG/WebP (check-in photos, screenshots, logos, attachments)
            // is re-encoded in the same format, which drops EXIF/GPS and any hidden trailing bytes.
            var sanitized = await _imageSanitizer.SanitizeAsync(originalFileName, source, ct);
            if (!sanitized.IsSuccess)
            {
                return Result<FileRecordDto>.Failure(sanitized.Error!, sanitized.StatusCode ?? 400);
            }

            processedContent = sanitized.Value!.Content;
            uploadContent = processedContent;
            storedContentType = sanitized.Value.ContentType;
        }

        try
        {
            // Step 1: begin the reservation (validates purpose + reserves actual stored bytes).
            var beginResult = await BeginReservationAsync(
                tenantId, userId, storageFileName, storedContentType, uploadContent.Length, purpose, ct);

            if (!beginResult.IsSuccess)
            {
                return Result<FileRecordDto>.Failure(beginResult.Error!, beginResult.StatusCode ?? 400);
            }

            var reservation = beginResult.Value!;
            var safeFileName = _purposePolicy.SanitizeFileName(storageFileName);
            var storageKey = _purposePolicy.GenerateStorageKey(
                tenantId, reservation.Id, purpose, safeFileName);

            // Step 2: buffer the content once so we can both hash it and upload it
            // without requiring the caller's stream to be re-readable.
            using var buffer = new MemoryStream();
            uploadContent.Position = 0;
            await uploadContent.CopyToAsync(buffer, ct);
            buffer.Position = 0;

            // SEC-13 (2026-10-12): verify the actual bytes against the extension's magic number,
            // not just the caller-supplied Content-Type/extension (ValidateUpload above). Ambiguous
            // extensions are left alone by ValidateSignature itself - see its doc comment.
            var signatureValidation = _purposePolicy.ValidateSignature(storageFileName, buffer);
            if (!signatureValidation.IsSuccess)
            {
                return Result<FileRecordDto>.Failure(
                    signatureValidation.Error!, signatureValidation.StatusCode ?? 400);
            }
            var detectedContentType = UploadPurposePolicy.DetectContentType(storageFileName, buffer);

            string checksum;
            using (var sha256 = SHA256.Create())
            {
                var hashBytes = await sha256.ComputeHashAsync(buffer, ct);
                checksum = Convert.ToHexString(hashBytes).ToLowerInvariant();
            }
            buffer.Position = 0;

            // Step 3: upload to R2. Any failure releases the reservation and
            // returns without ever creating a file_records row.
            try
            {
                await _objectStorage.PutObjectAsync(storageKey, buffer, storedContentType, ct);
            }
            catch (ObjectStorageException ex)
            {
                _logger.LogError(
                    ex,
                    "R2 upload failed for tenant {TenantId}, reservation {ReservationId}.",
                    tenantId,
                    reservation.Id);

                await CancelReservationAsync(tenantId, reservation.Id, "object_storage_upload_failed", ct);
                return Result<FileRecordDto>.Failure("file_upload_failed", 502);
            }

            // Step 4: complete the reservation now that the object is durably in R2.
            return await CompleteUploadCoreAsync(
                tenantId,
                reservation.Id,
                purpose,
                originalFileName,
                storageFileName,
                storedContentType,
                checksum,
                ct,
                detectedContentType);
        }
        finally
        {
            if (processedContent is not null)
            {
                await processedContent.DisposeAsync();
            }
        }
    }

    public async Task<Result<FileStreamDto>> OpenReadAsync(
        Guid tenantId,
        Guid fileId,
        CancellationToken ct = default)
    {
        var record = await _fileRecords.GetByIdAsync(tenantId, fileId, ct);
        if (record is null)
        {
            return Result<FileStreamDto>.NotFound("File not found.");
        }

        return await OpenReadAsync(tenantId, new FileRecordDto(
            record.Id,
            record.TenantId,
            record.StorageKey,
            record.OriginalFileName,
            record.SafeFileName,
            record.ContentType,
            record.FileSizeBytes,
            record.ChecksumSha256,
            record.Status,
            record.CreatedAt,
            record.UploadedByUserId,
            record.DeletedAt), ct);
    }

    public async Task<Result<FileStreamDto>> OpenReadAsync(
        Guid tenantId,
        FileRecordDto fileRecord,
        CancellationToken ct = default)
    {
        if (fileRecord.TenantId != tenantId || fileRecord.DeletedAt is not null)
        {
            return Result<FileStreamDto>.NotFound("File not found.");
        }

        // SEC-13 (2026-10-12): future-proofing only, not a behavior change today - no scan pipeline
        // exists yet, so nothing currently sets FileRecordStatus.Quarantined. Once a real scanner is
        // wired in (see NullMalwareScanner's doc comment), this is the one place every read path
        // (GetTaskFileQueryHandler, GetFileQueryHandler, etc.) already funnels through that will
        // start blocking quarantined content without any further plumbing changes.
        if (fileRecord.Status == FileRecordStatus.Quarantined)
        {
            return Result<FileStreamDto>.NotFound("File not found.");
        }

        try
        {
            var stream = await _objectStorage.GetObjectAsync(fileRecord.StorageKey, ct);
            return Result<FileStreamDto>.Success(new FileStreamDto(stream, fileRecord.ContentType));
        }
        catch (ObjectStorageException ex)
        {
            _logger.LogError(
                ex,
                "R2 read failed for tenant {TenantId}, file {FileId}.",
                tenantId,
                fileRecord.Id);
            return Result<FileStreamDto>.Failure("file_read_failed", 502);
        }
    }

    public async Task<Result<FileRecordDto>> GetRecordAsync(
        Guid tenantId, Guid fileRecordId, CancellationToken ct = default)
    {
        var record = await _fileRecords.GetByIdAsync(tenantId, fileRecordId, ct);
        if (record is null)
        {
            return Result<FileRecordDto>.NotFound("File not found.");
        }

        return Result<FileRecordDto>.Success(new FileRecordDto(
            record.Id,
            record.TenantId,
            record.StorageKey,
            record.OriginalFileName,
            record.SafeFileName,
            record.ContentType,
            record.FileSizeBytes,
            record.ChecksumSha256,
            record.Status,
            record.CreatedAt,
            record.UploadedByUserId,
            record.DeletedAt));
    }

    public async Task<Result> DeleteAsync(Guid tenantId, Guid userId, Guid fileRecordId, CancellationToken ct = default)
    {
        var record = await _fileRecords.GetByIdAsync(tenantId, fileRecordId, ct);
        if (record is null)
            return Result.Failure("file_record_not_found", 404);

        if (record.DeletedAt is not null)
            return Result.Success();

        var now = _clock.UtcNow;

        try
        {
            await _objectStorage.DeleteObjectAsync(record.StorageKey, ct);
            record.StorageDeletedAt = now;
        }
        catch (ObjectStorageException ex)
        {
            _logger.LogError(
                ex, "Failed to delete R2 object for tenant {TenantId}, file {FileId}. Row is still marked deleted.",
                tenantId, fileRecordId);
        }

        record.DeletedAt = now;
        record.UpdatedAt = now;

        await _unitOfWork.SaveChangesAsync(ct);
        await _quota.ReleaseUsedStorageAsync(tenantId, record.FileSizeBytes, ct);

        return Result.Success();
    }
}
