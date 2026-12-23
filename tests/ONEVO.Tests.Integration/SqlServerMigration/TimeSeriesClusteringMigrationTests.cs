using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Interceptors;
using Xunit;

namespace ONEVO.Tests.Integration.SqlServerMigration;

/// <summary>
/// Improvements task 40a (DEC-167): 20261202092053_ClusterTimeSeriesTablesAndDropDuplicateIndexes clusters nine
/// time-series tables on a tenant-first key, keeps the primary key on id nonclustered, keeps the foreign keys to
/// those tables, and drops indexes that are the leading columns of another index.
/// </summary>
/// <summary>The rows the migration has to carry across, and the migrated database they live in.</summary>
internal sealed record ClusteringSeed(TestDatabase Database, Guid Tenant, Guid Employee, Guid Record, Guid Session,
    Guid Correction, DateOnly Date)
{
    public const string MigrationBefore = "20261130041622_DropInboxJournalActorForeignKey";

    /// <summary>Migrates a new database to the migration before task 40a, inserts linked rows on both sides of two
    /// of the re-created foreign keys, then migrates to the latest.</summary>
    public static async Task<ClusteringSeed> CreateAsync(SqlServerFixture fixture)
    {
        var seed = new ClusteringSeed(await fixture.CreateDatabaseAsync(migrate: false), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 11, 30));
        await using (var context = seed.Database.CreateMigratorContext())
            await context.GetService<IMigrator>().MigrateAsync(MigrationBefore);

        await using (var admin = await seed.OpenAdminAsync())
        {
            await RowFactory.DisableConstraintsAsync(admin);
            await RowFactory.InsertAsync(admin, "attendance_records", new Dictionary<string, object?>
            {
                ["id"] = seed.Record, ["tenant_id"] = seed.Tenant, ["employee_id"] = seed.Employee, ["date"] = seed.Date,
            });
            await RowFactory.InsertAsync(admin, "presence_sessions", new Dictionary<string, object?>
            {
                ["id"] = seed.Session, ["tenant_id"] = seed.Tenant, ["employee_id"] = seed.Employee, ["date"] = seed.Date,
            });
            await RowFactory.InsertAsync(admin, "attendance_corrections", new Dictionary<string, object?>
            {
                ["id"] = seed.Correction, ["tenant_id"] = seed.Tenant, ["employee_id"] = seed.Employee,
                ["attendance_record_id"] = seed.Record, ["presence_session_id"] = seed.Session,
            });
        }

        await using (var context = seed.Database.CreateMigratorContext())
            await context.Database.MigrateAsync();
        return seed;
    }

    public async Task<SqlConnection> OpenAdminAsync()
    {
        var admin = new SqlConnection(Database.Admin);
        await admin.OpenAsync();
        await using var mode = TenantRlsInterceptor.SetTenantCommand(admin, string.Empty, "admin");
        await mode.ExecuteNonQueryAsync();
        return admin;
    }

    public async Task<T> ScalarAsync<T>(SqlConnection admin, string sql)
    {
        await using var command = admin.CreateCommand();
        command.CommandText = sql;
        return (T)(await command.ExecuteScalarAsync())!;
    }
}

