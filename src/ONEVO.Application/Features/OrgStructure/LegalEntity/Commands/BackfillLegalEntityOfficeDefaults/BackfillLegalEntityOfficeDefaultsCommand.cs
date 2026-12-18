using MediatR;
using ONEVO.Application.Common.Auditing;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.OrgStructure.Commands.BackfillLegalEntityOfficeDefaults;

/// <summary>One-off platform maintenance (MTG-03): fills the empty office defaults of every existing
/// active legal entity and adds the default full-company clock-in policy where one is missing.
/// <paramref name="Apply"/> = false (the default) only reports what would change. Idempotent: a second
/// apply finds nothing to do. Audited (F-07) because an apply writes to every tenant.</summary>
public sealed record BackfillLegalEntityOfficeDefaultsCommand(bool Apply = false)
    : IRequest<Result<BackfillLegalEntityOfficeDefaultsReport>>,
        IAuditedCommand<Result<BackfillLegalEntityOfficeDefaultsReport>>
{
    public AuditEntry DescribeAudit(Result<BackfillLegalEntityOfficeDefaultsReport>? response)
    {
        var report = response?.Value;
        return new AuditEntry(
            Apply ? "legal_entity_office_defaults.backfill_applied" : "legal_entity_office_defaults.backfill_previewed",
            "legal_entity_office_defaults",
            TargetId: null,
            TargetTenantId: null,
            Details: new
            {
                Apply,
                LegalEntitiesScanned = report?.LegalEntitiesScanned,
                LegalEntitiesChanged = report?.LegalEntitiesChanged,
                TenantsChanged = report?.Items.Select(i => i.TenantId).Distinct().Count(),
            });
    }
}

public sealed record BackfillLegalEntityOfficeDefaultsReport(
    bool Applied,
    int LegalEntitiesScanned,
    int LegalEntitiesChanged,
    IReadOnlyList<BackfillLegalEntityOfficeDefaultsItem> Items);

public sealed record BackfillLegalEntityOfficeDefaultsItem(
    Guid TenantId,
    Guid LegalEntityId,
    string LegalEntityName,
    IReadOnlyList<string> FieldsFilled,
    bool ClockInPolicyAdded,
    bool TimezoneStillMissing);
