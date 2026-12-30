using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.DeviceState.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Domain.Features.Monitoring.Notifications.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Services.SharedPlatform.Jobs;
using ONEVO.Domain.Common;

namespace ONEVO.Infrastructure.Services.Monitoring.Notifications;

/// <summary>Every 5 minutes, evaluates break/idle continuity for every currently-monitored employee.</summary>
public sealed class WellnessRuleEvaluatorJob : BackgroundService
{
    private static readonly TimeSpan EvaluationInterval = TimeSpan.FromMinutes(5);
    public static readonly JobSchedule Schedule = JobSchedule.Every("wellness-rule-evaluator", EvaluationInterval);
    private static readonly TimeSpan LookbackWindow = TimeSpan.FromHours(3);
    private static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan BreakReminderCooldown = TimeSpan.FromHours(2);
    private static readonly TimeSpan LongIdleCooldown = TimeSpan.FromHours(1);

    private readonly IServiceProvider _services;
    private readonly ILogger<WellnessRuleEvaluatorJob> _logger;

    public WellnessRuleEvaluatorJob(IServiceProvider services, ILogger<WellnessRuleEvaluatorJob> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(EvaluationInterval);
        try
        {
            do
            {
                try
                {
                    await _services.RunExclusiveAsync(Schedule, ct => RunOnceAsync(ct), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Wellness rule evaluation iteration failed; will retry next cycle.");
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

    public async Task RunOnceAsync(CancellationToken ct)
    {
        await using var scope = _services.CreateAsyncScope();
        var deviceState = scope.ServiceProvider.GetRequiredService<IDeviceStateSnapshotRepository>();
        var notifications = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
        var clock = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<IWritableTenantContext>();
        var tenants = scope.ServiceProvider.GetRequiredService<ITenantRepository>();
        var tenantSwitcher = scope.ServiceProvider.GetRequiredService<ITenantContextSwitcher>();

        // device_state_snapshots and monitoring_notifications are under FORCE row-level
        // security. A background scope defaults to system mode, which the tenant_isolation
        // policy admits for neither - so the cross-tenant sweep needs admin mode, and each
        // tenant's rows need that tenant's context established first. Mirrors
        // LocationRuleEvaluatorJob.
        tenantContext.SetAdminMode();

        var now = clock.UtcNow;
        var keys = await deviceState.GetActiveEmployeeKeysAsync(now - ActiveWindow, ct);
        var created = 0;

        foreach (var tenantGroup in keys.GroupBy(k => k.TenantId))
        {
            ct.ThrowIfCancellationRequested();

            var tenant = await tenants.GetByIdAsync(tenantGroup.Key, ct);
            if (tenant is null) continue;
            await tenantSwitcher.SwitchToTenantAsync(
                new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null), ct);

            var tenantCreated = 0;
            var notifiedEmployees = new HashSet<Guid>();

            foreach (var (tenantId, employeeId) in tenantGroup)
            {
                ct.ThrowIfCancellationRequested();

                var recent = await deviceState.GetRecentAsync(tenantId, employeeId, now - LookbackWindow, ct);
                var result = WellnessRuleEvaluator.Evaluate(recent, now);

                if (result.BreakReminderTriggered
                    && !await notifications.ExistsRecentAsync(tenantId, employeeId, NotificationType.BreakReminder, now - BreakReminderCooldown, ct))
                {
                    await notifications.AddAsync(new Notification
                    {
                        Id = SequentialGuid.NewId(), TenantId = tenantId, EmployeeId = employeeId,
                        Type = NotificationType.BreakReminder,
                        Title = "Time for a break",
                        Message = $"You've been active for {result.StreakMinutes} minutes straight. Consider taking a short break.",
                        MetadataJson = $$"""{"streakMinutes":{{result.StreakMinutes}}}""",
                        CreatedAt = now
                    }, ct);
                    tenantCreated++;
                    notifiedEmployees.Add(employeeId);
                }

                if (result.LongIdleTriggered
                    && !await notifications.ExistsRecentAsync(tenantId, employeeId, NotificationType.LongIdleAlert, now - LongIdleCooldown, ct))
                {
                    await notifications.AddAsync(new Notification
                    {
                        Id = SequentialGuid.NewId(), TenantId = tenantId, EmployeeId = employeeId,
                        Type = NotificationType.LongIdleAlert,
                        Title = "Still there?",
                        Message = $"No activity detected for {result.StreakMinutes} minutes.",
                        MetadataJson = $$"""{"idleMinutes":{{result.StreakMinutes}}}""",
                        CreatedAt = now
                    }, ct);
                    tenantCreated++;
                    notifiedEmployees.Add(employeeId);
                }
            }

            // Flushed per tenant while that tenant's context is active - see
            // ActivityDailySummaryJob for why a single end-of-loop save is unsafe here.
            if (tenantCreated > 0)
            {
                await notifications.SaveChangesAsync(ct);
                await PushToTraysAsync(scope.ServiceProvider, tenantGroup.Key, notifiedEmployees, ct);
            }

            created += tenantCreated;
        }

        _logger.LogInformation(
            "Wellness rule evaluation finished. EmployeesScanned={Count} NotificationsCreated={Created}",
            keys.Count, created);
    }

    /// <summary>
    /// Tells each affected employee's tray to fetch its new notification now (it only polls every
    /// 15 minutes while it has a push connection). Runs inside the tenant's context, after the save.
    /// </summary>
    private async Task PushToTraysAsync(
        IServiceProvider services, Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct)
    {
        var trayPush = services.GetService<ITrayPushNotifier>();
        if (trayPush is null || employeeIds.Count == 0)
            return;

        try
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var userByEmployee = await db.Employees.AsNoTracking()
                .Where(e => employeeIds.Contains(e.Id))
                .Select(e => new { e.Id, e.UserId })
                .ToDictionaryAsync(e => e.Id, e => e.UserId, ct);

            foreach (var employeeId in employeeIds)
            {
                // No Employee row: the tray identity resolver stored the raw user id as EmployeeId.
                var userId = userByEmployee.TryGetValue(employeeId, out var mapped) ? mapped : employeeId;
                await trayPush.NotifyUserAsync(tenantId, userId, TrayPushMessages.NotificationsPending, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Tray push for wellness notifications failed; trays will pick them up on their next poll.");
        }
    }
}
