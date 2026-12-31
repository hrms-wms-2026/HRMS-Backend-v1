using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Services.SharedPlatform.Retention;
using ONEVO.Tests.Integration.SqlServerMigration;
using Xunit;

namespace ONEVO.Tests.Integration.SharedPlatform;

/// <summary>
/// Task 30: the retention purge, as the app login under row-level security, deletes only rows past their
/// period (DEC-143), skips rows other tables still point at, and every rule's SQL runs on the real schema.
/// </summary>
public sealed class DataRetentionPurgeIntegrationTests
{
    private static readonly IConfiguration Defaults = new ConfigurationBuilder().Build();

    [Fact]
    public async Task Every_rule_runs_on_the_real_schema()
    {
        var host = await OutboxTestHost.CreateAsync();
        var runner = new DataRetentionPurgeRunner(host.BuildServices(_ => { }), Defaults,
            NullLogger<DataRetentionPurgeRunner>.Instance);

        // Nothing is old enough yet, but every DELETE must parse, bind its columns and pass RLS.
        var result = await runner.RunOnceAsync(CancellationToken.None);

        Assert.Equal(RetentionRules.All.Count, result.Tables.Count);
        Assert.Equal(0, result.TotalDeleted);
    }

    [Fact]
    public async Task Deletes_only_rows_past_their_period_and_keeps_referenced_rows()
    {
        var host = await OutboxTestHost.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        await using var admin = await AdminConnectionAsync(host);

        var oldChallenge = await InsertAsync(admin, "mfa_challenges", host.TenantId, new() { ["expires_at"] = now.AddDays(-10) });
        var freshChallenge = await InsertAsync(admin, "mfa_challenges", host.TenantId, new() { ["expires_at"] = now.AddDays(-2) });

        var oldRead = await InsertAsync(admin, "notifications", host.TenantId,
            new() { ["is_read"] = true, ["read_at"] = now.AddDays(-100), ["created_at"] = now.AddDays(-120) });
        var oldUnreadKept = await InsertAsync(admin, "notifications", host.TenantId,
            new() { ["is_read"] = false, ["created_at"] = now.AddDays(-100) });
        var veryOldUnread = await InsertAsync(admin, "notifications", host.TenantId,
            new() { ["is_read"] = false, ["created_at"] = now.AddDays(-200) });
        var oldReadWithDelivery = await InsertAsync(admin, "notifications", host.TenantId,
            new() { ["is_read"] = true, ["read_at"] = now.AddDays(-100), ["created_at"] = now.AddDays(-120) });
        var recentDelivery = await InsertAsync(admin, "notification_deliveries", host.TenantId,
            new() { ["notification_id"] = oldReadWithDelivery, ["created_at"] = now.AddDays(-5) });

        var oldSnapshot = await InsertAsync(admin, "activity_snapshots", host.TenantId, new() { ["captured_at"] = now.AddDays(-91) });
        var freshSnapshot = await InsertAsync(admin, "activity_snapshots", host.TenantId, new() { ["captured_at"] = now.AddDays(-89) });

        var runner = new DataRetentionPurgeRunner(host.BuildServices(_ => { }), Defaults,
            NullLogger<DataRetentionPurgeRunner>.Instance);
        var result = await runner.RunOnceAsync(CancellationToken.None);

        Assert.False(await ExistsAsync(admin, "mfa_challenges", oldChallenge));
        Assert.True(await ExistsAsync(admin, "mfa_challenges", freshChallenge));
        Assert.False(await ExistsAsync(admin, "notifications", oldRead));
        Assert.True(await ExistsAsync(admin, "notifications", oldUnreadKept));
        Assert.False(await ExistsAsync(admin, "notifications", veryOldUnread));
        Assert.True(await ExistsAsync(admin, "notifications", oldReadWithDelivery));
        Assert.True(await ExistsAsync(admin, "notification_deliveries", recentDelivery));
        Assert.False(await ExistsAsync(admin, "activity_snapshots", oldSnapshot));
        Assert.True(await ExistsAsync(admin, "activity_snapshots", freshSnapshot));

        Assert.Equal(4, result.TotalDeleted);
        Assert.Equal(1, result.Tables.Single(t => t.Table == "activity_snapshots").DeletedByTenant[host.TenantId]);
    }

    [Fact]
    public async Task A_group_set_to_zero_days_is_skipped()
    {
        var host = await OutboxTestHost.CreateAsync();
        await using var admin = await AdminConnectionAsync(host);
        var oldChallenge = await InsertAsync(admin, "mfa_challenges", host.TenantId,
            new() { ["expires_at"] = DateTimeOffset.UtcNow.AddDays(-30) });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [RetentionRules.DaysKey("one_time_codes")] = "0" })
            .Build();

        var runner = new DataRetentionPurgeRunner(host.BuildServices(_ => { }), configuration,
            NullLogger<DataRetentionPurgeRunner>.Instance);
        var result = await runner.RunOnceAsync(CancellationToken.None);

        Assert.True(await ExistsAsync(admin, "mfa_challenges", oldChallenge));
        Assert.DoesNotContain(result.Tables, t => t.Group == "one_time_codes");
    }

    private static async Task<SqlConnection> AdminConnectionAsync(OutboxTestHost host)
    {
        var connection = new SqlConnection(host.AdminConnectionString);
        await connection.OpenAsync();
        await using (var context = TenantRlsInterceptor.SetTenantCommand(connection, "", "admin"))
            await context.ExecuteNonQueryAsync();
        await RowFactory.DisableConstraintsAsync(connection);
        return connection;
    }

    private static async Task<Guid> InsertAsync(
        SqlConnection admin, string table, Guid tenantId, Dictionary<string, object?> values)
    {
        var id = Guid.NewGuid();
        values["id"] = id;
        values["tenant_id"] = tenantId;
        await RowFactory.InsertAsync(admin, table, values);
        return id;
    }

    private static async Task<bool> ExistsAsync(SqlConnection admin, string table, Guid id)
    {
        await using var command = admin.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM [{table}] WHERE [id] = @id";
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync())! > 0;
    }
}
