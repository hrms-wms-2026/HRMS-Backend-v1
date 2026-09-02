namespace ONEVO.Application.Features.WorkManagement.Objectives.DTOs.Responses;

public sealed record ObjectiveAssetResponse(
    Guid Id, string FileName, long SizeBytes, string ContentType, DateTimeOffset UploadedAt, string DownloadUrl);
