using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Common.ServiceInterfaces;

/// <summary>Office defaults for a legal entity (DEC-136): Mon-Fri, 09:00-18:00, 60 minute break, a
/// timezone, and one full-company clock-in policy. Only empty values are filled; anything the tenant
/// already set is left alone. Neither method saves, so callers keep their own single commit.</summary>
public interface ILegalEntityDefaultsSeeder
{
    /// <summary>Fills the empty office fields on <paramref name="legalEntity"/> in memory. The timezone
    /// comes from <paramref name="requestedTimezone"/> (the admin wizard), else from the country when it
    /// has a single zone, else stays empty for the setup checklist. Returns the names of the fields filled.</summary>
    IReadOnlyList<string> ApplyOfficeDefaults(LegalEntity legalEntity, string? requestedTimezone = null);

    /// <summary>True when the legal entity has no active full-company clock-in policy yet.</summary>
    Task<bool> NeedsDefaultClockInPolicyAsync(LegalEntity legalEntity, CancellationToken ct = default);

    /// <summary>Adds (without saving) the default full-company clock-in policy unless the legal entity
    /// already has an active full-company policy. Returns true when one was added.</summary>
    Task<bool> AddDefaultClockInPolicyAsync(LegalEntity legalEntity, Guid? createdById, CancellationToken ct = default);
}
