using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddShifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "shift_id",
                table: "employee_work_schedules",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "shift_assignment_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    before_text = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    after_text = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                    details = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    changed_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shift_assignment_changes", x => x.id);
                    table.CheckConstraint("ck_shift_assignment_changes_kind", "kind IN ('regular', 'temporary', 'day', 'times')");
                    table.ForeignKey(
                        name: "fk_shift_assignment_changes_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_shift_assignment_changes_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_shift_assignment_changes_users_changed_by_user_id",
                        column: x => x.changed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "shifts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    legal_entity_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    colour = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shifts", x => x.id);
                    table.ForeignKey(
                        name: "fk_shifts_legal_entities_legal_entity_id",
                        column: x => x.legal_entity_id,
                        principalTable: "legal_entities",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_shifts_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_shifts_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "employee_shift_overrides",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    working_days = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_shift_overrides", x => x.id);
                    table.CheckConstraint("ck_employee_shift_overrides_dates", "ends_on >= starts_on");
                    table.CheckConstraint("ck_employee_shift_overrides_kind", "kind IN ('temporary', 'day')");
                    table.ForeignKey(
                        name: "fk_employee_shift_overrides_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_employee_shift_overrides_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_employee_shift_overrides_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_employee_shift_overrides_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "shift_times",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    shift_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time", nullable: false),
                    break_minutes = table.Column<int>(type: "int", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shift_times", x => x.id);
                    table.CheckConstraint("ck_shift_times_end_after_start", "end_time > start_time");
                    table.ForeignKey(
                        name: "fk_shift_times_shifts_shift_id",
                        column: x => x.shift_id,
                        principalTable: "shifts",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_shift_times_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_shift_times_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_employee_work_schedules_shift_id",
                table: "employee_work_schedules",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_shift_overrides_created_by_user_id",
                table: "employee_shift_overrides",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_shift_overrides_shift_id",
                table: "employee_shift_overrides",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_shift_overrides_tenant_employee_starts_on",
                table: "employee_shift_overrides",
                columns: new[] { "tenant_id", "employee_id", "starts_on" });

            migrationBuilder.CreateIndex(
                name: "ux_employee_shift_overrides_employee_day",
                table: "employee_shift_overrides",
                columns: new[] { "employee_id", "starts_on" },
                unique: true,
                filter: "kind = 'day'");

            migrationBuilder.CreateIndex(
                name: "ix_shift_assignment_changes_changed_by_user_id",
                table: "shift_assignment_changes",
                column: "changed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_assignment_changes_employee_id",
                table: "shift_assignment_changes",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_assignment_changes_tenant_employee_changed_at",
                table: "shift_assignment_changes",
                columns: new[] { "tenant_id", "employee_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_shift_times_created_by_user_id",
                table: "shift_times",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_times_shift_id",
                table: "shift_times",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ux_shift_times_tenant_shift_effective_from",
                table: "shift_times",
                columns: new[] { "tenant_id", "shift_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_shifts_created_by_user_id",
                table: "shifts",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_legal_entity_id",
                table: "shifts",
                column: "legal_entity_id");

            migrationBuilder.CreateIndex(
                name: "ux_shifts_tenant_legal_entity_name",
                table: "shifts",
                columns: new[] { "tenant_id", "legal_entity_id", "name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_employee_work_schedules_shifts_shift_id",
                table: "employee_work_schedules",
                column: "shift_id",
                principalTable: "shifts",
                principalColumn: "id");

            migrationBuilder.Sql(RlsSql.CreatePolicy("shifts", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("shift_times", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("employee_shift_overrides", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("shift_assignment_changes", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("shift_assignment_changes"));
            migrationBuilder.Sql(RlsSql.DropPolicy("employee_shift_overrides"));
            migrationBuilder.Sql(RlsSql.DropPolicy("shift_times"));
            migrationBuilder.Sql(RlsSql.DropPolicy("shifts"));

            migrationBuilder.DropForeignKey(
                name: "fk_employee_work_schedules_shifts_shift_id",
                table: "employee_work_schedules");

            migrationBuilder.DropTable(
                name: "employee_shift_overrides");

            migrationBuilder.DropTable(
                name: "shift_assignment_changes");

            migrationBuilder.DropTable(
                name: "shift_times");

            migrationBuilder.DropTable(
                name: "shifts");

            migrationBuilder.DropIndex(
                name: "ix_employee_work_schedules_shift_id",
                table: "employee_work_schedules");

            migrationBuilder.DropColumn(
                name: "shift_id",
                table: "employee_work_schedules");
        }
    }
}
