using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMeetingDelegatesTenantFk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_meeting_delegates_created_by_user_id",
                table: "meeting_delegates",
                column: "created_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_meeting_delegates_tenants_tenant_id",
                table: "meeting_delegates",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_meeting_delegates_users_created_by_user_id",
                table: "meeting_delegates",
                column: "created_by_user_id",
                principalTable: "users",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_meeting_delegates_tenants_tenant_id",
                table: "meeting_delegates");

            migrationBuilder.DropForeignKey(
                name: "fk_meeting_delegates_users_created_by_user_id",
                table: "meeting_delegates");

            migrationBuilder.DropIndex(
                name: "ix_meeting_delegates_created_by_user_id",
                table: "meeting_delegates");
        }
    }
}
