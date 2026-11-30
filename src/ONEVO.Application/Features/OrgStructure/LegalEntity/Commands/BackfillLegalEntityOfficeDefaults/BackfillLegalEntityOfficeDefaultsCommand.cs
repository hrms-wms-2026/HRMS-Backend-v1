using MediatR;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.OrgStructure.Commands.BackfillLegalEntityOfficeDefaults;

/// <summary>One-off platform maintenance (MTG-03): fills the empty office defaults of every existing
/// active legal entity and adds the default full-company clock-in policy where one is missing.
/// <paramref name="Apply"/> = false (the default) only reports what would change. Idempotent: a second
/// apply finds nothing to do.</summary>
public sealed record BackfillLegalEntityOfficeDefaultsCommand(bool Apply = false)
    : IRequest<Result<BackfillLegalEntityOfficeDefaultsReport>>;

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
