using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// MTG-12: company blackout days (leave_blackout_periods), under the RLS Tenant rule. A warning only: submission
    /// is never blocked by these rows (policy blackouts in leave_policy_blackout_periods stay the hard block).
    /// </summary>
    public partial class AddLeaveBlackoutPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "leave_blackout_periods",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    legal_entity_ids = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    department_ids = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    leave_type_ids = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_blackout_periods", x => x.id);
                    table.CheckConstraint("ck_leave_blackout_periods_dates", "end_date >= start_date");
                    table.ForeignKey(
                        name: "fk_leave_blackout_periods_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_leave_blackout_periods_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_leave_blackout_periods_created_by_id",
                table: "leave_blackout_periods",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_blackout_periods_tenant_id_start_date_end_date",
                table: "leave_blackout_periods",
                columns: new[] { "tenant_id", "start_date", "end_date" });

            migrationBuilder.Sql(RlsSql.CreatePolicy("leave_blackout_periods", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("leave_blackout_periods"));

            migrationBuilder.DropTable(
                name: "leave_blackout_periods");
        }
    }
}
