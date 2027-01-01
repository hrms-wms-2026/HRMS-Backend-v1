using System.Data;
using Microsoft.Data.SqlClient;
using ONEVO.Infrastructure.Persistence.Rls;

namespace ONEVO.Infrastructure.Configuration;

/// <summary>
/// Tenant isolation depends on these settings, so the API refuses to start without them. In
/// particular MAXDOP = 1 keeps plans serial, because SESSION_CONTEXT can return wrong results in a
/// parallel plan on a reused session. See ops/sqlserver/README.md.
/// </summary>
public static class DatabaseSettingsStartupValidator
{
    private const string RequiredCollation = "Latin1_General_100_CS_AS_SC";

    public static async Task ValidateAsync(string connectionString, CancellationToken ct)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT CAST(value AS int) FROM sys.database_scoped_configurations WHERE name = 'MAXDOP'),
                (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE database_id = DB_ID()),
                CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128)),
                IS_ROLEMEMBER('db_owner'),
                HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'ALTER ANY SECURITY POLICY')
            """;
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);

        Require(reader.GetInt32(0) == 1, "database-scoped MAXDOP must be 1");
        Require(reader.GetBoolean(1), "READ_COMMITTED_SNAPSHOT must be ON");
        Require(reader.GetString(2) == RequiredCollation, $"the database collation must be {RequiredCollation}");
        Require(reader.GetInt32(3) != 1, "the app login must not be db_owner");
        Require(reader.GetInt32(4) != 1, "the app login must not hold ALTER ANY SECURITY POLICY");
    }

    /// <summary>Append-only audit tables: the grants script DENYs UPDATE and DELETE on them to the app login.</summary>
    public static IReadOnlyList<string> AppendOnlyAuditTables { get; } =
        ["platform_audit_logs", "audit_logs", "platform_auth_events", "billing_audit_logs"];

    /// <summary>
    /// SEC-00 finding 6 (DEC-266, DEC-267). Runs after migrations, because a pending migration may create a registered
    /// table together with its policy.
    /// <list type="bullet">
    /// <item>Refuses to start when a registered table that exists has no enabled, schema-bound security policy with
    /// both a filter and a block predicate: a policy switched off during maintenance would otherwise leave the API
    /// running without tenant isolation. The app login cannot see policy metadata, so it asks
    /// <c>security_internal.rls_uncovered_tables</c>.</item>
    /// <item>Refuses to start when the app login can UPDATE or DELETE an append-only audit table.</item>
    /// </list>
    /// A missing grants step (ops/sqlserver/post-migration-grants.sql) is refused too, except in Development, where it
    /// is only a warning: a local database migrated on start has no grants until setup-local-db.ps1 runs.
    /// </summary>
    public static async Task ValidateRowLevelSecurityAsync(
        string connectionString, string environmentName, CancellationToken ct)
    {
        var development = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);

        IReadOnlyList<string> unprotected;
        try
        {
            unprotected = await FindTablesWithoutPolicyAsync(
                connection, RlsTableRegistry.Tables.Keys.Concat(RlsTableRegistry.PlatformTables), ct);
        }
        catch (SqlException ex) when (ex.Number is MissingProcedureError or PermissionDeniedError or GrantsMissingError)
        {
            WarnOrRefuse(development,
                "the RLS policy check cannot run (" + ex.Message.TrimEnd('.') + "); run ops/sqlserver/post-migration-grants.sql");
            unprotected = [];
        }

        Require(unprotected.Count == 0,
            "these tables have no enabled, schema-bound security policy with a filter and a block predicate: "
                + string.Join(", ", unprotected));

        var writable = await FindWritableAuditTablesAsync(connection, ct);
        if (writable.Count > 0)
        {
            WarnOrRefuse(development,
                "the app login can UPDATE or DELETE these append-only audit tables (run "
                    + "ops/sqlserver/post-migration-grants.sql): " + string.Join(", ", writable));
        }
    }

    private const int MissingProcedureError = 2812;
    private const int PermissionDeniedError = 229;
    // Raised by security_internal.rls_uncovered_tables (migration AddRlsCoverageCheckProcedure).
    private const int GrantsMissingError = 50267;

    private static void WarnOrRefuse(bool development, string rule)
    {
        if (development)
        {
            Console.WriteLine($"[RLS] WARNING: {rule}.");
            return;
        }

        Require(false, rule);
    }

    private static async Task<IReadOnlyList<string>> FindTablesWithoutPolicyAsync(
        SqlConnection connection, IEnumerable<string> tables, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = "security_internal.rls_uncovered_tables";
        command.Parameters.Add(new SqlParameter("tables", SqlDbType.NVarChar, -1) { Value = string.Join(',', tables) });
        return await ReadNamesAsync(command, ct);
    }

    private static async Task<IReadOnlyList<string>> FindWritableAuditTablesAsync(
        SqlConnection connection, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.value
            FROM STRING_SPLIT(@tables, N',') r
            WHERE OBJECT_ID(N'dbo.' + r.value) IS NOT NULL
              AND (HAS_PERMS_BY_NAME(N'dbo.' + r.value, N'OBJECT', N'UPDATE') = 1
                OR HAS_PERMS_BY_NAME(N'dbo.' + r.value, N'OBJECT', N'DELETE') = 1)
            ORDER BY r.value
            """;
        command.Parameters.Add(new SqlParameter("tables", SqlDbType.NVarChar, -1)
        {
            Value = string.Join(',', AppendOnlyAuditTables),
        });
        return await ReadNamesAsync(command, ct);
    }

    private static async Task<IReadOnlyList<string>> ReadNamesAsync(SqlCommand command, CancellationToken ct)
    {
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            names.Add(reader.GetString(0));
        return names;
    }

    private static void Require(bool condition, string rule)
    {
        if (!condition)
        {
            throw new InvalidOperationException(
                $"Database settings are unsafe for tenant isolation: {rule}. See ops/sqlserver/README.md.");
        }
    }
}
