using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Legal.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Legal.Services;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.TrayActivation.DTOs.Responses;
using ONEVO.Application.Features.Monitoring.TrayActivation.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Domain.Features.Monitoring.TrayActivation.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Monitoring.TrayActivation.Commands.RefreshTrayToken;

public class RefreshTrayTokenCommandHandler
    : IRequestHandler<RefreshTrayTokenCommand, Result<TrayAuthResponseDto>>
{
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(90);
    private static readonly TimeSpan LegalChallengeLifetime = TimeSpan.FromMinutes(10);

    // If the rotation response is lost (timeout, dropped connection) the tray agent still holds
    // the old refresh token and retries with it. Accept that retry for a short window, as long as
    // the replacement was never used, instead of permanently logging the device out.
    internal static readonly TimeSpan RotationRetryGrace = TimeSpan.FromMinutes(10);
    private const int AccessTokenExpiresInSeconds = 3600;
    private const int RefreshTokenExpiresInSeconds = 7_776_000;
    private const string LegalChallengeOrigin = "tray";

    private readonly ITrayActivationRepository _repository;
    private readonly IUserRepository _userRepository;
    private readonly ITenantRepository _tenantRepository;
    private readonly ITenantContextSwitcher _tenantSwitcher;
    private readonly ITrayTokenService _tokenService;
    private readonly IDateTimeProvider _clock;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILegalAcceptanceChecker _legalChecker;
    private readonly ILegalLoginChallengeRepository _legalChallenges;

    public RefreshTrayTokenCommandHandler(
        ITrayActivationRepository repository,
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        ITenantContextSwitcher tenantSwitcher,
        ITrayTokenService tokenService,
        IDateTimeProvider clock,
        IUnitOfWork unitOfWork,
        ILegalAcceptanceChecker legalChecker,
        ILegalLoginChallengeRepository legalChallenges)
    {
        _repository = repository;
        _userRepository = userRepository;
        _tenantRepository = tenantRepository;
        _tenantSwitcher = tenantSwitcher;
        _tokenService = tokenService;
        _clock = clock;
        _unitOfWork = unitOfWork;
        _legalChecker = legalChecker;
        _legalChallenges = legalChallenges;
    }

    public async Task<Result<TrayAuthResponseDto>> Handle(
        RefreshTrayTokenCommand request,
        CancellationToken cancellationToken)
    {
        var tokenHash = _tokenService.HashToken(request.RefreshToken);
        var existingToken = await _repository.FindActiveRefreshTokenAsync(tokenHash, cancellationToken);
        var isRotationRetry = false;

        if (existingToken is null)
        {
            existingToken = await _repository.FindUnconsumedRotatedRefreshTokenAsync(
                tokenHash, _clock.UtcNow - RotationRetryGrace, cancellationToken);
            if (existingToken is null)
                return Result<TrayAuthResponseDto>.Failure("Invalid or expired refresh token.", 401);

            isRotationRetry = true;
        }

        var device = await _repository.FindActiveDeviceAsync(
            existingToken.DeviceRegistrationId, existingToken.TenantId, cancellationToken);

        if (device is null)
            return Result<TrayAuthResponseDto>.Failure("Device is no longer active.", 401);

        if (device.DeviceFingerprint != request.DeviceFingerprint)
        {
            // Fingerprint mismatch — possible token theft; revoke all tokens for this device
            await _repository.RevokeAllRefreshTokensForDeviceAsync(
                device.Id, "fingerprint_mismatch", cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return Result<TrayAuthResponseDto>.Failure("Device fingerprint mismatch.", 401);
        }

        var now = _clock.UtcNow;

        if (isRotationRetry)
        {
            // The replacement issued last time never reached the client — revoke it so only the
            // token issued below stays live. The presented token is already revoked as "rotated".
            await _repository.RevokeAllRefreshTokensForDeviceAsync(device.Id, "rotation_retry", cancellationToken);
        }
        else
        {
            // Rotate: revoke old, issue new
            await _repository.RevokeRefreshTokenAsync(existingToken, TrayDeviceRefreshToken.RotatedReason, cancellationToken);
        }

        var newRawToken = _tokenService.GenerateRawRefreshToken();
        var newTokenHash = _tokenService.HashToken(newRawToken);

        var newRefreshToken = new TrayDeviceRefreshToken
        {
            Id = SequentialGuid.NewId(),
            TenantId = existingToken.TenantId,
            UserId = existingToken.UserId,
            DeviceRegistrationId = existingToken.DeviceRegistrationId,
            TokenHash = newTokenHash,
            ExpiresAt = now.Add(RefreshTokenLifetime),
            IsRevoked = false,
            CreatedAt = now
        };

        await _repository.AddRefreshTokenAsync(newRefreshToken, cancellationToken);
        await _repository.UpdateDeviceLastSeenAsync(device.Id, now, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var accessToken = _tokenService.GenerateAccessToken(
            device.Id, existingToken.UserId, existingToken.TenantId, device.LegalEntityId);

        var identity = await ResolveEmployeeIdentityAsync(
            existingToken.UserId, existingToken.TenantId, device.LegalEntityId, cancellationToken);
        var legalCheck = await _legalChecker.CheckAsync(existingToken.TenantId, existingToken.UserId, cancellationToken);
        var isLegalAcceptancePending = legalCheck.Status == LegalAcceptanceStatus.Pending;
        string? legalChallenge = null;
        string? legalCsrfToken = null;
        if (isLegalAcceptancePending)
        {
            (legalChallenge, legalCsrfToken) = await _legalChallenges.CreateAsync(
                existingToken.TenantId, existingToken.UserId, LegalChallengeOrigin, LegalChallengeLifetime, cancellationToken);
        }

        return Result<TrayAuthResponseDto>.Success(new TrayAuthResponseDto(
            accessToken,
            AccessTokenExpiresInSeconds,
            newRawToken,
            RefreshTokenExpiresInSeconds,
            identity.Name,
            identity.Email,
            identity.Number,
            identity.Status,
            identity.TenantSlug,
            identity.DepartmentName,
            identity.WorkModeLabel,
            identity.OfficeName,
            identity.OrganizationName,
            RequiresLegalAcceptance: isLegalAcceptancePending,
            PendingLegalDocuments: legalCheck.PendingDocuments,
            LegalChallenge: legalChallenge,
            LegalCsrfToken: legalCsrfToken));
    }

    /// <summary>
    /// Display-only identity for the tray UI. Prefers the HR Employee profile (name, email,
    /// employee number); falls back to the auth User's name/email if no Employee row is linked
    /// yet, so a token refresh never fails just because HR onboarding hasn't finished.
    /// Refresh runs anonymously at the base host (System tenant-context mode), so before reading
    /// employees/users — both RLS-protected to 'admin' or matching 'tenant' mode only — the
    /// context must switch into the now-resolved tenant. If the tenant row itself is gone, the
    /// identity fields simply stay null; the refresh token has already rotated, so this must not
    /// fail the whole refresh.
    /// </summary>
    private sealed record EmployeeIdentity(
        string? Name,
        string? Email,
        string? Number,
        string Status,
        string? TenantSlug = null,
        string? DepartmentName = null,
        string? WorkModeLabel = null,
        string? OfficeName = null,
        string? OrganizationName = null);

    private async Task<EmployeeIdentity> ResolveEmployeeIdentityAsync(
        Guid userId, Guid tenantId, Guid? legalEntityId, CancellationToken ct)
    {
        var tenant = await _tenantRepository.GetByIdAsync(tenantId, ct);
        if (tenant is null)
            return new EmployeeIdentity(null, null, null, "profile_unavailable");

        await _tenantSwitcher.SwitchToTenantAsync(
            new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null), ct);

        var profile = await _repository.FindEmployeeProfileAsync(userId, tenantId, legalEntityId, ct);
        if (profile is not null)
            return new EmployeeIdentity(
                FullNameOrNull(profile.FirstName, profile.LastName),
                profile.Email,
                profile.EmployeeNumber,
                "resolved",
                tenant.Slug,
                profile.DepartmentName,
                profile.WorkModeLabel,
                profile.OfficeName,
                profile.OrganizationName ?? tenant.Name);

        var user = await _userRepository.GetByIdAsync(userId, ct);
        if (user is not null)
            return new EmployeeIdentity(
                FullNameOrNull(user.FirstName, user.LastName),
                user.Email,
                null,
                legalEntityId.HasValue ? "profile_unavailable" : "company_context_required",
                tenant.Slug,
                OrganizationName: tenant.Name);

        return new EmployeeIdentity(
            null, null, null,
            legalEntityId.HasValue ? "profile_unavailable" : "company_context_required",
            tenant.Slug,
            OrganizationName: tenant.Name);
    }

    private static string? FullNameOrNull(string first, string last)
    {
        var name = $"{first} {last}".Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }
}
