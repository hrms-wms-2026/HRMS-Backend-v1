using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.OnboardingDraft.Services;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.Commands.SaveOnboardingDraft;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Services.SharedPlatform.Jobs;

namespace ONEVO.Infrastructure.Services.CoreHr.BulkOnboarding;

/// <summary>
/// Polls for batches in draft_creation_pending or finalize_pending and drives
/// IOnboardingDraftWriteService per row - same BackgroundService/PeriodicTimer shape as
/// OutboxProcessor, no MediatR (see spec §6.1 and plan Task 4 for why).
/// </summary>
public sealed class BulkOnboardingBatchProcessor : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    /// <summary>Released after each pass (no gap): any instance may take the next batch, never two at once. Each row's
    /// outcome is written as soon as its draft is saved, and a pass links a draft an earlier, interrupted pass already
    /// created for the row instead of creating it again, so a pass stopped half way (time limit or shutdown) is safe
    /// to resume.</summary>
    public static readonly JobSchedule Schedule = new(
        "bulk-onboarding", TimeSpan.FromHours(2), TimeSpan.Zero, Microsoft.Extensions.Logging.LogLevel.Debug);

    private readonly IServiceProvider _services;
    private readonly ILogger<BulkOnboardingBatchProcessor> _logger;

    public BulkOnboardingBatchProcessor(IServiceProvider services, ILogger<BulkOnboardingBatchProcessor> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            do
            {
                try
                {
                    // Two instances would otherwise both pick the oldest pending batch and create its drafts twice.
                    await _services.RunExclusiveAsync(Schedule, ct => ProcessOnceAsync(ct), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Bulk onboarding batch processing iteration failed; will retry.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // PeriodicTimer.WaitForNextTickAsync throws when the token passed to it is
            // cancelled (unlike disposing the timer itself, which returns false instead) -
            // an ordinary host shutdown must not surface as an unhandled exception here,
            // since HostOptions.BackgroundServiceExceptionBehavior = StopHost treats any
            // unhandled exception from a BackgroundService as a crash.
        }
    }

    /// <summary>Public so integration tests can drive one iteration synchronously without
    /// waiting on the poll timer - same precedent as ActivityDailySummaryJob.RunAggregationAsync.</summary>
    public async Task ProcessOnceAsync(CancellationToken ct)
    {
        await using var scope = _services.CreateAsyncScope();
        var batchRepository = scope.ServiceProvider.GetRequiredService<IBulkOnboardingBatchRepository>();

        var writableTenantContext = scope.ServiceProvider.GetRequiredService<IWritableTenantContext>();
        writableTenantContext.SetAdminMode();

        var batch = await batchRepository.GetOldestPendingAsync(BulkOnboardingBatchStatus.DraftCreationPending, ct)
            ?? await batchRepository.GetOldestPendingAsync(BulkOnboardingBatchStatus.FinalizePending, ct);
        if (batch is null)
            return;

        var tenantRepository = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
        var tenantSwitcher = scope.ServiceProvider.GetRequiredService<ITenantContextSwitcher>();
        var writeService = scope.ServiceProvider.GetRequiredService<IOnboardingDraftWriteService>();
        var clock = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        var tenant = await tenantRepository.GetByIdAsync(batch.TenantId, ct);
        if (tenant is null)
        {
            _logger.LogError("Bulk onboarding batch {BatchId} references missing tenant {TenantId}.", batch.Id, batch.TenantId);
            return;
        }
        await tenantSwitcher.SwitchToTenantAsync(new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null), ct);

        if (batch.Status == BulkOnboardingBatchStatus.DraftCreationPending)
        {
            var draftRepository = scope.ServiceProvider.GetRequiredService<IOnboardingDraftRepository>();
            await ProcessDraftCreationAsync(batch, batchRepository, draftRepository, writeService, clock, ct);
        }
        else
        {
            await ProcessFinalizeAsync(
                batch, batchRepository, scope.ServiceProvider.GetRequiredService<IOnboardingDraftRepository>(),
                scope.ServiceProvider.GetRequiredService<IEmployeeRepository>(), writeService, clock, ct);
        }
    }

    // Outcomes are written with SaveRowOutcomeAsync / SetBatchStatusAsync rather than by editing tracked rows: the
    // write service shares this scope's DbContext and may clear its change tracker (see RequestSeatIncreaseAsync),
    // which would silently drop tracked row and batch edits and leave the batch pending, to be processed again.
    private static async Task ProcessDraftCreationAsync(
        BulkOnboardingBatch batch, IBulkOnboardingBatchRepository batchRepository,
        IOnboardingDraftRepository draftRepository, IOnboardingDraftWriteService writeService,
        IDateTimeProvider clock, CancellationToken ct)
    {
        var rows = await batchRepository.ListRowsAsync(batch.TenantId, batch.Id, ct);
        var mapping = JsonSerializer.Deserialize<Dictionary<string, string?>>(batch.ColumnMappingJson ?? "{}") ?? new();
        var resolutionState = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkOnboardingResolutionStateSerializer
            .Deserialize(batch.ResolutionStateJson);
        var linkedDraftIds = rows.Where(r => r.OnboardingDraftId is not null)
            .Select(r => r.OnboardingDraftId!.Value).ToHashSet();

        foreach (var row in rows.Where(r => r.Status == BulkOnboardingBatchRowStatus.Valid))
        {
            var originalRaw = JsonSerializer.Deserialize<Dictionary<string, string>>(row.RawDataJson) ?? new();
            var raw = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkOnboardingResolutionStateSerializer
                .BuildEffectiveRawData(originalRaw, mapping, resolutionState, row.RowNumber);
            string? Get(string field)
            {
                var synthetic = $"__override_{field}";
                if (raw.TryGetValue(synthetic, out var overridden) && overridden.Length > 0)
                    return overridden;
                return mapping.TryGetValue(field, out var col) && col is not null && raw.TryGetValue(col, out var v) ? v : null;
            }

            var workEmail = Get("workEmail") ?? string.Empty;

            // A pass stopped between saving a draft and writing the row's outcome left a draft behind with no row
            // pointing at it: link that one instead of creating the employee's draft a second time.
            if (!string.IsNullOrWhiteSpace(workEmail))
            {
                var existingDraftId = await draftRepository.FindOpenDraftIdAsync(
                    batch.TenantId, batch.LegalEntityId, batch.CreatedByUserId, workEmail, batch.CreatedAt,
                    linkedDraftIds, ct);
                if (existingDraftId is { } draftId)
                {
                    linkedDraftIds.Add(draftId);
                    await batchRepository.SaveRowOutcomeAsync(
                        batch.TenantId, row.Id, BulkOnboardingBatchRowStatus.DraftCreated, draftId, null, clock.UtcNow, ct);
                    continue;
                }
            }

            var command = new SaveOnboardingDraftCommand(
                DraftId: null,
                FirstName: Get("firstName") ?? string.Empty,
                LastName: Get("lastName") ?? string.Empty,
                WorkEmail: workEmail,
                LegalEntityId: batch.LegalEntityId,
                DepartmentId: row.ResolvedDepartmentId,
                PositionId: row.ResolvedPositionId,
                EmploymentType: Get("employmentType") ?? batch.DefaultEmploymentType ?? string.Empty,
                StartDate: ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkOnboardingDateParser
                    .TryParse(Get("startDate"), out var startDate) ? startDate : default,
                EmployeeNumber: Get("employeeNumber"),
                WorkModeId: row.ResolvedWorkModeId ?? batch.DefaultWorkModeId,
                SelectedTemplateId: row.ResolvedTemplateId,
                EditedTasksJson: null,
                LastSavedStep: OnboardingWizardStep.ReviewAndSubmit,
                IfMatchVersion: null,
                ReportsToEmployeeId: row.ResolvedReportsToEmployeeId,
                ReportingManagerSetAtFinalize: row.ResolvedReportsToEmployeeId is null
                    && !string.IsNullOrWhiteSpace(Get("reportingManager")));

            var result = await writeService.SaveAsync(batch.TenantId, batch.CreatedByUserId, command, ct);
            if (result.IsSuccess)
            {
                linkedDraftIds.Add(result.Value!.Id);
                await batchRepository.SaveRowOutcomeAsync(
                    batch.TenantId, row.Id, BulkOnboardingBatchRowStatus.DraftCreated, result.Value!.Id, null, clock.UtcNow, ct);
            }
            else
            {
                await batchRepository.SaveRowOutcomeAsync(
                    batch.TenantId, row.Id, BulkOnboardingBatchRowStatus.DraftFailed, row.OnboardingDraftId, result.Error,
                    clock.UtcNow, ct);
            }
        }

        await batchRepository.SetBatchStatusAsync(
            batch.TenantId, batch.Id, BulkOnboardingBatchStatus.DraftsCreated, completedAt: null, clock.UtcNow, ct);
    }

    private static async Task ProcessFinalizeAsync(
        BulkOnboardingBatch batch, IBulkOnboardingBatchRepository batchRepository,
        IOnboardingDraftRepository draftRepository, IEmployeeRepository employeeRepository,
        IOnboardingDraftWriteService writeService, IDateTimeProvider clock, CancellationToken ct)
    {
        var selectedIds = JsonSerializer.Deserialize<List<Guid>>(batch.SelectedDraftIdsJson ?? "[]") ?? new();
        var rows = await batchRepository.ListRowsAsync(batch.TenantId, batch.Id, ct);
        var mapping = JsonSerializer.Deserialize<Dictionary<string, string?>>(batch.ColumnMappingJson ?? "{}") ?? new();
        var resolutionState = BulkOnboardingResolutionStateSerializer.Deserialize(batch.ResolutionStateJson);

        // A row already finalized (by an earlier, interrupted pass) is not finalized again.
        var pending = rows.Where(r => r.OnboardingDraftId is not null
                && selectedIds.Contains(r.OnboardingDraftId!.Value)
                && r.Status != BulkOnboardingBatchRowStatus.Finalized)
            .Select(r =>
            {
                var raw = BulkOnboardingResolutionStateSerializer.BuildEffectiveRawData(
                    JsonSerializer.Deserialize<Dictionary<string, string>>(r.RawDataJson) ?? new(),
                    mapping, resolutionState, r.RowNumber);
                return new FinalizeRow(
                    r,
                    BulkOnboardingFieldReader.Get(raw, mapping, "workEmail")?.Trim().ToLowerInvariant(),
                    r.ResolvedReportsToEmployeeId is null
                        ? BulkOnboardingFieldReader.Get(raw, mapping, "reportingManager")?.Trim().ToLowerInvariant()
                        : null);
            })
            .ToList();

        foreach (var item in OrderManagersFirst(pending))
        {
            var row = item.Row;
            string? managerNote = null;
            if (!string.IsNullOrEmpty(item.ManagerEmail))
            {
                // Named in the Reporting Manager column but not active at validation (another row of this
                // file, or still invited): their employee record exists now if they were finalized.
                var managerId = await employeeRepository.FindIdByEmailInLegalEntityAsync(
                    batch.TenantId, batch.LegalEntityId, item.ManagerEmail, ct);
                if (managerId is { } id)
                {
                    var draft = await draftRepository.GetTrackedAsync(batch.TenantId, row.OnboardingDraftId!.Value, ct);
                    if (draft is not null && draft.ReportsToEmployeeId != id)
                    {
                        draft.ReportsToEmployeeId = id;
                        draft.UpdatedAt = clock.UtcNow;
                        await draftRepository.SaveChangesAsync(ct);
                    }
                }
                else
                {
                    managerNote = $"Reporting manager '{item.ManagerEmail}' was not onboarded, so no reporting manager was set. Set it on the employee's profile.";
                }
            }

            var result = await writeService.FinalizeAsync(batch.TenantId, batch.CreatedByUserId, row.OnboardingDraftId!.Value, ct);
            string status;
            string? error = managerNote;
            if (!result.IsSuccess)
            {
                // FinalizeAsync persists WaitingForSeat on the draft then returns 409 Conflict
                // when seats are blocked - map that onto the batch row instead of finalize_failed.
                status = result.StatusCode == 409
                    && result.Error is not null
                    && result.Error.Contains("seat", StringComparison.OrdinalIgnoreCase)
                    ? BulkOnboardingBatchRowStatus.WaitingForSeat
                    : BulkOnboardingBatchRowStatus.FinalizeFailed;
                error = result.Error;
            }
            else
            {
                status = result.Value!.Status switch
                {
                    OnboardingDraftStatus.WaitingForSeat => BulkOnboardingBatchRowStatus.WaitingForSeat,
                    OnboardingDraftStatus.WaitingForPositionApproval => BulkOnboardingBatchRowStatus.WaitingForPositionApproval,
                    OnboardingDraftStatus.Finalized => BulkOnboardingBatchRowStatus.Finalized,
                    _ => BulkOnboardingBatchRowStatus.FinalizeFailed,
                };
            }

            await batchRepository.SaveRowOutcomeAsync(
                batch.TenantId, row.Id, status, row.OnboardingDraftId, error, clock.UtcNow, ct);
        }

        var now = clock.UtcNow;
        await batchRepository.SetBatchStatusAsync(
            batch.TenantId, batch.Id, BulkOnboardingBatchStatus.FinalizeCompleted, now, now, ct);
    }

    private sealed record FinalizeRow(BulkOnboardingBatchRow Row, string? WorkEmail, string? ManagerEmail);

    /// <summary>Row order, except a row whose reporting manager is another row of this pass comes after that
    /// row, so the manager's employee record exists when it is linked. Validation rejects loops; any left
    /// over keep row order.</summary>
    private static IEnumerable<FinalizeRow> OrderManagersFirst(IReadOnlyList<FinalizeRow> rows)
    {
        var byEmail = new Dictionary<string, FinalizeRow>();
        foreach (var row in rows.OrderBy(r => r.Row.RowNumber))
            if (!string.IsNullOrEmpty(row.WorkEmail))
                byEmail.TryAdd(row.WorkEmail, row);

        var emitted = new HashSet<FinalizeRow>();
        var visiting = new HashSet<FinalizeRow>();
        var ordered = new List<FinalizeRow>();

        void Visit(FinalizeRow row)
        {
            if (emitted.Contains(row) || !visiting.Add(row))
                return;
            if (!string.IsNullOrEmpty(row.ManagerEmail) && byEmail.TryGetValue(row.ManagerEmail, out var manager))
                Visit(manager);
            visiting.Remove(row);
            if (emitted.Add(row))
                ordered.Add(row);
        }

        foreach (var row in rows.OrderBy(r => r.Row.RowNumber))
            Visit(row);
        return ordered;
    }
}
