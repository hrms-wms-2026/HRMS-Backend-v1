using System.Text.Json;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using LegalEntityEntity = ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity;

namespace ONEVO.Application.Features.OrgStructure.Commands.BackfillLegalEntityOfficeDefaults;

public sealed class BackfillLegalEntityOfficeDefaultsCommandHandler
    : IRequestHandler<BackfillLegalEntityOfficeDefaultsCommand, Result<BackfillLegalEntityOfficeDefaultsReport>>
{
    private readonly ILegalEntityRepository _legalEntities;
    private readonly ITenantRepository _tenants;
    private readonly ILegalEntityDefaultsSeeder _defaults;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IWritableTenantContext _tenantContext;
    private readonly IDateTimeProvider _clock;

    public BackfillLegalEntityOfficeDefaultsCommandHandler(
        ILegalEntityRepository legalEntities,
        ITenantRepository tenants,
        ILegalEntityDefaultsSeeder defaults,
        IUnitOfWork unitOfWork,
        IWritableTenantContext tenantContext,
        IDateTimeProvider clock)
    {
        _legalEntities = legalEntities;
        _tenants = tenants;
        _defaults = defaults;
        _unitOfWork = unitOfWork;
        _tenantContext = tenantContext;
        _clock = clock;
    }

    public async Task<Result<BackfillLegalEntityOfficeDefaultsReport>> Handle(
        BackfillLegalEntityOfficeDefaultsCommand request, CancellationToken ct)
    {
        // Cross-tenant platform job: reads and writes RLS-protected rows of every tenant.
        _tenantContext.SetAdminMode();

        var legalEntities = await _legalEntities.ListAllActiveTrackedAsync(ct);
        var items = new List<BackfillLegalEntityOfficeDefaultsItem>();

        foreach (var tenantGroup in legalEntities.GroupBy(le => le.TenantId))
        {
            var tenantTimezone = await ReadTenantDefaultTimezoneAsync(tenantGroup.Key, ct);
            var tenantChanged = false;

            foreach (var legalEntity in tenantGroup)
            {
                // Only the primary legal entity was created by the admin wizard, so only it takes the
                // tenant's wizard timezone; other companies fall back to their own country.
                var requestedTimezone = legalEntity.IsPrimary ? tenantTimezone : null;
                var target = request.Apply ? legalEntity : Copy(legalEntity);
                var filled = _defaults.ApplyOfficeDefaults(target, requestedTimezone);

                var policyAdded = request.Apply
                    ? await _defaults.AddDefaultClockInPolicyAsync(legalEntity, createdById: null, ct)
                    : await _defaults.NeedsDefaultClockInPolicyAsync(legalEntity, ct);

                if (filled.Count == 0 && !policyAdded)
                    continue;

                if (filled.Count > 0 && request.Apply)
                    legalEntity.UpdatedAt = _clock.UtcNow;

                tenantChanged = true;
                items.Add(new BackfillLegalEntityOfficeDefaultsItem(
                    legalEntity.TenantId,
                    legalEntity.Id,
                    legalEntity.Name,
                    filled,
                    policyAdded,
                    TimezoneStillMissing: string.IsNullOrWhiteSpace(target.Timezone)));
            }

            // One save per tenant: a single cross-tenant SaveChanges fails the RLS WITH CHECK.
            if (request.Apply && tenantChanged)
                await _unitOfWork.SaveChangesAsync(ct);
        }

        return Result<BackfillLegalEntityOfficeDefaultsReport>.Success(new BackfillLegalEntityOfficeDefaultsReport(
            Applied: request.Apply,
            LegalEntitiesScanned: legalEntities.Count,
            LegalEntitiesChanged: items.Count,
            Items: items));
    }

    private async Task<string?> ReadTenantDefaultTimezoneAsync(Guid tenantId, CancellationToken ct)
    {
        var tenant = await _tenants.GetByIdAsync(tenantId, ct);
        if (string.IsNullOrWhiteSpace(tenant?.SettingsJson))
            return null;
        try
        {
            using var document = JsonDocument.Parse(tenant.SettingsJson);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("default_timezone", out var value)
                && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()!.Trim()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static LegalEntityEntity Copy(LegalEntityEntity source) => new()
    {
        Id = source.Id,
        TenantId = source.TenantId,
        Name = source.Name,
        CountryCode = source.CountryCode,
        IsPrimary = source.IsPrimary,
        Timezone = source.Timezone,
        StandardWorkingDays = source.StandardWorkingDays,
        WorkStartTime = source.WorkStartTime,
        WorkEndTime = source.WorkEndTime,
        BreakDurationMinutes = source.BreakDurationMinutes,
        CreatedAt = source.CreatedAt,
    };
}
