using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTimeOffTaskCover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "no_cover_reason",
                table: "leave_requests",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "leave_task_covers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    leave_request_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    cover_employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    replaces_cover_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    decline_reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    answered_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_task_covers", x => x.id);
                    table.CheckConstraint("ck_leave_task_covers_status", "status IN ('pending', 'accepted', 'declined', 'closed')");
                    table.ForeignKey(
                        name: "fk_leave_task_covers_employees_cover_employee_id",
                        column: x => x.cover_employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_leave_task_covers_leave_requests_leave_request_id",
                        column: x => x.leave_request_id,
                        principalTable: "leave_requests",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_leave_task_covers_leave_task_covers_replaces_cover_id",
                        column: x => x.replaces_cover_id,
                        principalTable: "leave_task_covers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_leave_task_covers_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "leave_task_cover_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    leave_task_cover_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    task_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_task_cover_tasks", x => x.id);
                    table.ForeignKey(
                        name: "fk_leave_task_cover_tasks_leave_task_covers_leave_task_cover_id",
                        column: x => x.leave_task_cover_id,
                        principalTable: "leave_task_covers",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_leave_task_cover_tasks_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_leave_task_cover_tasks_work_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "tasks",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_cover_tasks_leave_task_cover_id",
                table: "leave_task_cover_tasks",
                column: "leave_task_cover_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_cover_tasks_task_id",
                table: "leave_task_cover_tasks",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "ux_leave_task_cover_tasks_cover_task",
                table: "leave_task_cover_tasks",
                columns: new[] { "tenant_id", "leave_task_cover_id", "task_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_covers_cover_employee_id",
                table: "leave_task_covers",
                column: "cover_employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_covers_leave_request_id",
                table: "leave_task_covers",
                column: "leave_request_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_covers_replaces_cover_id",
                table: "leave_task_covers",
                column: "replaces_cover_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_covers_tenant_person_status",
                table: "leave_task_covers",
                columns: new[] { "tenant_id", "cover_employee_id", "status", "to_date" });

            migrationBuilder.CreateIndex(
                name: "ix_leave_task_covers_tenant_request",
                table: "leave_task_covers",
                columns: new[] { "tenant_id", "leave_request_id" });

            migrationBuilder.Sql(RlsSql.CreatePolicy("leave_task_covers", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("leave_task_cover_tasks", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("leave_task_cover_tasks"));
            migrationBuilder.Sql(RlsSql.DropPolicy("leave_task_covers"));

            migrationBuilder.DropTable(
                name: "leave_task_cover_tasks");

            migrationBuilder.DropTable(
                name: "leave_task_covers");

            migrationBuilder.DropColumn(
                name: "no_cover_reason",
                table: "leave_requests");
        }
    }
}
