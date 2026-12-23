using System.Text.Json;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Access;
using ONEVO.Application.Features.Monitoring.Screenshots.DTOs.Responses;
using ONEVO.Application.Features.Monitoring.Screenshots.RepositoryInterfaces;
using ONEVO.Application.Features.Storage.File.ServiceInterfaces;
using ONEVO.Domain.Errors;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Monitoring.Screenshots.Queries.GetScreenshotUrl;

public class GetScreenshotUrlQueryHandler
    : IRequestHandler<GetScreenshotUrlQuery, Result<ScreenshotUrlDto>>
{
    private static readonly TimeSpan UrlExpiry = TimeSpan.FromMinutes(15);

    private readonly IEvidenceAssetRepository _assets;
    private readonly IFileStorageService _fileStorage;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditLogRepository _auditLogs;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDateTimeProvider _clock;
    private readonly IEmployeeViewAccess _viewAccess;
    private readonly IEmployeeRepository _employees;

    public GetScreenshotUrlQueryHandler(
        IEvidenceAssetRepository assets,
        IFileStorageService fileStorage,
        ITenantContext tenantContext,
        ICurrentUser currentUser,
        IAuditLogRepository auditLogs,
        IUnitOfWork unitOfWork,
        IDateTimeProvider clock,
        IEmployeeViewAccess viewAccess,
        IEmployeeRepository employees)
    {
        _assets = assets;
        _fileStorage = fileStorage;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _auditLogs = auditLogs;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _viewAccess = viewAccess;
        _employees = employees;
    }

    public async Task<Result<ScreenshotUrlDto>> Handle(
        GetScreenshotUrlQuery request,
        CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var asset = await _assets.GetByIdAsync(tenantId, request.EvidenceAssetId, cancellationToken);
        if (asset is null)
            return Result<ScreenshotUrlDto>.Failure(MonitoringErrors.EvidenceAssetNotFound, 404);

        // Same answer as a missing asset: a caller who cannot view the employee learns nothing.
        if (!await CanViewOwnerAsync(tenantId, asset.EmployeeId, cancellationToken))
            return Result<ScreenshotUrlDto>.Failure(MonitoringErrors.EvidenceAssetNotFound, 404);

        var urlResult = await _fileStorage.GetSignedUrlAsync(tenantId, asset.FileRecordId, UrlExpiry, cancellationToken);
        if (!urlResult.IsSuccess)
            return Result<ScreenshotUrlDto>.Failure(urlResult.Error!, urlResult.StatusCode ?? 404);

        await _auditLogs.AddAsync(new AuditLog
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            UserId = _currentUser.UserId,
            Action = "monitoring.screenshot_viewed",
            ResourceType = "MonitoringEvidenceAsset",
            ResourceId = asset.Id,
            NewValuesJson = JsonSerializer.Serialize(new { employeeId = asset.EmployeeId, evidenceType = asset.EvidenceType }),
            CreatedAt = _clock.UtcNow
        }, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<ScreenshotUrlDto>.Success(new ScreenshotUrlDto(urlResult.Value!, _clock.UtcNow.Add(UrlExpiry)));
    }

    /// <summary>
    /// Older tray uploads stored the user id as EmployeeId when no employee row existed yet (see
    /// IEvidenceAssetRepository.ListForOwnersInRangeAsync), so fall back to that user's employee.
    /// </summary>
    private async Task<bool> CanViewOwnerAsync(Guid tenantId, Guid ownerId, CancellationToken ct)
    {
        if (await _viewAccess.CanViewAsync(ownerId, ct))
            return true;

        var byUser = await _employees.GetByUserIdAsync(tenantId, ownerId, ct);
        return byUser is not null && byUser.Id != ownerId && await _viewAccess.CanViewAsync(byUser.Id, ct);
    }
}
