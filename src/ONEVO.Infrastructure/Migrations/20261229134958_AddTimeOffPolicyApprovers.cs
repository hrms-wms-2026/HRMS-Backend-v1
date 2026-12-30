using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTimeOffPolicyApprovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "leave_policy_version_approvers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    leave_policy_version_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    sequence_order = table.Column<int>(type: "int", nullable: false),
                    kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_policy_version_approvers", x => x.id);
                    table.CheckConstraint("ck_leave_policy_version_approvers_kind", "kind IN ('usual', 'person')");
                    table.ForeignKey(
                        name: "fk_leave_policy_version_approvers_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_leave_policy_version_approvers_leave_policy_versions_leave_policy_version_id",
                        column: x => x.leave_policy_version_id,
                        principalTable: "leave_policy_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_leave_policy_version_approvers_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_leave_policy_version_approvers_employee_id",
                table: "leave_policy_version_approvers",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_policy_version_approvers_leave_policy_version_id",
                table: "leave_policy_version_approvers",
                column: "leave_policy_version_id");

            migrationBuilder.CreateIndex(
                name: "ux_leave_policy_version_approvers_version_order",
                table: "leave_policy_version_approvers",
                columns: new[] { "tenant_id", "leave_policy_version_id", "sequence_order" },
                unique: true);

            migrationBuilder.Sql(RlsSql.CreatePolicy("leave_policy_version_approvers", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("leave_policy_version_approvers"));

            migrationBuilder.DropTable(
                name: "leave_policy_version_approvers");
        }
    }
}
