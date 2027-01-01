using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Services.SharedPlatform.Jobs;

namespace ONEVO.Infrastructure.Services.CoreHr.BulkOnboarding;

/// <summary>
/// Works through confirmed imports, one step at a time and as the person who confirmed them. Each step uses three
/// service scopes: one to check the person against the company as it is now, one to do the work, and one to write how it
/// ended. The work may leave its own database context half changed when it fails, and that must not reach the outcome.
/// </summary>
public sealed class BulkOnboardingBatchProcessor : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>Released after each pass (no gap): any instance may take the next job, never two at once. Each step's
    /// outcome is saved as soon as it ends, and a repeated step first looks for work an interrupted one already did, so
    /// a pass stopped half way (time limit or shutdown) is safe to resume. The limit is short because a server that dies
    /// keeps its lease until it expires, and the import stands still until then.</summary>
    public static readonly JobSchedule Schedule = new(
        "bulk-onboarding", TimeSpan.FromMinutes(5), TimeSpan.Zero, LogLevel.Debug);

    /// <summary>After this long a pass ends between two steps and the next one carries on, so a large import never
    /// reaches the time limit in the middle of a step.</summary>
    private static readonly TimeSpan PassLength = TimeSpan.FromMinutes(1);

    private readonly IServiceProvider _services;
    private readonly ILogger<BulkOnboardingBatchProcessor> _logger;
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;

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
                    // Two instances would otherwise both take the oldest job and do its steps twice.
                    await _services.RunExclusiveAsync(Schedule, ct => ProcessOnceAsync(ct), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Bulk onboarding iteration failed; will retry.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // PeriodicTimer.WaitForNextTickAsync throws when its token is cancelled. An ordinary shutdown must not
            // surface as an unhandled exception: BackgroundServiceExceptionBehavior.StopHost treats that as a crash.
        }
    }

    /// <summary>Public so integration tests can drive one iteration without waiting for the timer.</summary>
    public async Task ProcessOnceAsync(CancellationToken ct)
    {
        BulkOnboardingJob? job;
        await using (var scope = AdminScope())
            job = await scope.ServiceProvider.GetRequiredService<IBulkImportRepository>()
                .FindNextJobAsync(scope.ServiceProvider.GetRequiredService<IDateTimeProvider>().UtcNow, ct);
        if (job is not null)
            await ProcessJobAsync(job, ct);

        if (DateTimeOffset.UtcNow >= _nextSweep)
        {
            await SettleWaitingPeopleAsync(ct);
            _nextSweep = DateTimeOffset.UtcNow + SweepInterval;
        }
    }

    private async Task ProcessJobAsync(BulkOnboardingJob job, CancellationToken ct)
    {
        var passEnds = DateTimeOffset.UtcNow + PassLength;
        while (DateTimeOffset.UtcNow < passEnds)
        {
            ct.ThrowIfCancellationRequested();
            BulkOnboardingAction? action;
            bool allDone;
            await using (var scope = await ActorScopeAsync(job, ct))
            {
                var recorder = scope.ServiceProvider.GetRequiredService<BulkImportJobRecorder>();
                (action, allDone) = await recorder.StartNextAsync(job, ct);
                if (allDone)
                    await recorder.CompleteAsync(job, ct);
            }
            if (action is null)
                return;

            BulkImportOutcome? outcome = null;
            try
            {
                BulkImportState state;
                await using (var scope = await ActorScopeAsync(job, ct))
                {
                    var repository = scope.ServiceProvider.GetRequiredService<IBulkImportRepository>();
                    var run = (await repository.GetRunAsync(job.TenantId, job.BatchId, ct))!;
                    state = await scope.ServiceProvider.GetRequiredService<BulkImportRunService>().LoadAsync(run, ct, action.RecordId);
                }
                await using (var scope = await ActorScopeAsync(job, ct))
                    outcome = await scope.ServiceProvider.GetRequiredService<BulkImportActionExecutor>().ExecuteAsync(job, action, state, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Ids only: the message of a database error can contain the values it was given.
                _logger.LogWarning("Bulk onboarding step {ActionId} of job {JobId} failed with {ErrorType}; will retry.",
                    action.Id, job.Id, ex.GetType().Name);
            }

            await using (var scope = await ActorScopeAsync(job, ct))
            {
                var recorder = scope.ServiceProvider.GetRequiredService<BulkImportJobRecorder>();
                // The work is done, so a shutdown now must not lose how it ended.
                if (outcome is null)
                    await recorder.RetryLaterAsync(job, action.Id, CancellationToken.None);
                else
                    await recorder.RecordAsync(job, action.Id, outcome, CancellationToken.None);
            }
        }
    }

    /// <summary>People who waited for a seat or an approval are finished outside the import. Take over what happened.</summary>
    private async Task SettleWaitingPeopleAsync(CancellationToken ct)
    {
        IReadOnlyList<BulkImportWorkItem> waiting;
        await using (var scope = AdminScope())
            waiting = await scope.ServiceProvider.GetRequiredService<IBulkImportRepository>().FindDecidedWaitingRunsAsync(ct);
        foreach (var item in waiting)
        {
            try
            {
                await using var scope = AdminScope();
                await SwitchTenantAsync(scope.ServiceProvider, item.TenantId, ct);
                var repository = scope.ServiceProvider.GetRequiredService<IBulkImportRepository>();
                var run = await repository.GetRunAsync(item.TenantId, item.BatchId, ct);
                if (run is null || run.RunStatus == BulkOnboardingRunStatus.Processing)
                    continue;
                await scope.ServiceProvider.GetRequiredService<BulkImportRunService>().LoadAsync(run, ct);
                await repository.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("Could not settle bulk onboarding run {RunId}: {ErrorType}.", item.BatchId, ex.GetType().Name);
            }
        }
    }

    private AsyncServiceScope AdminScope()
    {
        var scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWritableTenantContext>().SetAdminMode();
        return scope;
    }

    /// <summary>A scope limited to the job's tenant that acts as the person who confirmed the import, with the
    /// permissions they have at this moment.</summary>
    private async Task<AsyncServiceScope> ActorScopeAsync(BulkOnboardingJob job, CancellationToken ct)
    {
        var scope = AdminScope();
        try
        {
            var services = scope.ServiceProvider;
            await SwitchTenantAsync(services, job.TenantId, ct);
            var run = await services.GetRequiredService<IBulkImportRepository>().GetRunAsync(job.TenantId, job.BatchId, ct);
            var user = await services.GetRequiredService<ONEVO.Application.Features.Auth.Login.RepositoryInterfaces.IUserRepository>()
                .GetByIdAsync(job.RequestedById, ct);
            var active = user is { IsActive: true } && user.TenantId == job.TenantId;
            var permissions = active
                ? await services.GetRequiredService<IPermissionResolver>().ResolveAsync(job.RequestedById, job.TenantId, run?.LegalEntityId, ct)
                : [];
            services.GetRequiredService<IBackgroundActor>().ActAs(
                new BackgroundActorUser(job.RequestedById, job.TenantId, user?.Email ?? string.Empty, permissions, run?.LegalEntityId));
            return scope;
        }
        catch
        {
            await scope.DisposeAsync();
            throw;
        }
    }

    private static async Task SwitchTenantAsync(IServiceProvider services, Guid tenantId, CancellationToken ct)
    {
        var tenant = await services.GetRequiredService<ITenantRepository>().GetByIdAsync(tenantId, ct)
            ?? throw new InvalidOperationException($"Tenant {tenantId} of a bulk onboarding job does not exist.");
        await services.GetRequiredService<ITenantContextSwitcher>()
            .SwitchToTenantAsync(new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null), ct);
    }
}
