using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// SEC-00 finding 6 (DEC-266, DEC-267): the API checks at startup that every registered tenant table has an enabled,
    /// schema-bound security policy. crownus_app cannot see policy metadata and gets no right on schema rls, so it asks
    /// this fixed, read-only procedure instead. The procedure runs as crownus_rls_check_owner, a user with no login
    /// (ops/sqlserver/bootstrap-logins.sql) whose only rights are VIEW DEFINITION on schemas rls and dbo
    /// (ops/sqlserver/post-migration-grants.sql). It returns table names only, never row data.
    /// </summary>
    public partial class AddRlsCoverageCheckProcedure : Migration
    {
        /// <summary>Error raised when the owner cannot see the rls schema: the grants step has not run.</summary>
        public const int GrantsMissingError = 50267;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE SCHEMA security_internal;");
            migrationBuilder.Sql("""
                CREATE PROCEDURE security_internal.rls_uncovered_tables
                    @tables nvarchar(max)
                WITH EXECUTE AS N'crownus_rls_check_owner'
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF HAS_PERMS_BY_NAME(N'rls', N'SCHEMA', N'VIEW DEFINITION') <> 1
                        THROW 50267, N'crownus_rls_check_owner cannot view schema rls: run ops/sqlserver/post-migration-grants.sql.', 1;

                    -- Only tables that exist: the registry may name a table a later migration creates.
                    SELECT t.name
                    FROM sys.tables t
                    JOIN STRING_SPLIT(@tables, N',') r ON r.value = t.name
                    WHERE t.schema_id = SCHEMA_ID(N'dbo')
                      AND (NOT EXISTS (SELECT 1 FROM sys.security_predicates sp
                                       JOIN sys.security_policies p ON p.object_id = sp.object_id
                                       WHERE sp.target_object_id = t.object_id AND sp.predicate_type = 0
                                         AND p.is_enabled = 1 AND p.is_schema_bound = 1)
                        OR NOT EXISTS (SELECT 1 FROM sys.security_predicates sp
                                       JOIN sys.security_policies p ON p.object_id = sp.object_id
                                       WHERE sp.target_object_id = t.object_id AND sp.predicate_type = 1
                                         AND p.is_enabled = 1 AND p.is_schema_bound = 1))
                    ORDER BY t.name;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP PROCEDURE security_internal.rls_uncovered_tables;");
            migrationBuilder.Sql("DROP SCHEMA security_internal;");
        }
    }
}
