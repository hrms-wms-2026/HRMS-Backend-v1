using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// SEC-00 finding 3 (DEC-269): admin credentials, sessions, roles, platform audit and payment gateway rows were
    /// readable in tenant mode, so only application code kept a tenant request away from them. Each table in
    /// RlsTableRegistry.PlatformTables now gets a policy that allows admin and system mode only.
    /// </summary>
    public partial class AddPlatformTablePolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.CreatePlatformAdminFunction());
            foreach (var table in RlsTableRegistry.PlatformTables)
            {
                migrationBuilder.Sql(RlsSql.CreatePlatformPolicy(table));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in RlsTableRegistry.PlatformTables)
            {
                migrationBuilder.Sql(RlsSql.DropPolicy(table));
            }

            migrationBuilder.Sql("DROP FUNCTION rls.fn_platform_admin;");
        }
    }
}
