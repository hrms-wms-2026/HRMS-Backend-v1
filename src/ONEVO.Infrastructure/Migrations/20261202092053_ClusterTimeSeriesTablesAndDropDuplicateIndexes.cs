using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// Improvements task 40a (DEC-167).
    /// <list type="bullet">
    /// <item>Nine time-series tables are clustered on a tenant-first key instead of the random GUID id, so new rows
    /// append at the end and a tenant's date range reads neighbouring pages: attendance_records and presence_sessions
    /// on their unique (tenant_id, employee_id, date); break_records, conversation_messages, notifications,
    /// notification_deliveries, face_verification_attempts, outbox_messages and task_clocking_sessions on
    /// (tenant_id, time, id). The primary key on id stays, nonclustered.</item>
    /// <item>Indexes whose columns are the leading columns of another index on the same table are dropped. The
    /// longer index answers the same seeks; the writes keep one index fewer up to date.</item>
    /// <item>The foreign keys to the re-keyed tables are dropped and re-created around the primary key change, as
    /// SQL Server requires.</item>
    /// </list>
    /// Each re-keyed table is rebuilt, with a schema lock for the duration. Apply outside working hours.
    /// </summary>
    public partial class ClusterTimeSeriesTablesAndDropDuplicateIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL Server refuses to drop a primary key that a foreign key references, so the foreign keys to the
            // re-keyed tables are dropped first and re-created at the end, unchanged.
            migrationBuilder.DropForeignKey(
                name: "fk_attendance_corrections_attendance_records_attendance_record_id",
                table: "attendance_corrections");

            migrationBuilder.DropForeignKey(
                name: "fk_attendance_corrections_presence_sessions_presence_session_id",
                table: "attendance_corrections");

            migrationBuilder.DropForeignKey(
                name: "fk_notification_deliveries_notifications_notification_id",
                table: "notification_deliveries");

            migrationBuilder.DropForeignKey(
                name: "fk_task_percentage_logs_task_clocking_sessions_clocking_session_id",
                table: "task_percentage_logs");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_attachments_conversation_messages_message_id",
                table: "conversation_message_attachments");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_hides_conversation_messages_message_id",
                table: "conversation_message_hides");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_mentions_conversation_messages_message_id",
                table: "conversation_message_mentions");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_reactions_conversation_messages_message_id",
                table: "conversation_message_reactions");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_revisions_conversation_messages_message_id",
                table: "conversation_message_revisions");

            migrationBuilder.DropIndex(
                name: "ix_user_roles_user_id",
                table: "user_roles");

            migrationBuilder.DropIndex(
                name: "ix_tray_device_registrations_tenant_id_user_id_is_active",
                table: "tray_device_registrations");

            migrationBuilder.DropIndex(
                name: "ix_tenant_work_modes_tenant_id",
                table: "tenant_work_modes");

            migrationBuilder.DropIndex(
                name: "ix_tenant_work_modes_tenant_id_legal_entity_id",
                table: "tenant_work_modes");

            migrationBuilder.DropPrimaryKey(
                name: "pk_task_clocking_sessions",
                table: "task_clocking_sessions");

            migrationBuilder.DropPrimaryKey(
                name: "pk_presence_sessions",
                table: "presence_sessions");

            migrationBuilder.DropIndex(
                name: "ix_presence_sessions_tenant_id_employee_id_date",
                table: "presence_sessions");

            migrationBuilder.DropIndex(
                name: "ix_positions_tenant_id",
                table: "positions");

            migrationBuilder.DropIndex(
                name: "ix_positions_tenant_id_legal_entity_id",
                table: "positions");

            migrationBuilder.DropIndex(
                name: "ix_position_reporting_history_tenant_id",
                table: "position_reporting_history");

            migrationBuilder.DropIndex(
                name: "ix_position_access_templates_tenant_id",
                table: "position_access_templates");

            migrationBuilder.DropPrimaryKey(
                name: "pk_outbox_messages",
                table: "outbox_messages");

            migrationBuilder.DropIndex(
                name: "ix_outbox_messages_tenant_id",
                table: "outbox_messages");

            migrationBuilder.DropPrimaryKey(
                name: "pk_notifications",
                table: "notifications");

            migrationBuilder.DropPrimaryKey(
                name: "pk_notification_deliveries",
                table: "notification_deliveries");

            migrationBuilder.DropIndex(
                name: "ix_management_coverage_records_tenant_id",
                table: "management_coverage_records");

            migrationBuilder.DropIndex(
                name: "ix_legal_entities_tenant_id",
                table: "legal_entities");

            migrationBuilder.DropIndex(
                name: "ix_leave_types_tenant_id",
                table: "leave_types");

            migrationBuilder.DropIndex(
                name: "ix_leave_policies_tenant_id",
                table: "leave_policies");

            migrationBuilder.DropIndex(
                name: "ix_leave_balance_audits_tenant_employee_type",
                table: "leave_balance_audits");

            migrationBuilder.DropPrimaryKey(
                name: "pk_face_verification_attempts",
                table: "face_verification_attempts");

            migrationBuilder.DropIndex(
                name: "ix_external_calendar_connections_tenant_id_user_id",
                table: "external_calendar_connections");

            migrationBuilder.DropIndex(
                name: "ix_departments_tenant_id",
                table: "departments");

            migrationBuilder.DropIndex(
                name: "ix_departments_tenant_id_legal_entity_id",
                table: "departments");

            migrationBuilder.DropPrimaryKey(
                name: "pk_conversation_messages",
                table: "conversation_messages");

            migrationBuilder.DropIndex(
                name: "ix_conversation_messages_tenant_id",
                table: "conversation_messages");

            migrationBuilder.DropIndex(
                name: "ix_clock_in_policies_tenant_id",
                table: "clock_in_policies");

            migrationBuilder.DropIndex(
                name: "ix_clock_in_policies_tenant_id_legal_entity_id",
                table: "clock_in_policies");

            migrationBuilder.DropIndex(
                name: "ix_clock_in_late_deduction_rules_tenant_id",
                table: "clock_in_late_deduction_rules");

            migrationBuilder.DropIndex(
                name: "ix_clock_in_late_deduction_rules_tenant_id_policy_id",
                table: "clock_in_late_deduction_rules");

            migrationBuilder.DropPrimaryKey(
                name: "pk_break_records",
                table: "break_records");

            migrationBuilder.DropPrimaryKey(
                name: "pk_attendance_records",
                table: "attendance_records");

            migrationBuilder.DropIndex(
                name: "ix_attendance_records_tenant_id_employee_id_date",
                table: "attendance_records");

            migrationBuilder.AddPrimaryKey(
                name: "pk_task_clocking_sessions",
                table: "task_clocking_sessions",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_presence_sessions",
                table: "presence_sessions",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_outbox_messages",
                table: "outbox_messages",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_notifications",
                table: "notifications",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_notification_deliveries",
                table: "notification_deliveries",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_face_verification_attempts",
                table: "face_verification_attempts",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_conversation_messages",
                table: "conversation_messages",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_break_records",
                table: "break_records",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.AddPrimaryKey(
                name: "pk_attendance_records",
                table: "attendance_records",
                column: "id")
                .Annotation("SqlServer:Clustered", false);

            migrationBuilder.CreateIndex(
                name: "cx_task_clocking_sessions_tenant_clock_in",
                table: "task_clocking_sessions",
                columns: new[] { "tenant_id", "clock_in_at", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "ix_presence_sessions_tenant_id_employee_id_date",
                table: "presence_sessions",
                columns: new[] { "tenant_id", "employee_id", "date" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "cx_outbox_messages_tenant_created",
                table: "outbox_messages",
                columns: new[] { "tenant_id", "created_at", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "cx_notifications_tenant_created",
                table: "notifications",
                columns: new[] { "tenant_id", "created_at", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "cx_notification_deliveries_tenant_created",
                table: "notification_deliveries",
                columns: new[] { "tenant_id", "created_at", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "cx_face_verification_attempts_tenant_created",
                table: "face_verification_attempts",
                columns: new[] { "tenant_id", "created_at", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "cx_conversation_messages_tenant_created",
                table: "conversation_messages",
                columns: new[] { "tenant_id", "created_at", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "cx_break_records_tenant_break_start",
                table: "break_records",
                columns: new[] { "tenant_id", "break_start", "id" })
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "ix_attendance_records_tenant_id_employee_id_date",
                table: "attendance_records",
                columns: new[] { "tenant_id", "employee_id", "date" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.AddForeignKey(
                name: "fk_attendance_corrections_attendance_records_attendance_record_id",
                table: "attendance_corrections",
                column: "attendance_record_id",
                principalTable: "attendance_records",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_attendance_corrections_presence_sessions_presence_session_id",
                table: "attendance_corrections",
                column: "presence_session_id",
                principalTable: "presence_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_notification_deliveries_notifications_notification_id",
                table: "notification_deliveries",
                column: "notification_id",
                principalTable: "notifications",
                principalColumn: "id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "fk_task_percentage_logs_task_clocking_sessions_clocking_session_id",
                table: "task_percentage_logs",
                column: "clocking_session_id",
                principalTable: "task_clocking_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_attachments_conversation_messages_message_id",
                table: "conversation_message_attachments",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_hides_conversation_messages_message_id",
                table: "conversation_message_hides",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_mentions_conversation_messages_message_id",
                table: "conversation_message_mentions",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_reactions_conversation_messages_message_id",
                table: "conversation_message_reactions",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_revisions_conversation_messages_message_id",
                table: "conversation_message_revisions",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SQL Server refuses to drop a primary key that a foreign key references, so the foreign keys to the
            // re-keyed tables are dropped first and re-created at the end, unchanged.
            migrationBuilder.DropForeignKey(
                name: "fk_attendance_corrections_attendance_records_attendance_record_id",
                table: "attendance_corrections");

            migrationBuilder.DropForeignKey(
                name: "fk_attendance_corrections_presence_sessions_presence_session_id",
                table: "attendance_corrections");

            migrationBuilder.DropForeignKey(
                name: "fk_notification_deliveries_notifications_notification_id",
                table: "notification_deliveries");

            migrationBuilder.DropForeignKey(
                name: "fk_task_percentage_logs_task_clocking_sessions_clocking_session_id",
                table: "task_percentage_logs");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_attachments_conversation_messages_message_id",
                table: "conversation_message_attachments");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_hides_conversation_messages_message_id",
                table: "conversation_message_hides");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_mentions_conversation_messages_message_id",
                table: "conversation_message_mentions");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_reactions_conversation_messages_message_id",
                table: "conversation_message_reactions");

            migrationBuilder.DropForeignKey(
                name: "fk_conversation_message_revisions_conversation_messages_message_id",
                table: "conversation_message_revisions");

            migrationBuilder.DropPrimaryKey(
                name: "pk_task_clocking_sessions",
                table: "task_clocking_sessions");

            migrationBuilder.DropIndex(
                name: "cx_task_clocking_sessions_tenant_clock_in",
                table: "task_clocking_sessions");

            migrationBuilder.DropPrimaryKey(
                name: "pk_presence_sessions",
                table: "presence_sessions");

            migrationBuilder.DropIndex(
                name: "ix_presence_sessions_tenant_id_employee_id_date",
                table: "presence_sessions");

            migrationBuilder.DropPrimaryKey(
                name: "pk_outbox_messages",
                table: "outbox_messages");

            migrationBuilder.DropIndex(
                name: "cx_outbox_messages_tenant_created",
                table: "outbox_messages");

            migrationBuilder.DropPrimaryKey(
                name: "pk_notifications",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "cx_notifications_tenant_created",
                table: "notifications");

            migrationBuilder.DropPrimaryKey(
                name: "pk_notification_deliveries",
                table: "notification_deliveries");

            migrationBuilder.DropIndex(
                name: "cx_notification_deliveries_tenant_created",
                table: "notification_deliveries");

            migrationBuilder.DropPrimaryKey(
                name: "pk_face_verification_attempts",
                table: "face_verification_attempts");

            migrationBuilder.DropIndex(
                name: "cx_face_verification_attempts_tenant_created",
                table: "face_verification_attempts");

            migrationBuilder.DropPrimaryKey(
                name: "pk_conversation_messages",
                table: "conversation_messages");

            migrationBuilder.DropIndex(
                name: "cx_conversation_messages_tenant_created",
                table: "conversation_messages");

            migrationBuilder.DropPrimaryKey(
                name: "pk_break_records",
                table: "break_records");

            migrationBuilder.DropIndex(
                name: "cx_break_records_tenant_break_start",
                table: "break_records");

            migrationBuilder.DropPrimaryKey(
                name: "pk_attendance_records",
                table: "attendance_records");

            migrationBuilder.DropIndex(
                name: "ix_attendance_records_tenant_id_employee_id_date",
                table: "attendance_records");

            migrationBuilder.AddPrimaryKey(
                name: "pk_task_clocking_sessions",
                table: "task_clocking_sessions",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_presence_sessions",
                table: "presence_sessions",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_outbox_messages",
                table: "outbox_messages",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_notifications",
                table: "notifications",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_notification_deliveries",
                table: "notification_deliveries",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_face_verification_attempts",
                table: "face_verification_attempts",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_conversation_messages",
                table: "conversation_messages",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_break_records",
                table: "break_records",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_attendance_records",
                table: "attendance_records",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ix_user_roles_user_id",
                table: "user_roles",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_tray_device_registrations_tenant_id_user_id_is_active",
                table: "tray_device_registrations",
                columns: new[] { "tenant_id", "user_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_work_modes_tenant_id",
                table: "tenant_work_modes",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_tenant_work_modes_tenant_id_legal_entity_id",
                table: "tenant_work_modes",
                columns: new[] { "tenant_id", "legal_entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_presence_sessions_tenant_id_employee_id_date",
                table: "presence_sessions",
                columns: new[] { "tenant_id", "employee_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_positions_tenant_id",
                table: "positions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_positions_tenant_id_legal_entity_id",
                table: "positions",
                columns: new[] { "tenant_id", "legal_entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_position_reporting_history_tenant_id",
                table: "position_reporting_history",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_position_access_templates_tenant_id",
                table: "position_access_templates",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_tenant_id",
                table: "outbox_messages",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_management_coverage_records_tenant_id",
                table: "management_coverage_records",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_legal_entities_tenant_id",
                table: "legal_entities",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_types_tenant_id",
                table: "leave_types",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_policies_tenant_id",
                table: "leave_policies",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_balance_audits_tenant_employee_type",
                table: "leave_balance_audits",
                columns: new[] { "tenant_id", "employee_id", "leave_type_id" });

            migrationBuilder.CreateIndex(
                name: "ix_external_calendar_connections_tenant_id_user_id",
                table: "external_calendar_connections",
                columns: new[] { "tenant_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_departments_tenant_id",
                table: "departments",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_departments_tenant_id_legal_entity_id",
                table: "departments",
                columns: new[] { "tenant_id", "legal_entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_conversation_messages_tenant_id",
                table: "conversation_messages",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_in_policies_tenant_id",
                table: "clock_in_policies",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_in_policies_tenant_id_legal_entity_id",
                table: "clock_in_policies",
                columns: new[] { "tenant_id", "legal_entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_in_late_deduction_rules_tenant_id",
                table: "clock_in_late_deduction_rules",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_clock_in_late_deduction_rules_tenant_id_policy_id",
                table: "clock_in_late_deduction_rules",
                columns: new[] { "tenant_id", "clock_in_policy_id" });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_records_tenant_id_employee_id_date",
                table: "attendance_records",
                columns: new[] { "tenant_id", "employee_id", "date" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_attendance_corrections_attendance_records_attendance_record_id",
                table: "attendance_corrections",
                column: "attendance_record_id",
                principalTable: "attendance_records",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_attendance_corrections_presence_sessions_presence_session_id",
                table: "attendance_corrections",
                column: "presence_session_id",
                principalTable: "presence_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_notification_deliveries_notifications_notification_id",
                table: "notification_deliveries",
                column: "notification_id",
                principalTable: "notifications",
                principalColumn: "id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "fk_task_percentage_logs_task_clocking_sessions_clocking_session_id",
                table: "task_percentage_logs",
                column: "clocking_session_id",
                principalTable: "task_clocking_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_attachments_conversation_messages_message_id",
                table: "conversation_message_attachments",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_hides_conversation_messages_message_id",
                table: "conversation_message_hides",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_mentions_conversation_messages_message_id",
                table: "conversation_message_mentions",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_reactions_conversation_messages_message_id",
                table: "conversation_message_reactions",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_conversation_message_revisions_conversation_messages_message_id",
                table: "conversation_message_revisions",
                column: "message_id",
                principalTable: "conversation_messages",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
