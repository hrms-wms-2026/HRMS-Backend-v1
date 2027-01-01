using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Infrastructure.Configuration;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;
using Xunit;

namespace ONEVO.Tests.Integration.SqlServerMigration;

[Collection(SqlServerCollection.Name)]
public sealed class TenantContextConnectionTests(SqlServerFixture fixture) : IAsyncLifetime
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private TestDatabase _database = null!;

    public async Task InitializeAsync() => _database = await fixture.CreateDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static TenantRegistryEntry Entry(Guid tenant) => new(tenant, "t", TenantStatus.Active, null);

    private (ApplicationDbContext Db, TenantContextAccessor Tenant, TenantRlsInterceptor Rls) Create(
        bool retry = false, params IInterceptor[] extra)
    {
        var tenant = new TenantContextAccessor();
        var rls = new TenantRlsInterceptor(tenant);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(_database.App, sql =>
            {
                if (retry)
                {
                    sql.EnableRetryOnFailure(3);
                }
            })
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(rls)
            .AddInterceptors(extra)
            .Options;
        var clock = new SystemDateTimeProvider();
        var db = new ApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), clock),
            new SoftDeleteInterceptor(clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            tenant);
        return (db, tenant, rls);
    }

    private static async Task<string?> ReadContextAsync(ApplicationDbContext db, string key)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $"SELECT CAST(SESSION_CONTEXT(N'{key}') AS nvarchar(200))";
        return await command.ExecuteScalarAsync() as string;
    }

    [Fact]
    public async Task Open_SetsContext()
    {
        var (db, tenant, _) = Create();
        tenant.Resolve(Entry(TenantA));
        await db.Database.OpenConnectionAsync();

        Assert.Equal(TenantA.ToString(), await ReadContextAsync(db, "app.current_tenant_id"));
        Assert.Equal("tenant", await ReadContextAsync(db, "app.tenant_context_mode"));
    }

    [Fact]
    public async Task RollbackAfterSwitch_DoesNotKeepSwitchedTenant()
    {
        var (db, tenant, rls) = Create();
        tenant.Resolve(Entry(TenantA));
        await db.Database.OpenConnectionAsync();
        var switcher = new TenantContextSwitcher(db, tenant, rls);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await switcher.SwitchToTenantAsync(Entry(TenantB));
            Assert.Equal(TenantB.ToString(), await ReadContextAsync(db, "app.current_tenant_id"));
            await transaction.RollbackAsync();
        }

        Assert.Equal(TenantA.ToString(), await ReadContextAsync(db, "app.current_tenant_id"));
    }

    [Fact]
    public async Task RollbackOfALaterTransaction_DoesNotRestoreAnEarlierDisposedSwitch()
    {
        var (db, tenant, rls) = Create();
        tenant.Resolve(Entry(TenantA));
        await db.Database.OpenConnectionAsync();
        var switcher = new TenantContextSwitcher(db, tenant, rls);

        await using (await db.Database.BeginTransactionAsync())
        {
            await switcher.SwitchToTenantAsync(Entry(TenantB));
        }

        await using (var later = await db.Database.BeginTransactionAsync())
        {
            await later.RollbackAsync();
        }

        Assert.Equal(TenantB.ToString(), await ReadContextAsync(db, "app.current_tenant_id"));
    }

    [Fact]
    public async Task CommitAfterSwitch_KeepsSwitchedTenant()
    {
        var (db, tenant, rls) = Create();
        tenant.Resolve(Entry(TenantA));
        await db.Database.OpenConnectionAsync();
        var switcher = new TenantContextSwitcher(db, tenant, rls);

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await switcher.SwitchToTenantAsync(Entry(TenantB));
            await transaction.CommitAsync();
        }

        Assert.Equal(TenantB.ToString(), await ReadContextAsync(db, "app.current_tenant_id"));
    }

    [Fact]
    public async Task RetryAfterTransientFailure_ReappliesContext()
    {
        var (db, tenant, _) = Create(retry: true);
        tenant.Resolve(Entry(TenantA));
        await db.Database.OpenConnectionAsync();
        var spid = await db.Database.SqlQueryRaw<short>("SELECT @@SPID AS [Value]").FirstAsync();
        await db.Database.CloseConnectionAsync();

        await using (var admin = new SqlConnection(_database.Admin))
        {
            await admin.OpenAsync();
            await using var kill = admin.CreateCommand();
            kill.CommandText = $"KILL {spid}";
            await kill.ExecuteNonQueryAsync();
        }

        var value = await db.Database
            .SqlQueryRaw<string>("SELECT CAST(SESSION_CONTEXT(N'app.current_tenant_id') AS nvarchar(36)) AS [Value]")
            .FirstAsync();

        Assert.Equal(TenantA.ToString(), value);
    }

    private sealed class FailOnSessionsRead : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
            => command.CommandText.Contains("[sessions]", StringComparison.Ordinal)
                ? throw new InvalidOperationException("Simulated failure.")
                : ValueTask.FromResult(result);
    }

    [Fact]
    public async Task SessionLookup_LeavesNoKey()
    {
        var (db, _, _) = Create();
        await db.Database.OpenConnectionAsync();
        await new EfSessionRepository(db).GetByKeyHashForTenantResolutionAsync("not-a-key");

        Assert.Null(await ReadContextAsync(db, "app.session_lookup_key_hash"));
    }

    [Fact]
    public async Task FailedSessionLookup_LeavesNoKey()
    {
        var (db, _, _) = Create(extra: new FailOnSessionsRead());
        await db.Database.OpenConnectionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new EfSessionRepository(db).GetByKeyHashForTenantResolutionAsync("not-a-key"));

        Assert.Null(await ReadContextAsync(db, "app.session_lookup_key_hash"));
    }

    private async Task ExecuteAsAdminAsync(string sql)
    {
        await using var admin = new SqlConnection(_database.Admin);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Validator_AcceptsCorrectDatabase()
        => await DatabaseSettingsStartupValidator.ValidateAsync(_database.App, CancellationToken.None);

    [Fact]
    public async Task Validator_RefusesWrongMaxdop()
    {
        await ExecuteAsAdminAsync("ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 0");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateAsync(_database.App, CancellationToken.None));
        await ExecuteAsAdminAsync("ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 1");

        Assert.Contains("MAXDOP", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Validator_RefusesDbOwnerAppLogin()
    {
        await ExecuteAsAdminAsync("ALTER ROLE db_owner ADD MEMBER crownus_app");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateAsync(_database.App, CancellationToken.None));
        await ExecuteAsAdminAsync("ALTER ROLE db_owner DROP MEMBER crownus_app");

        Assert.Contains("db_owner", error.Message, StringComparison.Ordinal);
    }

    // SEC-00 finding 6 (DEC-266): RLS policies on and audit DENYs in place.
    [Fact]
    public async Task RlsValidator_AcceptsCorrectDatabase()
        => await DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
            _database.App, "Production", CancellationToken.None);

    [Fact]
    public async Task RlsValidator_RefusesDisabledPolicy()
    {
        await ExecuteAsAdminAsync("ALTER SECURITY POLICY rls.policy_task_assignments WITH (STATE = OFF)");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
                _database.App, "Development", CancellationToken.None));
        await ExecuteAsAdminAsync("ALTER SECURITY POLICY rls.policy_task_assignments WITH (STATE = ON)");

        Assert.Contains("task_assignments", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("calendar_event_tasks", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RlsValidator_RefusesDroppedPolicy()
    {
        await ExecuteAsAdminAsync("DROP SECURITY POLICY rls.policy_calendar_event_objectives");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
                _database.App, "Production", CancellationToken.None));

        Assert.Contains("calendar_event_objectives", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RlsValidator_RefusesWritableAuditTableOutsideDevelopment()
    {
        await ExecuteAsAdminAsync("REVOKE DELETE ON dbo.audit_logs FROM crownus_app");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
                _database.App, "Production", CancellationToken.None));
        // Development only warns: a local database migrated on start has no grants until setup-local-db.ps1 runs.
        await DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
            _database.App, "Development", CancellationToken.None);
        await ExecuteAsAdminAsync("DENY DELETE ON dbo.audit_logs TO crownus_app");

        Assert.Contains("audit_logs", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RlsValidator_RefusesMissingCheckGrantOutsideDevelopment()
    {
        await ExecuteAsAdminAsync("REVOKE EXECUTE ON security_internal.rls_uncovered_tables FROM crownus_app");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
                _database.App, "Production", CancellationToken.None));
        await DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
            _database.App, "Development", CancellationToken.None);
        await ExecuteAsAdminAsync("GRANT EXECUTE ON security_internal.rls_uncovered_tables TO crownus_app");

        Assert.Contains("post-migration-grants.sql", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RlsValidator_RefusesWhenCheckOwnerCannotSeePolicies()
    {
        await ExecuteAsAdminAsync("REVOKE VIEW DEFINITION ON SCHEMA::rls FROM crownus_rls_check_owner");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseSettingsStartupValidator.ValidateRowLevelSecurityAsync(
                _database.App, "Production", CancellationToken.None));
        await ExecuteAsAdminAsync("GRANT VIEW DEFINITION ON SCHEMA::rls TO crownus_rls_check_owner");

        Assert.Contains("post-migration-grants.sql", error.Message, StringComparison.Ordinal);
    }
}
