using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowMfaSignInEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_platform_auth_events_event_type",
                table: "platform_auth_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_platform_auth_events_event_type",
                table: "platform_auth_events",
                sql: "event_type IN ('login_succeeded', 'login_failed', 'login_mfa_pending', 'mfa_failed', 'session_revoked', 'logout_succeeded', 'admin_password_reset_requested', 'admin_password_reset_completed', 'platform_manager_invited', 'platform_manager_invite_accepted', 'mfa_reset')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_platform_auth_events_event_type",
                table: "platform_auth_events");

            // NOCHECK: the table is append-only history, so rows with the newer values must not block a rollback.
            migrationBuilder.Sql(
                "ALTER TABLE platform_auth_events WITH NOCHECK ADD CONSTRAINT ck_platform_auth_events_event_type " +
                "CHECK (event_type IN ('login_succeeded', 'login_failed', 'session_revoked', 'logout_succeeded', 'admin_password_reset_requested', 'admin_password_reset_completed', 'platform_manager_invited', 'platform_manager_invite_accepted', 'mfa_reset'))");
        }
    }
}
