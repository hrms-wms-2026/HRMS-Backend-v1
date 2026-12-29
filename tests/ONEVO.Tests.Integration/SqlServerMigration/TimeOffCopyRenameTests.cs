using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace ONEVO.Tests.Integration.SqlServerMigration;

/// <summary>RenameLeaveCopyToTimeOff renames stored product defaults and leaves edited copy alone.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class TimeOffCopyRenameTests(SqlServerFixture fixture)
{
    private const string BeforeRename = "20261223081741_AddShifts";
    private const string Rename = "20261229064106_RenameLeaveCopyToTimeOff";

    [Fact]
    public async Task Renames_default_copy_only()
    {
        var database = await fixture.CreateDatabaseAsync(migrate: false);
        await using var context = database.CreateMigratorContext();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeRename);

        await using var connection = new SqlConnection(database.Admin);
        await connection.OpenAsync();
        await ExecuteAsync(connection, Template("leave_request_approved", "Leave request approved", "Leave approved"));
        await ExecuteAsync(connection, Template("leave_request_rejected", "Our own name", "Sorry, no leave this time"));
        await ExecuteAsync(connection, """
            ALTER TABLE dbo.configuration_templates NOCHECK CONSTRAINT ALL;
            INSERT INTO dbo.configuration_templates
                (id, template_key, template_type, name, version, module_keys_json, payload_json, is_system, is_active, created_by_id, created_at)
            VALUES
                (NEWID(), N'time_off.lk_standard.v1', N'time_off_policy', N'Sri Lanka standard leave', 1, N'["leave"]', N'{"name":"Annual Leave"}', 1, 1, NEWID(), SYSDATETIMEOFFSET()),
                (NEWID(), N'onboarding.standard_offboarding.v1', N'onboarding_checklist', N'Standard offboarding', 1, N'["core_hr"]', N'{"title":"Final settlement (salary, leave, EPF/ETF)"}', 1, 1, NEWID(), SYSDATETIMEOFFSET());
            """);

        await migrator.MigrateAsync(Rename);

        Assert.Equal("Time off request approved|Time off approved|Time off approved", await TemplateAsync(connection, "leave_request_approved"));
        Assert.Equal("Our own name|Sorry, no leave this time|Sorry, no leave this time", await TemplateAsync(connection, "leave_request_rejected"));
        Assert.Equal("On time off", await ScalarAsync(connection, "SELECT label FROM dbo.employment_statuses WHERE code = N'on_leave'"));
        Assert.Equal("""Sri Lanka standard time off|["leave"]|{"name":"Annual Leave"}""", await ScalarAsync(connection,
            "SELECT CONCAT(name, '|', module_keys_json, '|', payload_json) FROM dbo.configuration_templates WHERE template_key = N'time_off.lk_standard.v1'"));
        Assert.Equal("""{"title":"Final settlement (salary, time off, EPF/ETF)"}""", await ScalarAsync(connection,
            "SELECT payload_json FROM dbo.configuration_templates WHERE template_key = N'onboarding.standard_offboarding.v1'"));

        await migrator.MigrateAsync(BeforeRename);

        Assert.Equal("Leave request approved|Leave approved|Leave approved", await TemplateAsync(connection, "leave_request_approved"));
        Assert.Equal("On Leave", await ScalarAsync(connection, "SELECT label FROM dbo.employment_statuses WHERE code = N'on_leave'"));
    }

    private static string Template(string code, string name, string title) => $"""
        DECLARE @id uniqueidentifier = NEWID();
        INSERT INTO dbo.notification_templates
            (id, code, event_key, name, locale, in_app_title_template, in_app_body_template, in_app_enabled, mail_enabled, created_at)
        VALUES (@id, N'{code}', N'{code}', N'{name}', N'en', N'{title}', N'body', 1, 0, SYSDATETIMEOFFSET());
        INSERT INTO dbo.notification_template_versions
            (id, template_id, version, revision, status, in_app_title, in_app_body, action_key, created_at)
        VALUES (NEWID(), @id, 1, 1, N'published', N'{title}', N'body', N'open_related', SYSDATETIMEOFFSET());
        """;

    private static Task<string?> TemplateAsync(SqlConnection connection, string code) => ScalarAsync(connection, $"""
        SELECT CONCAT(t.name, '|', t.in_app_title_template, '|', v.in_app_title)
        FROM dbo.notification_templates t JOIN dbo.notification_template_versions v ON v.template_id = t.id
        WHERE t.code = N'{code}'
        """);

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string?)await command.ExecuteScalarAsync();
    }
}
