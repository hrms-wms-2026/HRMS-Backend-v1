using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.InfrastructureModule.CountryDefaults;
using ONEVO.Application.Features.OrgStructure.Mappers;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using LegalEntityEntity = ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.OrgStructure.Services;

public sealed class LegalEntityDefaultsSeeder : ILegalEntityDefaultsSeeder
{
    public static readonly int[] DefaultWorkingDays = [1, 2, 3, 4, 5];
    public static readonly TimeOnly DefaultWorkStart = new(9, 0);
    public static readonly TimeOnly DefaultWorkEnd = new(18, 0);
    public const int DefaultBreakMinutes = 60;
    public const string DefaultClockInPolicyName = "Standard office policy";

    private readonly IClockInPolicyRepository _clockInPolicies;
    private readonly IDateTimeProvider _clock;

    public LegalEntityDefaultsSeeder(IClockInPolicyRepository clockInPolicies, IDateTimeProvider clock)
    {
        _clockInPolicies = clockInPolicies;
        _clock = clock;
    }

    public IReadOnlyList<string> ApplyOfficeDefaults(LegalEntityEntity legalEntity, string? requestedTimezone = null)
    {
        var filled = new List<string>();

        if (!HasWorkingDays(legalEntity.StandardWorkingDays))
        {
            legalEntity.StandardWorkingDays = LegalEntityMapper.SerializeStandardWorkingDays(DefaultWorkingDays);
            filled.Add(nameof(LegalEntityEntity.StandardWorkingDays));
        }

        // Start and end are both set or both null, so they are only filled together.
        if (legalEntity.WorkStartTime is null && legalEntity.WorkEndTime is null)
        {
            legalEntity.WorkStartTime = DefaultWorkStart;
            legalEntity.WorkEndTime = DefaultWorkEnd;
            filled.Add(nameof(LegalEntityEntity.WorkStartTime));
            filled.Add(nameof(LegalEntityEntity.WorkEndTime));
        }

        if (legalEntity.BreakDurationMinutes is null)
        {
            legalEntity.BreakDurationMinutes = DefaultBreakMinutes;
            filled.Add(nameof(LegalEntityEntity.BreakDurationMinutes));
        }

        if (string.IsNullOrWhiteSpace(legalEntity.Timezone))
        {
            var timezone = string.IsNullOrWhiteSpace(requestedTimezone)
                ? CountryDefaultsCatalog.SingleTimezoneFor(legalEntity.CountryCode)
                : requestedTimezone.Trim();
            if (timezone is not null)
            {
                legalEntity.Timezone = timezone;
                filled.Add(nameof(LegalEntityEntity.Timezone));
            }
        }

        return filled;
    }

    public async Task<bool> NeedsDefaultClockInPolicyAsync(LegalEntityEntity legalEntity, CancellationToken ct = default)
    {
        var existing = await _clockInPolicies.ListByLegalEntityAsync(
            legalEntity.TenantId, legalEntity.Id, includeInactive: false, ct);
        return !existing.Any(p => p.IsActive && p.ScopeType == ClockInPolicy.ScopeFullCompany);
    }

    public async Task<bool> AddDefaultClockInPolicyAsync(
        LegalEntityEntity legalEntity, Guid? createdById, CancellationToken ct = default)
    {
        if (!await NeedsDefaultClockInPolicyAsync(legalEntity, ct))
            return false;

        var now = _clock.UtcNow;
        await _clockInPolicies.AddAsync(new ClockInPolicy
        {
            Id = SequentialGuid.NewId(),
            TenantId = legalEntity.TenantId,
            LegalEntityId = legalEntity.Id,
            Name = DefaultClockInPolicyName,
            ScopeType = ClockInPolicy.ScopeFullCompany,
            EffectiveFrom = DateOnly.FromDateTime(legalEntity.CreatedAt.UtcDateTime),
            EffectiveTo = null,
            CorrectionRequiresApproval = true,
            NotificationRecipientResolver = ClockInPolicy.NotificationManagementCoverageOwner,
            IsActive = true,
            CreatedById = createdById,
            CreatedAt = now,
            UpdatedAt = now,
        }, ct);
        return true;
    }

    private static bool HasWorkingDays(string? standardWorkingDays)
    {
        if (string.IsNullOrWhiteSpace(standardWorkingDays))
            return false;
        try
        {
            return LegalEntityMapper.ParseStandardWorkingDays(standardWorkingDays).Count > 0;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
