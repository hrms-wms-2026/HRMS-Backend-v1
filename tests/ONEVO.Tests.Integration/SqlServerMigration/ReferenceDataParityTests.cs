using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Tests.Integration.Support;
using Xunit;
using Xunit.Abstractions;

namespace ONEVO.Tests.Integration.SqlServerMigration;

/// <summary>
/// An empty database booted in Production must hold the same reference data PostgreSQL did
/// (docs/reports/database/2026-11-07-postgres-reference-data.json).
/// </summary>
// Sets process-wide environment variables (Program.cs reads them before ConfigureWebHost runs),
// so it shares the WebApplicationFactory collection with every other test that does; its own
// SqlServerFixture comes as a class fixture.
[Collection(WebApplicationFactoryCollection.Name)]
public sealed class ReferenceDataParityTests(SqlServerFixture fixture, ITestOutputHelper output)
    : IClassFixture<SqlServerFixture>
{
    private static readonly string[] Settings =
    [
        "ASPNETCORE_ENVIRONMENT", "ConnectionStrings__DefaultConnection", "ConnectionStrings__MigrationConnection",
        "Encryption__MasterKey", "Jwt__Secret", "Jwt__TenantIssuer", "Jwt__TenantAudience",
        "TrayApp__Jwt__SigningKeys__0__Kid", "TrayApp__Jwt__SigningKeys__0__PrivateKeyPem", "TrayApp__Jwt__ActiveKid",
        "DevAdmin__Email", "DevAdmin__Password", "PlatformBootstrap__SuperAdminEmail",
        "PlatformBootstrap__SuperAdminFullName", "Tenancy__RootDomain", "AwsRekognition__Region",
        "AwsRekognition__LivenessRoleArn", "Urls__AppBaseUrl", "Urls__AdminConsoleBaseUrl", "Email__FromAddress",
        "AllowedOrigins__0", "AllowedOrigins__1", "BackgroundJobs__Enabled",
    ];

    // Generated on each run, or set from this test's configuration.
    private static bool IsGenerated(string column)
        => column is "id" or "created_by_id" or "updated_by_id" or "email" or "full_name"
            || column.EndsWith("_at", StringComparison.Ordinal)
            || column.EndsWith("_id", StringComparison.Ordinal);

    [Fact]
    public async Task ProductionBoot_MatchesPostgresReferenceData()
    {
        var database = await fixture.CreateDatabaseAsync();
        var previous = Settings.ToDictionary(key => key, Environment.GetEnvironmentVariable);
        try
        {
            Apply(database);
            await using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
            using var client = factory.CreateClient();
            var health = await client.GetAsync("/health");
            Assert.True(health.IsSuccessStatusCode, $"Health endpoint returned {health.StatusCode}");

            await WaitForRowCountsToSettleAsync(database);
            var differences = await CompareAsync(database);
            foreach (var difference in differences)
            {
                output.WriteLine(difference);
            }

            Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        }
        finally
        {
            foreach (var (key, value) in previous)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    private static void Apply(TestDatabase database)
    {
        var values = new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["ConnectionStrings__DefaultConnection"] = database.App,
            ["ConnectionStrings__MigrationConnection"] = database.Migrator,
            ["Encryption__MasterKey"] = "reference-parity-test-master-key-32-chars!!",
            ["Jwt__Secret"] = "reference-parity-test-jwt-secret-32-chars!!",
            ["Jwt__TenantIssuer"] = "crownus-api",
            ["Jwt__TenantAudience"] = "crownus-api",
            // Production needs a real ES256 key (SEC-15). Generated per run, with newlines escaped
            // the way an environment variable carries them.
            ["TrayApp__Jwt__SigningKeys__0__Kid"] = "reference-parity",
            ["TrayApp__Jwt__SigningKeys__0__PrivateKeyPem"] = NewEscapedP256Pem(),
            ["TrayApp__Jwt__ActiveKid"] = "reference-parity",
            ["DevAdmin__Email"] = "test_admin@onevo.dev",
            ["DevAdmin__Password"] = "test_password_123",
            ["PlatformBootstrap__SuperAdminEmail"] = "test_admin@onevo.dev",
            ["PlatformBootstrap__SuperAdminFullName"] = "Parity Test Admin",
            // Production refuses local hosts and empty URLs (DeploymentConfigurationValidator). The
            // host is never contacted: /health answers on any host.
            ["Tenancy__RootDomain"] = "crownus-parity-test.com",
            ["Urls__AppBaseUrl"] = "https://crownus-parity-test.com",
            ["Urls__AdminConsoleBaseUrl"] = "https://admin.crownus-parity-test.com",
            ["Email__FromAddress"] = "no-reply@crownus-parity-test.com",
            // A developer's .env may hold local http origins at these indexes; process values win over it.
            ["AllowedOrigins__0"] = "https://tools.crownus-parity-test.com",
            ["AllowedOrigins__1"] = "https://tools2.crownus-parity-test.com",
            // Compare what the boot seeds, not what recurring jobs write while it runs (job_leases rows, task 13).
            ["BackgroundJobs__Enabled"] = "false",
            ["AwsRekognition__Region"] = "us-east-1",
            ["AwsRekognition__LivenessRoleArn"] = "arn:aws:iam::000000000000:role/test",
        };
        foreach (var (key, value) in values)
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }

    private static string NewEscapedP256Pem()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return key.ExportPkcs8PrivateKeyPem().Replace("\r\n", "\n").Replace("\n", "\\n");
    }

    private static async Task<SqlConnection> OpenAdminAsync(TestDatabase database)
    {
        var connection = new SqlConnection(database.Admin);
        await connection.OpenAsync();
        await using var command = TenantRlsInterceptor.SetTenantCommand(connection, string.Empty, "admin");
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    private static async Task<List<string>> ListTablesAsync(SqlConnection connection)
    {
        var tables = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sys.tables WHERE name <> '__EFMigrationsHistory' ORDER BY name";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    private static async Task<long> TotalRowsAsync(SqlConnection connection)
    {
        long total = 0;
        foreach (var table in await ListTablesAsync(connection))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT_BIG(*) FROM [{table}]";
            total += (long)(await command.ExecuteScalarAsync())!;
        }

        return total;
    }

    private static async Task WaitForRowCountsToSettleAsync(TestDatabase database)
    {
        long previous = -1;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await using var connection = await OpenAdminAsync(database);
            var total = await TotalRowsAsync(connection);
            if (total == previous && total > 0)
            {
                return;
            }

            previous = total;
            await Task.Delay(TimeSpan.FromSeconds(5));
        }

        throw new TimeoutException("Row counts did not settle after the Production boot.");
    }

    private static async Task<List<string>> CompareAsync(TestDatabase database)
    {
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(
            FindRepoRoot(), "docs", "reports", "database", "2026-11-07-postgres-reference-data.json")))!.AsObject();
        var differences = new List<string>();
        await using var connection = await OpenAdminAsync(database);
        var postBaselineTemplateIds = await ReadPostBaselineTemplateIdsAsync(connection);
        foreach (var table in await ListTablesAsync(connection))
        {
            var actual = (await ReadRowsAsync(connection, table))
                .Where(row => !IsAddedAfterBaseline(table, row, postBaselineTemplateIds))
                .ToList();
            var wanted = ApplyChangesAfterBaseline(table,
                expected[table]?["rows"]?.AsArray().Select(row => row!.AsObject()).ToList() ?? []);
            if (actual.Count != wanted.Count)
            {
                differences.Add($"{table}: {actual.Count} rows, expected {wanted.Count}");
                continue;
            }

            var columns = wanted.FirstOrDefault()?.Select(pair => pair.Key).Where(c => !IsGenerated(c)).ToList() ?? [];
            var left = wanted.Select(row => Canonical(row, columns)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var right = actual.Select(row => Canonical(row, columns)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var mismatch = left.Zip(right).FirstOrDefault(pair => pair.First != pair.Second);
            if (mismatch != default)
            {
                differences.Add($"{table}: row differs{Environment.NewLine}  postgres:  {Cut(mismatch.First)}" +
                    $"{Environment.NewLine}  sqlserver: {Cut(mismatch.Second)}");
            }
        }

        return differences;
    }

    // Reference rows seeded for features built after the SQL Server baseline. They are not on PostgreSQL by
    // design. Add a permission code here in the same change that seeds it.
    private static readonly string[] PermissionCodesAddedAfterBaseline =
    [
        "support:manage", // 20261112072239_AddPlatformSupport
    ];

    // Notification templates seeded at startup for features built after the baseline. Their first published
    // version rows are excluded through template_id, which the versions table carries instead of the code.
    private static readonly string[] NotificationTemplateCodesAddedAfterBaseline =
    [
        "support_ticket_replied", // 20261112072239_AddPlatformSupport
        "support_ticket_status_changed", // 20261112072239_AddPlatformSupport
        "leave_request_submitted", // NotificationTemplateSeeder (bell items for Inbox approvals)
        "onboarding_position_approval_requested", // NotificationTemplateSeeder (bell items for Inbox approvals)
        "onboarding_seat_increase_requested", // NotificationTemplateSeeder (bell items for Inbox approvals)
        "employee_work_schedule_changed", // NotificationTemplateSeeder (employee work schedule override)
        "conversation_message_received", // NotificationTemplateSeeder (tray alerts for chat messages)
        "attendance_clock_out_entered", // NotificationTemplateSeeder (approver enters a missed clock-out)
        "worked_time_off_reviewed", // NotificationTemplateSeeder (approver decides on work during time off)
        "time_off_informed", // NotificationTemplateSeeder (colleagues told that someone is away)
        "time_off_informed_changed", // NotificationTemplateSeeder (the same colleagues told about a change)
        "time_off_cover_asked", // NotificationTemplateSeeder (a colleague asked to cover tasks)
        "time_off_cover_updated", // NotificationTemplateSeeder (an answer or a change to that cover)
    ];

    // Provider cards (platform_providers.provider_key) seeded for integrations added after the baseline.
    private static readonly string[] PlatformProviderKeysAddedAfterBaseline =
    [
        "brevo", // 20261123122014_AddBrevoEmailProvider
    ];

    private static readonly string[] ConfigurationTemplateKeysAddedAfterBaseline =
    [
        "time_off.lk_standard.v1",             // SystemConfigurationTemplateSeeder (MTG-02)
        "onboarding.standard_offboarding.v1",  // SystemConfigurationTemplateSeeder (MTG-07)
    ];

    // Module keys renamed or folded after the baseline (20261203100344_RenameTimeOffModuleKeyToLeave,
    // 20261203101444_MergeMonitoringModuleIntoActivityMonitoring, with ModuleCatalogSeeder updated to
    // match). The snapshot rows are rewritten the same way before comparing.
    private static readonly Dictionary<string, string> ModuleKeysChangedAfterBaseline = new(StringComparer.Ordinal)
    {
        ["time_off"] = "leave",
        ["monitoring"] = "activity_monitoring",
    };

    // "leave" owns the leave:* codes the Time Off endpoints check, not the old time_off:* codes.
    private static readonly string[] LeavePermissionCodesOwnedAfterBaseline =
        ["leave:read", "leave:read-team", "leave:create", "leave:approve", "leave:manage"];

    // Wording changed from "leave" to "time off" after the baseline (RenameLeaveCopyToTimeOff, with the seeders
    // updated to match). A baseline cell holding exactly the old text is rewritten before comparing.
    private static readonly Dictionary<string, string> CopyChangedAfterBaseline = new(StringComparer.Ordinal)
    {
        ["On Leave"] = "On time off",
        ["Leave approved"] = "Time off approved",
        ["Leave rejected"] = "Time off rejected",
        ["Leave cancelled"] = "Time off cancelled",
        ["Leave cancelled by HR"] = "Time off cancelled by HR",
        ["Leave partially cancelled"] = "Time off partially cancelled",
        ["Leave decision undone"] = "Time off decision undone",
        ["Leave approval required"] = "Time off approval required",
        ["Leave request approved"] = "Time off request approved",
        ["Leave request rejected"] = "Time off request rejected",
        ["Leave request next approval required"] = "Time off request next approval required",
        ["Leave request cancelled by employee"] = "Time off request cancelled by employee",
        ["Leave request cancelled by hr"] = "Time off request cancelled by hr",
        ["Leave request partially cancelled"] = "Time off request partially cancelled",
        ["Leave request decision undone"] = "Time off request decision undone",
        ["View leave records for all employees in scope."] = "View time off records for all employees in scope.",
        ["View leave records for direct reports only."] = "View time off records for direct reports only.",
        ["Apply for leave on behalf of others."] = "Apply for time off on behalf of others.",
        ["Approve or reject leave requests."] = "Approve or reject time off requests.",
        ["Manage leave types, policies, balances."] = "Manage time off types, policies, balances.",
        ["Core HR operations: employees, leave, and attendance (read-focused)."] = "Core HR operations: employees, time off, and attendance (read-focused).",
    };

    private static List<JsonObject> ApplyChangesAfterBaseline(string table, List<JsonObject> rows)
    {
        rows = rows.Select(RenameCopy).ToList();
        switch (table)
        {
            case "module_catalog":
                return rows
                    // "monitoring" folded into the existing "activity_monitoring" row, which the seeder
                    // now prices per employee; "time_off" is renamed in place.
                    .Where(row => (string?)row["module_key"] != "monitoring")
                    .Select(row => (string?)row["module_key"] switch
                    {
                        "time_off" => With(row, "module_key", "leave"),
                        "activity_monitoring" => With(row, "pricing_unit", "per_employee"),
                        _ => row,
                    })
                    .ToList();
            case "module_features":
                return rows.Select(RenameModuleKey).ToList();
            case "module_permission_ownership":
                var owned = rows
                    .Where(row => (string?)row["module_key"] != "time_off")
                    .Select(RenameModuleKey)
                    .ToList();
                owned.AddRange(LeavePermissionCodesOwnedAfterBaseline.Select(code => new JsonObject
                {
                    ["module_key"] = "leave",
                    ["permission_code"] = code,
                    ["is_default_permission"] = true,
                }));
                return owned;
            default:
                return rows;
        }

        static JsonObject RenameCopy(JsonObject row)
        {
            foreach (var (column, value) in row.ToList())
            {
                if (value is JsonValue cell && cell.TryGetValue<string>(out var text)
                    && CopyChangedAfterBaseline.TryGetValue(text, out var renamed))
                {
                    row = With(row, column, renamed);
                }
            }

            return row;
        }

        static JsonObject RenameModuleKey(JsonObject row) =>
            ModuleKeysChangedAfterBaseline.TryGetValue((string?)row["module_key"] ?? string.Empty, out var newKey)
                ? With(row, "module_key", newKey)
                : row;

        static JsonObject With(JsonObject row, string column, string value)
        {
            var copy = row.DeepClone().AsObject();
            copy[column] = value;
            return copy;
        }
    }

    private static bool IsAddedAfterBaseline(string table, JsonObject row, IReadOnlySet<string> postBaselineTemplateIds) =>
        table switch
        {
            "permissions" => PermissionCodesAddedAfterBaseline.Contains((string?)row["code"]),
            "module_permission_ownership" => PermissionCodesAddedAfterBaseline.Contains((string?)row["permission_code"]),
            "notification_templates" => NotificationTemplateCodesAddedAfterBaseline.Contains((string?)row["code"]),
            "notification_template_versions" => postBaselineTemplateIds.Contains(row["template_id"]?.ToString() ?? string.Empty),
            "platform_providers" => PlatformProviderKeysAddedAfterBaseline.Contains((string?)row["provider_key"]),
            "configuration_templates" => ConfigurationTemplateKeysAddedAfterBaseline.Contains((string?)row["template_key"]),
            _ => false,
        };

    private static async Task<IReadOnlySet<string>> ReadPostBaselineTemplateIdsAsync(SqlConnection connection)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await ReadRowsAsync(connection, "notification_templates"))
        {
            if (NotificationTemplateCodesAddedAfterBaseline.Contains((string?)row["code"]))
            {
                ids.Add(row["id"]?.ToString() ?? string.Empty);
            }
        }

        return ids;
    }

    private static string Cut(string value) => value.Length > 600 ? value[..600] : value;

    private static async Task<List<JsonObject>> ReadRowsAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT (SELECT * FROM [{table}] FOR JSON PATH, INCLUDE_NULL_VALUES)";
        command.CommandTimeout = 120;
        var json = await command.ExecuteScalarAsync() as string;
        return json is null ? [] : JsonNode.Parse(json)!.AsArray().Select(row => row!.AsObject()).ToList();
    }

    private static string Canonical(JsonObject row, IEnumerable<string> columns)
        => string.Join("|", columns.Select(column => $"{column}={Value(row[column])}"));

    // jsonb arrives as nested JSON from Postgres and as text from SQL Server; numbers may differ in scale.
    private static string Value(JsonNode? node)
    {
        if (node is null)
        {
            return "null";
        }

        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            var trimmed = text.TrimStart();
            if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            {
                try
                {
                    return Sorted(JsonNode.Parse(text)!);
                }
                catch (JsonException)
                {
                    return text;
                }
            }

            return text;
        }

        if (node is JsonValue number && number.TryGetValue<decimal>(out var parsed))
        {
            return parsed.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
        }

        return Sorted(node);
    }

    private static string Sorted(JsonNode node) => node switch
    {
        JsonObject obj => "{" + string.Join(",", obj.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}:{(p.Value is null ? "null" : Sorted(p.Value))}")) + "}",
        JsonArray array => "[" + string.Join(",", array.Select(item => item is null ? "null" : Sorted(item))) + "]",
        _ => node.ToJsonString(),
    };

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        // A git worktree has a .git file instead of a .git directory.
        while (directory is not null && !Path.Exists(Path.Combine(directory.FullName, ".git")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
