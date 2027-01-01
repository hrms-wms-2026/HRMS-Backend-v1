using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>A saved column mapping for rosters that arrive with the same headers.</summary>
public class BulkOnboardingMappingTemplate : BaseEntity
{
    public Guid LegalEntityId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Normalized header text to field key; null means ignore. Keyed by header so column order may change.</summary>
    public string MappingJson { get; set; } = "{}";
    public string? OptionsJson { get; set; }
}
