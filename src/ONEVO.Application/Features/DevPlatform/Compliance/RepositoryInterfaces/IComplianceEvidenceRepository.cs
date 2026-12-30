using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;

/// <param name="Search">Part of the company name, the person's name or e-mail; or a whole user id.</param>
public sealed record LegalAcceptanceFilter(
    Guid? TenantId = null,
    string? DocumentType = null,
    string? DocumentVersion = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

/// <param name="Search">
/// Part of the company name, the employee's name, number or e-mail; or a whole employee id.
/// </param>
public sealed record MonitoringConsentFilter(
    Guid? TenantId = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);

/// <summary>
/// Reads evidence rows of every tenant for the platform admin. Read only: the rows are written by the sign-in and
/// tray flows and are never changed here.
/// </summary>
public interface IComplianceEvidenceRepository
{
    Task<(IReadOnlyList<LegalAcceptanceEvidence> Items, int Total)> ListLegalAcceptancesAsync(
        LegalAcceptanceFilter filter, int page, int pageSize, CancellationToken ct = default);

    Task<(IReadOnlyList<MonitoringConsentEvidence> Items, int Total)> ListMonitoringConsentsAsync(
        MonitoringConsentFilter filter, int page, int pageSize, CancellationToken ct = default);
}
