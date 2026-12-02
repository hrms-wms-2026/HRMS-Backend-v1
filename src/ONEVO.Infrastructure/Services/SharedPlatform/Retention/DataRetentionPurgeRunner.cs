using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Observability;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Infrastructure.Persistence;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Retention;

/// <summary>What one table's purge deleted, per tenant (<see cref="Guid.Empty"/> for tenant-less rows).</summary>
public sealed record RetentionTableResult(string Group, string Table, int Days, IReadOnlyDictionary<Guid, int> DeletedByTenant)
{
    public int Deleted => DeletedByTenant.Values.Sum();
}

public sealed record RetentionRunResult(IReadOnlyList<RetentionTableResult> Tables)
{
    public int TotalDeleted => Tables.Sum(t => t.Deleted);
}

/// <summary>
/// Task 30: deletes rows past their retention period (<see cref="RetentionRules"/>), table by table, in small
/// batches (<c>DELETE TOP (n)</c>) so no statement holds long locks. Runs in admin mode, so row-level security
/// lets it see every tenant; the deleted tenant ids are counted for the log line. Stops at the time budget and
/// carries on at the next run.
/// </summary>
public sealed class DataRetentionPurgeRunner
{
    public const string BatchSizeKey = "Retention:BatchSize";
    public const int DefaultBatchSize = 2000;
    public const string TimeBudgetMinutesKey = "Retention:TimeBudgetMinutes";
    public const int DefaultTimeBudgetMinutes = 20;

    private static readonly TimeSpan PauseBetweenBatches = TimeSpan.FromMilliseconds(50);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DataRetentionPurgeRunner> _logger;

    public DataRetentionPurgeRunner(
        IServiceProvider services, IConfiguration configuration, ILogger<DataRetentionPurgeRunner> logger)
    {
        _services = services;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<RetentionRunResult> RunOnceAsync(CancellationToken ct)
    {
        var batchSize = Math.Clamp(_configuration.GetValue(BatchSizeKey, DefaultBatchSize), 100, 20_000);
        var budget = TimeSpan.FromMinutes(Math.Max(1, _configuration.GetValue(TimeBudgetMinutesKey, DefaultTimeBudgetMinutes)));
        var clock = Stopwatch.StartNew();
        var now = DateTimeOffset.UtcNow;
        var results = new List<RetentionTableResult>();

        await using var scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWritableTenantContext>().SetAdminMode();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            foreach (var rule in RetentionRules.All)
            {
                var days = RetentionRules.DaysFor(rule, _configuration);
                if (days <= 0)
                    continue;
                if (clock.Elapsed >= budget)
                {
                    _logger.LogInformation("Retention purge stopped at its {Budget} time budget before {Table}; the next run continues.",
                        budget, rule.Table);
                    break;
                }

                var deleted = await PurgeTableAsync(db, rule, now.AddDays(-days), batchSize, clock, budget, ct);
                var result = new RetentionTableResult(rule.Group, rule.Table, days, deleted);
                results.Add(result);
                if (result.Deleted > 0)
                {
                    CrownusMetrics.RecordRetentionDeleted(rule.Group, rule.Table, result.Deleted);
                    _logger.LogInformation(
                        "Retention purge {Group}/{Table}: deleted {Rows} rows older than {Days} days across {Tenants} tenant(s) {ByTenant}",
                        rule.Group, rule.Table, result.Deleted, days, deleted.Count, deleted);
                }
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }

        var run = new RetentionRunResult(results);
        _logger.LogInformation("Retention purge finished: {Rows} rows from {Tables} table(s) in {Elapsed}.",
            run.TotalDeleted, results.Count, clock.Elapsed);
        return run;
    }

    private async Task<Dictionary<Guid, int>> PurgeTableAsync(
        ApplicationDbContext db, RetentionRule rule, DateTimeOffset cutoff, int batchSize,
        Stopwatch clock, TimeSpan budget, CancellationToken ct)
    {
        var tenantColumn = rule.HasTenantId ? "deleted.[tenant_id]" : "CAST(NULL AS uniqueidentifier)";
        var sql = $"DELETE TOP (@batch) t OUTPUT {tenantColumn} FROM [{rule.Table}] AS t WHERE {rule.Where}";
        var byTenant = new Dictionary<Guid, int>();

        while (!ct.IsCancellationRequested && clock.Elapsed < budget)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            command.Parameters.Add(new SqlParameter("@batch", System.Data.SqlDbType.Int) { Value = batchSize });
            command.Parameters.Add(new SqlParameter("@cutoff", System.Data.SqlDbType.DateTimeOffset) { Value = cutoff });

            var rows = 0;
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var tenant = reader.IsDBNull(0) ? Guid.Empty : reader.GetGuid(0);
                    byTenant[tenant] = byTenant.GetValueOrDefault(tenant) + 1;
                    rows++;
                }
            }

            if (rows < batchSize)
                break;
            await Task.Delay(PauseBetweenBatches, ct);
        }

        return byTenant;
    }
}
