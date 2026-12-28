using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddClockInRequired : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "clock_in_required",
                table: "tenant_work_modes",
                type: "bit",
                nullable: false,
                // Everyone on an existing work mode keeps clocking in.
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "clock_in_exemptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_in_exemptions", x => x.id);
                    table.ForeignKey(
                        name: "fk_clock_in_exemptions_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_clock_in_exemptions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_clock_in_exemptions_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_clock_in_exemptions_created_by_user_id",
                table: "clock_in_exemptions",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_in_exemptions_employee_id",
                table: "clock_in_exemptions",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ux_clock_in_exemptions_tenant_employee_starts_on",
                table: "clock_in_exemptions",
                columns: new[] { "tenant_id", "employee_id", "starts_on" },
                unique: true);

            migrationBuilder.Sql(RlsSql.CreatePolicy("clock_in_exemptions", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("clock_in_exemptions"));

            migrationBuilder.DropTable(
                name: "clock_in_exemptions");

            migrationBuilder.DropColumn(
                name: "clock_in_required",
                table: "tenant_work_modes");
        }
    }
}
