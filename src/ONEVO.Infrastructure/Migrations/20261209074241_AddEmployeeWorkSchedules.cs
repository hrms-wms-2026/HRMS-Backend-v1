using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeWorkSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "employee_work_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    uses_company_default = table.Column<bool>(type: "bit", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time", nullable: true),
                    end_time = table.Column<TimeOnly>(type: "time", nullable: true),
                    break_minutes = table.Column<int>(type: "int", nullable: true),
                    working_days = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_work_schedules", x => x.id);
                    table.ForeignKey(
                        name: "fk_employee_work_schedules_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_employee_work_schedules_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_employee_work_schedules_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_employee_work_schedules_created_by_user_id",
                table: "employee_work_schedules",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_work_schedules_employee_id",
                table: "employee_work_schedules",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ux_employee_work_schedules_tenant_employee_effective_from",
                table: "employee_work_schedules",
                columns: new[] { "tenant_id", "employee_id", "effective_from" },
                unique: true);

            migrationBuilder.Sql(RlsSql.CreatePolicy("employee_work_schedules", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("employee_work_schedules"));

            migrationBuilder.DropTable(
                name: "employee_work_schedules");
        }
    }
}
