using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Infrastructure.Services.SharedPlatform.Jobs;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Retention;

/// <summary>
/// Task 30: runs <see cref="DataRetentionPurgeRunner"/> every 6 hours, on one instance at a time
/// (<see cref="ExclusiveJobRunner"/>). Periods and the off switch per group are in <c>Retention:{group}:Days</c>.
/// </summary>
public sealed class DataRetentionPurgeJob : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    public static readonly JobSchedule Schedule =
        JobSchedule.Every("data-retention-purge", CheckInterval, TimeSpan.FromMinutes(30));

    private readonly IServiceProvider _services;
    private readonly ILogger<DataRetentionPurgeJob> _logger;

    public DataRetentionPurgeJob(IServiceProvider services, ILogger<DataRetentionPurgeJob> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            do
            {
                try
                {
                    await _services.RunExclusiveAsync(Schedule, async ct =>
                    {
                        var runner = _services.GetRequiredService<DataRetentionPurgeRunner>();
                        return (int?)(await runner.RunOnceAsync(ct)).TotalDeleted;
                    }, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "DataRetentionPurgeJob encountered an error.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown while waiting for the next tick.
        }
    }
}
