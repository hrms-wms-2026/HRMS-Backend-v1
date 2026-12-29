using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTimeOffInformedPeople : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "leave_request_informed_people",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    leave_request_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    informed_by_employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    informed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_request_informed_people", x => x.id);
                    table.ForeignKey(
                        name: "fk_leave_request_informed_people_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_leave_request_informed_people_employees_informed_by_employee_id",
                        column: x => x.informed_by_employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_leave_request_informed_people_leave_requests_leave_request_id",
                        column: x => x.leave_request_id,
                        principalTable: "leave_requests",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_leave_request_informed_people_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_leave_request_informed_people_employee_id",
                table: "leave_request_informed_people",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_request_informed_people_informed_by_employee_id",
                table: "leave_request_informed_people",
                column: "informed_by_employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_request_informed_people_leave_request_id",
                table: "leave_request_informed_people",
                column: "leave_request_id");

            migrationBuilder.CreateIndex(
                name: "ux_leave_request_informed_people_request_employee",
                table: "leave_request_informed_people",
                columns: new[] { "tenant_id", "leave_request_id", "employee_id" },
                unique: true);

            migrationBuilder.Sql(RlsSql.CreatePolicy("leave_request_informed_people", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("leave_request_informed_people"));

            migrationBuilder.DropTable(
                name: "leave_request_informed_people");
        }
    }
}
