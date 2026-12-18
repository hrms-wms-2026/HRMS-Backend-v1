using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// Time Off had two module keys. The module catalog called it "time_off", but subscription plans,
    /// tenant subscriptions, the leave:* permissions every Time Off endpoint checks, the leave:read-own
    /// auto-grant and the web app's nav all use "leave". Saving a plan validates its keys against the
    /// catalog, so any plan holding "leave" failed with "Unknown module keys: leave", and the
    /// time_off_policy template check looked for a "time_off" module no tenant has.
    ///
    /// This makes "leave" the catalog key (the name stays "Time Off"): the catalog row moves to
    /// "leave" with its features, integration links and price history; the ownership rows of the
    /// time_off:* permissions, which no endpoint checks, are dropped (ModuleCatalogSeeder now owns the
    /// leave:* permissions under "leave"); and any module list still holding "time_off" gets "leave"
    /// instead, without duplicating it.
    ///
    /// tenant_subscriptions is under tenant RLS, which applies to every login on SQL Server, so the
    /// updates run in the 'admin' tenant context mode - without it they would see no rows.
    /// Safe to run on a database where the seeder already added a "leave" row: the copy is skipped and
    /// the children still move.
    /// </summary>
    public partial class RenameTimeOffModuleKeyToLeave : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC sp_set_session_context N'app.tenant_context_mode', N'admin';

                IF EXISTS (SELECT 1 FROM dbo.module_catalog WHERE module_key = N'time_off')
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM dbo.module_catalog WHERE module_key = N'leave')
                        INSERT INTO dbo.module_catalog
                            (module_key, name, pillar, phase, pricing_unit, pricing_reference, storage_reference,
                             ai_token_reference, is_ai_enabled, is_storage_consuming, is_active, created_at, updated_at)
                        SELECT N'leave', name, pillar, phase, pricing_unit, pricing_reference, storage_reference,
                               ai_token_reference, is_ai_enabled, is_storage_consuming, is_active, created_at, SYSDATETIMEOFFSET()
                        FROM dbo.module_catalog
                        WHERE module_key = N'time_off';

                    UPDATE dbo.module_features SET module_key = N'leave' WHERE module_key = N'time_off';
                    UPDATE dbo.module_integration_links SET module_key = N'leave' WHERE module_key = N'time_off';
                    UPDATE dbo.module_catalog_price_history SET module_key = N'leave' WHERE module_key = N'time_off';
                    DELETE FROM dbo.module_permission_ownership WHERE module_key = N'time_off';
                    DELETE FROM dbo.module_catalog WHERE module_key = N'time_off';
                END;
                """);

            // Module lists: swap "time_off" for "leave", keep the original order, drop a repeat.
            foreach (var (table, column) in new[]
            {
                ("subscription_plans", "included_modules_json"),
                ("tenant_subscriptions", "selected_modules"),
                ("role_templates", "module_keys_json"),
                ("configuration_templates", "module_keys_json"),
            })
            {
                migrationBuilder.Sql($"""
                    UPDATE t
                    SET {column} = (
                        SELECT N'[' + STRING_AGG(N'"' + STRING_ESCAPE(x.module_key, 'json') + N'"', N',')
                                      WITHIN GROUP (ORDER BY x.first_position) + N']'
                        FROM (
                            SELECT CASE j.value WHEN N'time_off' THEN N'leave' ELSE j.value END AS module_key,
                                   MIN(CAST(j.[key] AS int)) AS first_position
                            FROM OPENJSON(t.{column}) j
                            GROUP BY CASE j.value WHEN N'time_off' THEN N'leave' ELSE j.value END
                        ) x)
                    FROM dbo.{table} t
                    WHERE t.{column} LIKE N'%"time[_]off"%' AND ISJSON(t.{column}) = 1;
                    """);
            }

            migrationBuilder.Sql("EXEC sp_set_session_context N'app.tenant_context_mode', NULL;");
        }

        /// <summary>Not reversed: going back to "time_off" would bring back the broken plan save and
        /// template check, and a module list cannot tell a moved "time_off" from a "leave" it already had.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
