using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Infrastructure.Services.SharedPlatform.Jobs;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.Monitoring.Notifications.Entities;
using ONEVO.Application.Features.Monitoring.AppUsage.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.Meetings.RepositoryInterfaces;
using ONEVO.Domain.Common;

namespace ONEVO.Infrastructure.Services.Monitoring.ActivityMonitoring;

/// <summary>
/// Nightly job that aggregates activity_snapshots into activity_daily_summary.
/// Phase 1: runs at ~23:00 UTC once per day.
/// </summary>
public sealed class ActivityDailySummaryJob : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeOnly TargetUtcTime = new(23, 0);
    public static readonly JobSchedule Schedule = JobSchedule.Daily("activity-daily-summary", TimeSpan.FromMinutes(30));

    private readonly IServiceProvider _services;
    private readonly ILogger<ActivityDailySummaryJob> _logger;
    private DateOnly? _lastRunDateUtc;

    public ActivityDailySummaryJob(
        IServiceProvider services,
        ILogger<ActivityDailySummaryJob> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var today = DateOnly.FromDateTime(now.UtcDateTime);

                if (now.TimeOfDay >= TargetUtcTime.ToTimeSpan()
                    && _lastRunDateUtc != today)
                {
                    // Aggregate previous calendar day (complete data)
                    var targetDate = today.AddDays(-1);
                    // Skipped = another instance holds the daily lease and is running or ran today's aggregation.
                    var outcome = await _services.RunExclusiveAsync(
                        Schedule, ct => RunAggregationAsync(targetDate, ct), stoppingToken);
                    if (outcome != JobRunOutcome.TimedOut)
                        _lastRunDateUtc = today;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Activity daily summary job iteration failed; will retry.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Public entry for tests / manual triggers.
    /// </summary>
    public async Task RunAggregationAsync(DateOnly date, CancellationToken ct)
    {
        await using var scope = _services.CreateAsyncScope();
        var snapshots = scope.ServiceProvider.GetRequiredService<IActivitySnapshotRepository>();
        var appUsage = scope.ServiceProvider.GetRequiredService<IAppUsageSnapshotRepository>();
        var meetings = scope.ServiceProvider.GetRequiredService<IMeetingSignalRepository>();
        var summaries = scope.ServiceProvider.GetRequiredService<IActivityDailySummaryRepository>();
        var notifications = scope.ServiceProvider
            .GetRequiredService<ONEVO.Application.Features.Monitoring.Notifications.RepositoryInterfaces.INotificationRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var clock = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<IWritableTenantContext>();
        var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
        var tenantSwitcher = scope.ServiceProvider.GetRequiredService<ITenantContextSwitcher>();

        // Every table this job reads/writes (activity_snapshots, app_usage_snapshots,
        // meeting_signals, activity_daily_summary, monitoring_notifications) is under FORCE
        // row-level security. A background scope defaults to system mode, which the
        // tenant_isolation policy admits for none of them - so the cross-tenant key sweep
        // needs admin mode, and each tenant's rows need that tenant's context established
        // before reading/writing them. Mirrors LocationRuleEvaluatorJob.
        tenantContext.SetAdminMode();

        var keys = await snapshots.GetEmployeeKeysForDateAsync(date, ct);
        _logger.LogInformation(
            "Activity daily summary job started. Date={Date} EmployeeCount={Count}",
            date,
            keys.Count);

        var now = clock.UtcNow;
        var processed = 0;

        // Grouped tenant-major (not left in original/unordered discovery order) so every
        // employee for a tenant is processed - and saved - while that tenant's context is
        // active on the connection, before switching to the next tenant.
        foreach (var tenantGroup in keys.GroupBy(k => k.TenantId))
        {
            ct.ThrowIfCancellationRequested();

            var tenant = await tenants.GetByIdAsync(tenantGroup.Key, ct);
            if (tenant is null) continue;
            await tenantSwitcher.SwitchToTenantAsync(
                new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null), ct);

            var tenantProcessed = 0;

            foreach (var (tenantId, employeeId) in tenantGroup)
            {
                ct.ThrowIfCancellationRequested();

                var daySnapshots = await snapshots.GetAllByEmployeeDateAsync(
                    tenantId, employeeId, date, ct);

                if (daySnapshots.Count == 0)
                    continue;

                var dayAppUsage = await appUsage.GetAllByEmployeeDateAsync(tenantId, employeeId, date, ct);
                var dayMeetings = await meetings.GetAllByEmployeeDateAsync(tenantId, employeeId, date, ct);

                var summary = ActivityDailySummaryAggregator.Aggregate(
                    tenantId, employeeId, date, daySnapshots, now,
                    appUsageSnapshots: dayAppUsage,
                    meetingSignals: dayMeetings);

                await summaries.UpsertAsync(summary, ct);

                const decimal LowActivityThreshold = 40m;
                const int FocusNudgeMinutesThreshold = 120;
                const int FocusNudgeSessionsThreshold = 2;

                if (summary.ActivityScore < LowActivityThreshold)
                {
                    await notifications.AddAsync(new Notification
                    {
                        Id = SequentialGuid.NewId(), TenantId = tenantId, EmployeeId = employeeId,
                        Type = NotificationType.LowActivityAlert,
                        Title = "Lower activity today",
                        Message = $"Your activity score for {date:yyyy-MM-dd} was {summary.ActivityScore}.",
                        MetadataJson = $$"""{"activityScore":{{summary.ActivityScore}},"date":"{{date:yyyy-MM-dd}}"}""",
                        CreatedAt = now
                    }, ct);
                }

                if (summary.FocusMinutes >= FocusNudgeMinutesThreshold || summary.DeepFocusSessionsCount >= FocusNudgeSessionsThreshold)
                {
                    await notifications.AddAsync(new Notification
                    {
                        Id = SequentialGuid.NewId(), TenantId = tenantId, EmployeeId = employeeId,
                        Type = NotificationType.FocusNudge,
                        Title = "Great focus today",
                        Message = $"You had {summary.FocusMinutes} minutes of deep focus across {summary.DeepFocusSessionsCount} sessions.",
                        MetadataJson = $$"""{"focusMinutes":{{summary.FocusMinutes}},"sessions":{{summary.DeepFocusSessionsCount}}}""",
                        CreatedAt = now
                    }, ct);
                }

                tenantProcessed++;
            }

            // Flushed per tenant, immediately after that tenant's context is active on the
            // connection - a single batched SaveChangesAsync after the outer loop would flush
            // every tenant's changes under whichever tenant was switched to last, and every
            // earlier tenant's rows would fail the RLS WITH CHECK constraint.
            if (tenantProcessed > 0)
                await unitOfWork.SaveChangesAsync(ct);

            processed += tenantProcessed;
        }

        _logger.LogInformation(
            "Activity daily summary job finished. Date={Date} Processed={Processed}",
            date,
            processed);
    }
}
