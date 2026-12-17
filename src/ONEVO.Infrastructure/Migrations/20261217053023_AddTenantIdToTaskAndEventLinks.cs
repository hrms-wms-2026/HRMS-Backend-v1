using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// SEC-00 finding 2 (DEC-266): task_assignments, calendar_event_tasks and calendar_event_objectives held tenant
    /// data with no tenant_id, so neither RLS nor the EF tenant filter covered them. Each gets tenant_id copied from
    /// its parent row (tasks, calendar_events), a key to tenants, an index and a tenant RLS policy.
    /// </summary>
    public partial class AddTenantIdToTaskAndEventLinks : Migration
    {
        private static readonly string[] Tables = ["task_assignments", "calendar_event_tasks", "calendar_event_objectives"];

        /// <summary>
        /// Copies tenant_id from the parent row. The tables are under tenant RLS, which applies to every login on
        /// SQL Server, so the copy runs in the 'admin' tenant context mode (as in AddTenantForeignKeys39d). Every
        /// link row has its parent: the keys to tasks and calendar_events are enforced.
        /// </summary>
        public const string BackfillSql = """
            EXEC sp_set_session_context N'app.tenant_context_mode', N'admin';

            UPDATE a SET a.tenant_id = t.tenant_id
            FROM dbo.task_assignments a JOIN dbo.tasks t ON t.id = a.task_id;

            UPDATE l SET l.tenant_id = e.tenant_id
            FROM dbo.calendar_event_tasks l JOIN dbo.calendar_events e ON e.id = l.calendar_event_id;

            UPDATE l SET l.tenant_id = e.tenant_id
            FROM dbo.calendar_event_objectives l JOIN dbo.calendar_events e ON e.id = l.calendar_event_id;

            EXEC sp_set_session_context N'app.tenant_context_mode', NULL;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.AddColumn<Guid>(
                    name: "tenant_id",
                    table: table,
                    type: "uniqueidentifier",
                    nullable: true);
            }

            migrationBuilder.Sql(BackfillSql);

            foreach (var table in Tables)
            {
                migrationBuilder.AlterColumn<Guid>(
                    name: "tenant_id",
                    table: table,
                    type: "uniqueidentifier",
                    nullable: false,
                    oldClrType: typeof(Guid),
                    oldType: "uniqueidentifier",
                    oldNullable: true);
            }

            migrationBuilder.CreateIndex(
                name: "ix_task_assignments_tenant_id",
                table: "task_assignments",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_calendar_event_tasks_tenant_id",
                table: "calendar_event_tasks",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_calendar_event_objectives_tenant_id",
                table: "calendar_event_objectives",
                column: "tenant_id");

            migrationBuilder.AddForeignKey(
                name: "fk_calendar_event_objectives_tenants_tenant_id",
                table: "calendar_event_objectives",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_calendar_event_tasks_tenants_tenant_id",
                table: "calendar_event_tasks",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_task_assignments_tenants_tenant_id",
                table: "task_assignments",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id");

            foreach (var table in Tables)
            {
                migrationBuilder.Sql(RlsSql.CreatePolicy(table, RlsPredicate.Tenant));
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql(RlsSql.DropPolicy(table));
            }

            migrationBuilder.DropForeignKey(
                name: "fk_calendar_event_objectives_tenants_tenant_id",
                table: "calendar_event_objectives");

            migrationBuilder.DropForeignKey(
                name: "fk_calendar_event_tasks_tenants_tenant_id",
                table: "calendar_event_tasks");

            migrationBuilder.DropForeignKey(
                name: "fk_task_assignments_tenants_tenant_id",
                table: "task_assignments");

            migrationBuilder.DropIndex(
                name: "ix_task_assignments_tenant_id",
                table: "task_assignments");

            migrationBuilder.DropIndex(
                name: "ix_calendar_event_tasks_tenant_id",
                table: "calendar_event_tasks");

            migrationBuilder.DropIndex(
                name: "ix_calendar_event_objectives_tenant_id",
                table: "calendar_event_objectives");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "task_assignments");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "calendar_event_tasks");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "calendar_event_objectives");
        }
    }
}
