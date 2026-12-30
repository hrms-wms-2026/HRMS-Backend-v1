using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// The product calls it "time off", not "leave". The seeders only insert missing rows, so the copy already
    /// stored is renamed here. A row is changed only while it still holds the product default: text an
    /// administrator edited stays as it is. Codes, module keys and the names of leave types are not touched.
    /// </summary>
    public partial class RenameLeaveCopyToTimeOff : Migration
    {
        // Notification template code, old and new in-app title, old and new display name.
        private static readonly (string Code, string OldTitle, string NewTitle, string OldName, string NewName)[] Templates =
        [
            ("leave_request_approved", "Leave approved", "Time off approved", "Leave request approved", "Time off request approved"),
            ("leave_request_rejected", "Leave rejected", "Time off rejected", "Leave request rejected", "Time off request rejected"),
            ("leave_request_next_approval_required", "Leave approval required", "Time off approval required", "Leave request next approval required", "Time off request next approval required"),
            ("leave_request_submitted", "New leave request", "New time off request", "Leave request submitted", "Time off request submitted"),
            ("leave_request_cancelled_by_employee", "Leave cancelled", "Time off cancelled", "Leave request cancelled by employee", "Time off request cancelled by employee"),
            ("leave_request_cancelled_by_hr", "Leave cancelled by HR", "Time off cancelled by HR", "Leave request cancelled by hr", "Time off request cancelled by hr"),
            ("leave_request_partially_cancelled", "Leave partially cancelled", "Time off partially cancelled", "Leave request partially cancelled", "Time off request partially cancelled"),
            ("leave_request_decision_undone", "Leave decision undone", "Time off decision undone", "Leave request decision undone", "Time off request decision undone"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var t in Templates)
                RenameTemplate(migrationBuilder, t.Code, t.OldTitle, t.NewTitle, t.OldName, t.NewName);

            Rename(migrationBuilder, "employment_statuses", "label", "code", "on_leave", "On Leave", "On time off");
            Rename(migrationBuilder, "configuration_templates", "name", "template_key", "time_off.lk_standard.v1",
                "Sri Lanka standard leave", "Sri Lanka standard time off");
            ReplaceInOffboardingTemplate(migrationBuilder, "(salary, leave, EPF/ETF)", "(salary, time off, EPF/ETF)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            ReplaceInOffboardingTemplate(migrationBuilder, "(salary, time off, EPF/ETF)", "(salary, leave, EPF/ETF)");
            Rename(migrationBuilder, "configuration_templates", "name", "template_key", "time_off.lk_standard.v1",
                "Sri Lanka standard time off", "Sri Lanka standard leave");
            Rename(migrationBuilder, "employment_statuses", "label", "code", "on_leave", "On time off", "On Leave");

            foreach (var t in Templates)
                RenameTemplate(migrationBuilder, t.Code, t.NewTitle, t.OldTitle, t.NewName, t.OldName);
        }

        private static void RenameTemplate(
            MigrationBuilder migrationBuilder, string code, string fromTitle, string toTitle, string fromName, string toName)
        {
            // The published version holds its own copy of the title.
            migrationBuilder.Sql($"""
                UPDATE v SET v.in_app_title = N'{toTitle}'
                FROM dbo.notification_template_versions v
                JOIN dbo.notification_templates t ON t.id = v.template_id
                WHERE t.code = N'{code}' AND v.in_app_title = N'{fromTitle}';
                """);
            Rename(migrationBuilder, "notification_templates", "in_app_title_template", "code", code, fromTitle, toTitle);
            Rename(migrationBuilder, "notification_templates", "name", "code", code, fromName, toName);
        }

        private static void Rename(
            MigrationBuilder migrationBuilder, string table, string column, string keyColumn, string key, string from, string to)
            => migrationBuilder.Sql(
                $"UPDATE dbo.{table} SET {column} = N'{to}' WHERE {keyColumn} = N'{key}' AND {column} = N'{from}';");

        private static void ReplaceInOffboardingTemplate(MigrationBuilder migrationBuilder, string from, string to)
            => migrationBuilder.Sql(
                $"UPDATE dbo.configuration_templates SET payload_json = REPLACE(payload_json, N'{from}', N'{to}') "
                + $"WHERE template_key = N'onboarding.standard_offboarding.v1' AND payload_json LIKE N'%{from}%';");
    }
}
