using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// Activity Monitoring was in the module catalog twice, both named "Activity Monitoring":
    /// "activity_monitoring" (reference data) and "monitoring" (ModuleCatalogSeeder, which owned the
    /// features and the monitoring:* permission ownership). Plans, tenant subscriptions, the
    /// monitoring:* permission rows, the activity:read:self auto-grant, the tray presence check and the
    /// web app all use "activity_monitoring", but the monitoring_policy and app_allowlist templates
    /// required "monitoring", which no tenant has, so applying them always failed.
    ///
    /// This folds "monitoring" into "activity_monitoring": features, integration links, price history
    /// and permission ownership move over, the "monitoring" row goes, and any module list still holding
    /// "monitoring" gets "activity_monitoring" instead (order kept, no duplicate). A tenant that had only
    /// "monitoring" selected had no working monitoring before, because nothing checks that key; after
    /// this it has the module it was sold.
    ///
    /// The starter plan's seed data changed the same way; the model snapshot carries that, but the
    /// generated UpdateData is replaced by the targeted rewrite below so admin edits to the plan's
    /// module list are kept. tenant_subscriptions is under tenant RLS (applies to every login on SQL
    /// Server), so the updates run in the 'admin' tenant context mode.
    /// </summary>
    public partial class MergeMonitoringModuleIntoActivityMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC sp_set_session_context N'app.tenant_context_mode', N'admin';

                IF EXISTS (SELECT 1 FROM dbo.module_catalog WHERE module_key = N'monitoring')
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM dbo.module_catalog WHERE module_key = N'activity_monitoring')
                        INSERT INTO dbo.module_catalog
                            (module_key, name, pillar, phase, pricing_unit, pricing_reference, storage_reference,
                             ai_token_reference, is_ai_enabled, is_storage_consuming, is_active, created_at, updated_at)
                        SELECT N'activity_monitoring', name, pillar, phase, pricing_unit, pricing_reference, storage_reference,
                               ai_token_reference, is_ai_enabled, is_storage_consuming, is_active, created_at, SYSDATETIMEOFFSET()
                        FROM dbo.module_catalog
                        WHERE module_key = N'monitoring';

                    UPDATE dbo.module_features SET module_key = N'activity_monitoring' WHERE module_key = N'monitoring';
                    UPDATE dbo.module_catalog_price_history SET module_key = N'activity_monitoring' WHERE module_key = N'monitoring';
                    UPDATE dbo.module_permission_ownership SET module_key = N'activity_monitoring' WHERE module_key = N'monitoring';

                    -- (module_key, integration_key) is the key: move links the target lacks, drop the rest.
                    UPDATE l SET module_key = N'activity_monitoring'
                    FROM dbo.module_integration_links l
                    WHERE l.module_key = N'monitoring'
                      AND NOT EXISTS (SELECT 1 FROM dbo.module_integration_links t
                                      WHERE t.module_key = N'activity_monitoring' AND t.integration_key = l.integration_key);
                    DELETE FROM dbo.module_integration_links WHERE module_key = N'monitoring';

                    DELETE FROM dbo.module_catalog WHERE module_key = N'monitoring';
                END;
                """);

            // Module lists: swap "monitoring" for "activity_monitoring", keep the original order, drop a repeat.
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
                            SELECT CASE j.value WHEN N'monitoring' THEN N'activity_monitoring' ELSE j.value END AS module_key,
                                   MIN(CAST(j.[key] AS int)) AS first_position
                            FROM OPENJSON(t.{column}) j
                            GROUP BY CASE j.value WHEN N'monitoring' THEN N'activity_monitoring' ELSE j.value END
                        ) x)
                    FROM dbo.{table} t
                    WHERE t.{column} LIKE N'%"monitoring"%' AND ISJSON(t.{column}) = 1;
                    """);
            }

            migrationBuilder.Sql("EXEC sp_set_session_context N'app.tenant_context_mode', NULL;");
        }

        /// <summary>Not reversed: restoring a second "monitoring" module would bring back the duplicate
        /// checkbox and the template check no tenant can pass.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
