using ONEVO.Application.Features.CoreHr.OnboardingDrafts.DTOs.Responses;

namespace ONEVO.Application.Features.CoreHr.OnboardingDrafts.RepositoryInterfaces;

public interface IOnboardingDraftRepository
{
    Task<ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft?> GetTrackedAsync(
        Guid tenantId, Guid id, CancellationToken ct = default);

    Task<OnboardingDraftResponse?> GetResponseByIdAsync(
        Guid tenantId, Guid id, CancellationToken ct = default);

    Task<(IReadOnlyList<OnboardingDraftResponse> Items, int TotalCount)> ListAsync(
        Guid tenantId, Guid? startedById, int page, int pageSize, CancellationToken ct = default);

    /// <summary>List view with resolved position/department/started-by names for display.</summary>
    Task<(IReadOnlyList<DraftListItemResponse> Items, int TotalCount)> ListWithNamesAsync(
        Guid tenantId, Guid? startedById, int page, int pageSize, CancellationToken ct = default, bool openOnly = false);

    Task AddAsync(ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft draft, CancellationToken ct = default);

    /// <summary>
    /// Sets the tracked entity's original xmin value to the caller-supplied expected version
    /// before SaveChangesAsync, so EF Core's optimistic concurrency check runs against it
    /// rather than whatever was last read - required for a correct If-Match/409 semantics
    /// when the entity was loaded fresh rather than carried across requests in memory.
    /// </summary>
    void SetExpectedVersion(ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft draft, string expectedVersion);

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// The open draft (not cancelled or finalized) this user started for this work email in this legal entity at
    /// or after <paramref name="createdSince"/>, excluding <paramref name="excludeIds"/>; null when there is none.
    /// Bulk onboarding uses it to link a draft an interrupted pass already created instead of creating it again.
    /// </summary>
    Task<Guid?> FindOpenDraftIdAsync(
        Guid tenantId, Guid legalEntityId, Guid startedById, string workEmail, DateTimeOffset createdSince,
        IReadOnlyCollection<Guid> excludeIds, CancellationToken ct = default);
}