/// <summary>
/// Improvements task 40a (DEC-167): 20261202092053_ClusterTimeSeriesTablesAndDropDuplicateIndexes clusters nine
/// time-series tables on a tenant-first key, keeps the primary key on id nonclustered, keeps the foreign keys to
/// those tables, and drops indexes that are the leading columns of another index. The checks share one migrated
/// database, because migrating a database from scratch for each case takes minutes.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TimeSeriesClusteringMigrationTests(SqlServerFixture fixture) : IAsyncLifetime
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static ClusteringSeed? _shared;
    private static SqlConnection? _keepAlive; // an open session keeps the test reaper from dropping the shared database

    private ClusteringSeed _seed = null!;
    private SqlConnection _admin = null!;

    public async Task InitializeAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (_shared is null)
            {
                _shared = await ClusteringSeed.CreateAsync(fixture);
                _keepAlive = await _shared.OpenAdminAsync();
            }
        }
        finally
        {
            Gate.Release();
        }

        _seed = _shared;
        _admin = await _seed.OpenAdminAsync();
    }

    public async Task DisposeAsync() => await _admin.DisposeAsync();

    private Task<T> ScalarAsync<T>(string sql) => _seed.ScalarAsync<T>(_admin, sql);

    [Theory]
    [InlineData("attendance_records", "tenant_id,employee_id,date", true)]
    [InlineData("presence_sessions", "tenant_id,employee_id,date", true)]
    [InlineData("break_records", "tenant_id,break_start,id", false)]
    [InlineData("conversation_messages", "tenant_id,created_at,id", false)]
    [InlineData("notifications", "tenant_id,created_at,id", false)]
    [InlineData("notification_deliveries", "tenant_id,created_at,id", false)]
    [InlineData("face_verification_attempts", "tenant_id,created_at,id", false)]
    [InlineData("outbox_messages", "tenant_id,created_at,id", false)]
    [InlineData("task_clocking_sessions", "tenant_id,clock_in_at,id", false)]
    public async Task Each_table_is_clustered_on_its_tenant_first_key_and_keeps_a_nonclustered_primary_key(
        string table, string columns, bool unique)
    {
        var clustered = await ScalarAsync<string>($"""
            SELECT STRING_AGG(c.name, ',') WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID('{table}') AND i.type = 1 AND ic.key_ordinal > 0
            """);
        clustered.Should().Be(columns);

        (await ScalarAsync<bool>($"SELECT is_unique FROM sys.indexes WHERE object_id = OBJECT_ID('{table}') AND type = 1"))
            .Should().Be(unique);
        (await ScalarAsync<string>(
                $"SELECT type_desc FROM sys.indexes WHERE object_id = OBJECT_ID('{table}') AND is_primary_key = 1"))
            .Should().Be("NONCLUSTERED");
    }

    [Theory]
    [InlineData("fk_attendance_corrections_attendance_records_attendance_record_id", "attendance_records", "NO_ACTION")]
    [InlineData("fk_attendance_corrections_presence_sessions_presence_session_id", "presence_sessions", "NO_ACTION")]
    [InlineData("fk_notification_deliveries_notifications_notification_id", "notifications", "NO_ACTION")]
    [InlineData("fk_task_percentage_logs_task_clocking_sessions_clocking_session_id", "task_clocking_sessions", "NO_ACTION")]
    [InlineData("fk_conversation_message_attachments_conversation_messages_message_id", "conversation_messages", "CASCADE")]
    [InlineData("fk_conversation_message_hides_conversation_messages_message_id", "conversation_messages", "CASCADE")]
    [InlineData("fk_conversation_message_mentions_conversation_messages_message_id", "conversation_messages", "CASCADE")]
    [InlineData("fk_conversation_message_reactions_conversation_messages_message_id", "conversation_messages", "CASCADE")]
    [InlineData("fk_conversation_message_revisions_conversation_messages_message_id", "conversation_messages", "CASCADE")]
    public async Task The_foreign_keys_to_the_re_keyed_tables_are_kept(string name, string parent, string onDelete)
    {
        (await ScalarAsync<int>($"""
            SELECT COUNT(*) FROM sys.foreign_keys
            WHERE name = '{name}' AND referenced_object_id = OBJECT_ID('{parent}')
              AND delete_referential_action_desc = '{onDelete}' AND is_disabled = 0 AND is_not_trusted = 0
            """)).Should().Be(1);
    }

    [Fact]
    public async Task Rows_keep_their_links_and_a_cascade_still_removes_children()
    {
        (await ScalarAsync<Guid>($"SELECT attendance_record_id FROM attendance_corrections WHERE id = '{_seed.Correction}'"))
            .Should().Be(_seed.Record);
        (await ScalarAsync<Guid>($"SELECT presence_session_id FROM attendance_corrections WHERE id = '{_seed.Correction}'"))
            .Should().Be(_seed.Session);

        var (message, reaction) = (Guid.NewGuid(), Guid.NewGuid());
        await RowFactory.InsertAsync(_admin, "conversation_messages", new Dictionary<string, object?>
        {
            ["id"] = message, ["tenant_id"] = _seed.Tenant,
        });
        await RowFactory.InsertAsync(_admin, "conversation_message_reactions", new Dictionary<string, object?>
        {
            ["id"] = reaction, ["tenant_id"] = _seed.Tenant, ["message_id"] = message, ["employee_id"] = _seed.Employee,
        });
        await using (var delete = _admin.CreateCommand())
        {
            delete.CommandText = $"DELETE FROM conversation_messages WHERE id = '{message}'";
            await delete.ExecuteNonQueryAsync();
        }

        (await ScalarAsync<int>($"SELECT COUNT(*) FROM conversation_message_reactions WHERE id = '{reaction}'"))
            .Should().Be(0);
    }

    [Fact]
    public async Task One_attendance_record_per_person_and_day_is_still_enforced()
    {
        var second = await Assert.ThrowsAsync<SqlException>(() =>
            RowFactory.InsertAsync(_admin, "attendance_records", new Dictionary<string, object?>
            {
                ["id"] = Guid.NewGuid(), ["tenant_id"] = _seed.Tenant, ["employee_id"] = _seed.Employee, ["date"] = _seed.Date,
            }));
        second.Number.Should().BeOneOf(2601, 2627);
    }

    [Theory]
    [InlineData("ix_user_roles_user_id")]
    [InlineData("ix_tray_device_registrations_tenant_id_user_id_is_active")]
    [InlineData("ix_tenant_work_modes_tenant_id")]
    [InlineData("ix_tenant_work_modes_tenant_id_legal_entity_id")]
    [InlineData("ix_positions_tenant_id")]
    [InlineData("ix_positions_tenant_id_legal_entity_id")]
    [InlineData("ix_position_reporting_history_tenant_id")]
    [InlineData("ix_position_access_templates_tenant_id")]
    [InlineData("ix_outbox_messages_tenant_id")]
    [InlineData("ix_management_coverage_records_tenant_id")]
    [InlineData("ix_legal_entities_tenant_id")]
    [InlineData("ix_leave_types_tenant_id")]
    [InlineData("ix_leave_policies_tenant_id")]
    [InlineData("ix_leave_balance_audits_tenant_employee_type")]
    [InlineData("ix_external_calendar_connections_tenant_id_user_id")]
    [InlineData("ix_departments_tenant_id")]
    [InlineData("ix_departments_tenant_id_legal_entity_id")]
    [InlineData("ix_conversation_messages_tenant_id")]
    [InlineData("ix_clock_in_policies_tenant_id")]
    [InlineData("ix_clock_in_policies_tenant_id_legal_entity_id")]
    [InlineData("ix_clock_in_late_deduction_rules_tenant_id")]
    [InlineData("ix_clock_in_late_deduction_rules_tenant_id_policy_id")]
    public async Task Duplicate_prefix_indexes_are_dropped(string index)
    {
        (await ScalarAsync<int>($"SELECT COUNT(*) FROM sys.indexes WHERE name = '{index}'")).Should().Be(0);
    }
}

/// <summary>Task 40a: the migration's Down restores the clustered id keys and keeps the linked rows. Own database,
/// because rolling back changes the schema the other checks read.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class TimeSeriesClusteringRollbackTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task The_migration_rolls_back_to_the_clustered_id_keys()
    {
        var seed = await ClusteringSeed.CreateAsync(fixture);
        await using (var context = seed.Database.CreateMigratorContext())
            await context.GetService<IMigrator>().MigrateAsync(ClusteringSeed.MigrationBefore);
        await using var admin = await seed.OpenAdminAsync();

        (await seed.ScalarAsync<string>(admin,
                "SELECT type_desc FROM sys.indexes WHERE object_id = OBJECT_ID('attendance_records') AND is_primary_key = 1"))
            .Should().Be("CLUSTERED");
        (await seed.ScalarAsync<int>(admin, "SELECT COUNT(*) FROM sys.indexes WHERE name = 'ix_departments_tenant_id'"))
            .Should().Be(1);
        (await seed.ScalarAsync<Guid>(admin,
                $"SELECT attendance_record_id FROM attendance_corrections WHERE id = '{seed.Correction}'"))
            .Should().Be(seed.Record);
    }
}
