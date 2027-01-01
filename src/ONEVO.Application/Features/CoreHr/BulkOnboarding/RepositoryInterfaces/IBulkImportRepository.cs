using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.CoreHr.Entities;
using OnboardingDraftEntity = ONEVO.Domain.Features.CoreHr.Entities.OnboardingDraft;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;

/// <param name="Tab">all, in_progress, needs_attention, completed or archived.</param>
public sealed record BulkImportRunFilter(
    Guid LegalEntityId, string Tab, string? Search, string? Status, Guid? CreatedById,
    DateOnly? CreatedFrom, DateOnly? CreatedTo, int Page, int PageSize);

public sealed record BulkImportRunListItem(
    Guid Id, int? RunNumber, string FileName, string CreatedByName, DateTimeOffset CreatedAt, int TotalRecords,
    int OnboardedCount, int UnresolvedCount, string Status, string CurrentStep, DateTimeOffset LastActivityAt,
    DateTimeOffset? ArchivedAt, string? ArchivedByName);

public sealed record BulkImportTabCounts(int All, int InProgress, int NeedsAttention, int Completed, int Archived);

/// <summary>A run that still has people waiting for a seat or an approval that was decided outside the import.</summary>
public sealed record BulkImportWorkItem(Guid TenantId, Guid BatchId);

/// <summary>Everything the bulk import reads and writes. Reads of a run's own data are tracked: the caller changes the
/// entities and calls <see cref="SaveChangesAsync"/>, which turns a concurrent change into ConcurrencyConflictException.</summary>
public interface IBulkImportRepository
{
    void Add<T>(T entity) where T : BaseEntity;
    void Remove<T>(T entity) where T : BaseEntity;
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    Task<BulkOnboardingBatch?> GetRunAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    Task<(IReadOnlyList<BulkImportRunListItem> Items, int Total, BulkImportTabCounts Counts)> ListRunsAsync(
        Guid tenantId, BulkImportRunFilter filter, CancellationToken ct = default);
    Task<int> NextRunNumberAsync(Guid tenantId, CancellationToken ct = default);

    Task<List<BulkOnboardingRevision>> ListRevisionsAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    Task<List<BulkOnboardingBatchRow>> ListRecordsAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    /// <summary>For every person, the row of the newest revision that contains them.</summary>
    Task<List<BulkOnboardingRevisionRow>> ListLatestRowsAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    Task<List<BulkOnboardingRevisionRow>> ListRevisionRowsAsync(Guid tenantId, Guid revisionId, CancellationToken ct = default);
    Task<List<BulkOnboardingOrgProposal>> ListProposalsAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    Task<List<BulkOnboardingFieldDecision>> ListLiveDecisionsAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    /// <summary>Remembers a person's onboarding draft at once, whatever else is still unsaved.</summary>
    Task LinkDraftAsync(Guid tenantId, Guid recordId, Guid draftId, CancellationToken ct = default);
    /// <summary>Before people a file added are taken out again: drops their field decisions and keeps the history
    /// entries, without the person.</summary>
    Task ForgetRecordsAsync(Guid tenantId, IReadOnlyCollection<Guid> recordIds, CancellationToken ct = default);
    Task<IReadOnlyList<BulkOnboardingEvent>> ListEventsAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, string>> GetUserNamesAsync(Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    Task<BulkOnboardingPlan?> GetPlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default);
    Task<BulkOnboardingJob?> GetJobByPlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default);
    Task<BulkOnboardingJob?> GetLatestJobAsync(Guid tenantId, Guid runId, CancellationToken ct = default);
    Task<BulkOnboardingJob?> GetJobAsync(Guid tenantId, Guid jobId, CancellationToken ct = default);
    Task<List<BulkOnboardingAction>> ListActionsAsync(Guid tenantId, Guid jobId, CancellationToken ct = default);

    Task<List<BulkOnboardingMappingTemplate>> ListTemplatesAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct = default);

    /// <summary>The live organization, people and options an import is checked against. Staged organization changes are
    /// laid over it. Profiles (address, bank, emergency contact) are read only for <paramref name="profileEmails"/>
    /// and <paramref name="profileEmployeeIds"/>.</summary>
    Task<BulkImportReferenceData> LoadReferenceDataAsync(
        Guid tenantId, Guid legalEntityId, Guid runId, IReadOnlyCollection<BulkOnboardingOrgProposal> proposals,
        IReadOnlyCollection<string> profileEmails, IReadOnlyCollection<string> profileNumbers,
        IReadOnlyCollection<Guid> profileEmployeeIds, CancellationToken ct = default);
    Task<bool> LegalEntityExistsAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct = default);

    Task<Dictionary<Guid, OnboardingDraftEntity>> GetDraftsAsync(Guid tenantId, IReadOnlyCollection<Guid> draftIds, CancellationToken ct = default);
    Task<Dictionary<Guid, string>> GetEmployeeEmailsAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default);
    Task<Guid?> FindEmployeeIdByEmailAsync(Guid tenantId, Guid legalEntityId, string email, CancellationToken ct = default);

    // For the background worker, which looks across tenants before it switches to one.
    Task<BulkOnboardingJob?> FindNextJobAsync(DateTimeOffset now, CancellationToken ct = default);
    Task<IReadOnlyList<BulkImportWorkItem>> FindDecidedWaitingRunsAsync(CancellationToken ct = default);
}
