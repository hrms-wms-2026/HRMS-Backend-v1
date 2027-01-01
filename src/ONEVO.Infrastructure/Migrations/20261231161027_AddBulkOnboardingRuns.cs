using System;
using Microsoft.EntityFrameworkCore.Migrations;
using ONEVO.Infrastructure.Persistence.Rls;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBulkOnboardingRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "imported_profile_encrypted",
                table: "onboarding_drafts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "archived_at",
                table: "bulk_onboarding_batches",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "archived_by_id",
                table: "bulk_onboarding_batches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "current_revision_number",
                table: "bulk_onboarding_batches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "current_step",
                table: "bulk_onboarding_batches",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "upload");

            migrationBuilder.AddColumn<int>(
                name: "edit_version",
                table: "bulk_onboarding_batches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_activity_at",
                table: "bulk_onboarding_batches",
                type: "datetimeoffset",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<int>(
                name: "onboarded_count",
                table: "bulk_onboarding_batches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "run_number",
                table: "bulk_onboarding_batches",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "run_status",
                table: "bulk_onboarding_batches",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "draft");

            migrationBuilder.AddColumn<int>(
                name: "unresolved_count",
                table: "bulk_onboarding_batches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "updated_employee_count",
                table: "bulk_onboarding_batches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "display_name",
                table: "bulk_onboarding_batch_rows",
                type: "nvarchar(210)",
                maxLength: 210,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "employee_id",
                table: "bulk_onboarding_batch_rows",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_number",
                table: "bulk_onboarding_batch_rows",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "employee_updated_at",
                table: "bulk_onboarding_batch_rows",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "latest_revision_number",
                table: "bulk_onboarding_batch_rows",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "onboarded_at",
                table: "bulk_onboarding_batch_rows",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "record_status",
                table: "bulk_onboarding_batch_rows",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "unresolved");

            migrationBuilder.AddColumn<string>(
                name: "update_status",
                table: "bulk_onboarding_batch_rows",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "none");

            migrationBuilder.AddColumn<string>(
                name: "work_email",
                table: "bulk_onboarding_batch_rows",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision_number = table.Column<int>(type: "int", nullable: true),
                    record_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    event_type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    summary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_events_bulk_onboarding_batch_rows_record_id",
                        column: x => x.record_id,
                        principalTable: "bulk_onboarding_batch_rows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_events_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_events_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_events_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_field_decisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    record_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision_number = table.Column<int>(type: "int", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    field_key = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    current_value_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    proposed_value_hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    value_source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    choice = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    reviewed_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    superseded_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_field_decisions", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_field_decisions_choice", "choice IN ('keep_current', 'apply_proposal')");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_field_decisions_bulk_onboarding_batch_rows_record_id",
                        column: x => x.record_id,
                        principalTable: "bulk_onboarding_batch_rows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_field_decisions_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_field_decisions_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_field_decisions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_field_decisions_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_mapping_templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    legal_entity_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    mapping_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    options_json = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_mapping_templates", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_mapping_templates_mapping_json_json", "ISJSON([mapping_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_mapping_templates_options_json_json", "ISJSON([options_json]) = 1");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_mapping_templates_legal_entities_legal_entity_id",
                        column: x => x.legal_entity_id,
                        principalTable: "legal_entities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_mapping_templates_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_mapping_templates_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_org_proposals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    proposal_type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    department_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    department_proposal_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    parent_department_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    reports_to_position_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    position_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    capacity = table.Column<int>(type: "int", nullable: true),
                    baseline_capacity = table.Column<int>(type: "int", nullable: true),
                    published_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    error_message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    requested_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_org_proposals", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_org_proposals_proposal_type", "proposal_type IN ('create_department', 'create_position', 'increase_capacity')");
                    table.CheckConstraint("ck_bulk_onboarding_org_proposals_status", "status IN ('staged', 'published', 'failed', 'removed')");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_bulk_onboarding_org_proposals_department_proposal_id",
                        column: x => x.department_proposal_id,
                        principalTable: "bulk_onboarding_org_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_departments_department_id",
                        column: x => x.department_id,
                        principalTable: "departments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_departments_parent_department_id",
                        column: x => x.parent_department_id,
                        principalTable: "departments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_positions_position_id",
                        column: x => x.position_id,
                        principalTable: "positions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_positions_reports_to_position_id",
                        column: x => x.reports_to_position_id,
                        principalTable: "positions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_org_proposals_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_plans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision_number = table.Column<int>(type: "int", nullable: false),
                    edit_version = table.Column<int>(type: "int", nullable: false),
                    create_record_ids_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    update_record_ids_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    proposal_ids_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_plans", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_plans_create_record_ids_json_json", "ISJSON([create_record_ids_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_plans_proposal_ids_json_json", "ISJSON([proposal_ids_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_plans_update_record_ids_json_json", "ISJSON([update_record_ids_json]) = 1");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_plans_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_plans_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_plans_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_revisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision_number = table.Column<int>(type: "int", nullable: false),
                    upload_mode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    file_record_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    file_name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    file_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    file_format = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    checksum_sha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    sheet_names_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    sheet_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    header_row_number = table.Column<int>(type: "int", nullable: false),
                    columns_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    mapping_json = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    options_json = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    detect_differences = table.Column<bool>(type: "bit", nullable: false),
                    file_row_count = table.Column<int>(type: "int", nullable: false),
                    ready_new_count = table.Column<int>(type: "int", nullable: false),
                    identical_count = table.Column<int>(type: "int", nullable: false),
                    difference_count = table.Column<int>(type: "int", nullable: false),
                    unresolved_count = table.Column<int>(type: "int", nullable: false),
                    created_employee_count = table.Column<int>(type: "int", nullable: false),
                    updated_employee_count = table.Column<int>(type: "int", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    xmin = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_revisions", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_revisions_columns_json_json", "ISJSON([columns_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_revisions_mapping_json_json", "ISJSON([mapping_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_revisions_options_json_json", "ISJSON([options_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_revisions_sheet_names_json_json", "ISJSON([sheet_names_json]) = 1");
                    table.CheckConstraint("ck_bulk_onboarding_revisions_status", "status IN ('uploaded', 'mapped', 'validated', 'frozen')");
                    table.CheckConstraint("ck_bulk_onboarding_revisions_upload_mode", "upload_mode IN ('initial', 'full_roster', 'unresolved_only', 'other')");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revisions_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revisions_file_records_file_record_id",
                        column: x => x.file_record_id,
                        principalTable: "file_records",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revisions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revisions_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    plan_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision_number = table.Column<int>(type: "int", nullable: false),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    requested_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    xmin = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_jobs", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_jobs_status", "status IN ('queued', 'processing', 'completed')");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_jobs_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_jobs_bulk_onboarding_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "bulk_onboarding_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_jobs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_jobs_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_revision_rows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    record_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    row_number = table.Column<int>(type: "int", nullable: false),
                    sheet_row_number = table.Column<int>(type: "int", nullable: false),
                    cells_encrypted = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    edits_encrypted = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    values_encrypted = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    differences_encrypted = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    issues_json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    classification = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    link_review_required = table.Column<bool>(type: "bit", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_revision_rows", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_revision_rows_classification", "classification IN ('pending', 'ready_new', 'identical', 'differences', 'unresolved')");
                    table.CheckConstraint("ck_bulk_onboarding_revision_rows_issues_json_json", "ISJSON([issues_json]) = 1");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revision_rows_bulk_onboarding_batch_rows_record_id",
                        column: x => x.record_id,
                        principalTable: "bulk_onboarding_batch_rows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revision_rows_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revision_rows_bulk_onboarding_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "bulk_onboarding_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revision_rows_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_revision_rows_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bulk_onboarding_actions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    job_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    record_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    proposal_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    action_type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    sequence = table.Column<int>(type: "int", nullable: false),
                    employee_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    result_code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    attempt_count = table.Column<int>(type: "int", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bulk_onboarding_actions", x => x.id);
                    table.CheckConstraint("ck_bulk_onboarding_actions_action_type", "action_type IN ('publish_org_change', 'create_employee', 'update_employee')");
                    table.CheckConstraint("ck_bulk_onboarding_actions_status", "status IN ('queued', 'processing', 'succeeded', 'failed', 'waiting_for_seat', 'waiting_for_position_approval', 'waiting_for_dependency', 'needs_review')");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_bulk_onboarding_batch_rows_record_id",
                        column: x => x.record_id,
                        principalTable: "bulk_onboarding_batch_rows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_bulk_onboarding_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "bulk_onboarding_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_bulk_onboarding_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "bulk_onboarding_jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_bulk_onboarding_org_proposals_proposal_id",
                        column: x => x.proposal_id,
                        principalTable: "bulk_onboarding_org_proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bulk_onboarding_actions_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_batches_tenant_id_legal_entity_id_archived_at_last_activity_at",
                table: "bulk_onboarding_batches",
                columns: new[] { "tenant_id", "legal_entity_id", "archived_at", "last_activity_at" });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_batches_tenant_id_run_number",
                table: "bulk_onboarding_batches",
                columns: new[] { "tenant_id", "run_number" },
                unique: true,
                filter: "run_number IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bulk_onboarding_batches_current_step",
                table: "bulk_onboarding_batches",
                sql: "current_step IN ('upload', 'map', 'validate', 'hierarchy', 'finalize')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bulk_onboarding_batches_run_status",
                table: "bulk_onboarding_batches",
                sql: "run_status IN ('draft', 'in_review', 'processing', 'completed', 'partially_completed', 'failed')");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_batch_rows_employee_id",
                table: "bulk_onboarding_batch_rows",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_batch_rows_tenant_id_record_status",
                table: "bulk_onboarding_batch_rows",
                columns: new[] { "tenant_id", "record_status" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_bulk_onboarding_batch_rows_record_status",
                table: "bulk_onboarding_batch_rows",
                sql: "record_status IN ('unresolved', 'ready', 'existing', 'queued', 'processing', 'onboarded', 'waiting_for_seat', 'waiting_for_position_approval', 'waiting_for_dependency', 'failed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bulk_onboarding_batch_rows_update_status",
                table: "bulk_onboarding_batch_rows",
                sql: "update_status IN ('none', 'identical', 'needs_review', 'approved', 'kept', 'queued', 'processing', 'updated', 'failed')");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_batch_id_record_id",
                table: "bulk_onboarding_actions",
                columns: new[] { "batch_id", "record_id" });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_created_by_id",
                table: "bulk_onboarding_actions",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_employee_id",
                table: "bulk_onboarding_actions",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_job_id_sequence",
                table: "bulk_onboarding_actions",
                columns: new[] { "job_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_proposal_id",
                table: "bulk_onboarding_actions",
                column: "proposal_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_record_id",
                table: "bulk_onboarding_actions",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_actions_tenant_id",
                table: "bulk_onboarding_actions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_events_batch_id_created_at",
                table: "bulk_onboarding_events",
                columns: new[] { "batch_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_events_created_by_id",
                table: "bulk_onboarding_events",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_events_record_id",
                table: "bulk_onboarding_events",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_events_tenant_id",
                table: "bulk_onboarding_events",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_field_decisions_batch_id",
                table: "bulk_onboarding_field_decisions",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_field_decisions_created_by_id",
                table: "bulk_onboarding_field_decisions",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_field_decisions_employee_id",
                table: "bulk_onboarding_field_decisions",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_field_decisions_record_id_field_key",
                table: "bulk_onboarding_field_decisions",
                columns: new[] { "record_id", "field_key" },
                unique: true,
                filter: "superseded_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_field_decisions_tenant_id",
                table: "bulk_onboarding_field_decisions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_jobs_created_by_id",
                table: "bulk_onboarding_jobs",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_jobs_plan_id",
                table: "bulk_onboarding_jobs",
                column: "plan_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_jobs_status_created_at",
                table: "bulk_onboarding_jobs",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_jobs_tenant_id",
                table: "bulk_onboarding_jobs",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ux_bulk_onboarding_jobs_one_active_per_batch",
                table: "bulk_onboarding_jobs",
                column: "batch_id",
                unique: true,
                filter: "status IN ('queued', 'processing')");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_mapping_templates_created_by_id",
                table: "bulk_onboarding_mapping_templates",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_mapping_templates_legal_entity_id",
                table: "bulk_onboarding_mapping_templates",
                column: "legal_entity_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_mapping_templates_tenant_id_legal_entity_id_name",
                table: "bulk_onboarding_mapping_templates",
                columns: new[] { "tenant_id", "legal_entity_id", "name" },
                unique: true,
                filter: "is_deleted = 0");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_batch_id_status",
                table: "bulk_onboarding_org_proposals",
                columns: new[] { "batch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_created_by_id",
                table: "bulk_onboarding_org_proposals",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_department_id",
                table: "bulk_onboarding_org_proposals",
                column: "department_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_department_proposal_id",
                table: "bulk_onboarding_org_proposals",
                column: "department_proposal_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_parent_department_id",
                table: "bulk_onboarding_org_proposals",
                column: "parent_department_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_position_id",
                table: "bulk_onboarding_org_proposals",
                column: "position_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_reports_to_position_id",
                table: "bulk_onboarding_org_proposals",
                column: "reports_to_position_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_tenant_id",
                table: "bulk_onboarding_org_proposals",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_plans_batch_id",
                table: "bulk_onboarding_plans",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_plans_created_by_id",
                table: "bulk_onboarding_plans",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_plans_tenant_id",
                table: "bulk_onboarding_plans",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revision_rows_batch_id",
                table: "bulk_onboarding_revision_rows",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revision_rows_created_by_id",
                table: "bulk_onboarding_revision_rows",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revision_rows_record_id",
                table: "bulk_onboarding_revision_rows",
                column: "record_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revision_rows_revision_id_row_number",
                table: "bulk_onboarding_revision_rows",
                columns: new[] { "revision_id", "row_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revision_rows_tenant_id",
                table: "bulk_onboarding_revision_rows",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revisions_batch_id_revision_number",
                table: "bulk_onboarding_revisions",
                columns: new[] { "batch_id", "revision_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revisions_created_by_id",
                table: "bulk_onboarding_revisions",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revisions_file_record_id",
                table: "bulk_onboarding_revisions",
                column: "file_record_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revisions_tenant_id",
                table: "bulk_onboarding_revisions",
                column: "tenant_id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_batch_rows_employees_employee_id",
                table: "bulk_onboarding_batch_rows",
                column: "employee_id",
                principalTable: "employees",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Existing imports become runs: numbered per tenant, with a status and counts taken from their rows. Their
            // revision 1 is created when someone opens them, because its cells have to be encrypted by the application.
            migrationBuilder.Sql("""
                EXEC sp_set_session_context N'app.tenant_context_mode', N'admin';

                WITH numbered AS (
                    SELECT run_number, ROW_NUMBER() OVER (PARTITION BY tenant_id ORDER BY created_at, id) AS n
                    FROM dbo.bulk_onboarding_batches)
                UPDATE numbered SET run_number = n;

                UPDATE r SET
                    record_status = CASE
                        WHEN r.status = N'finalized' AND e.id IS NOT NULL THEN N'onboarded'
                        WHEN r.status IN (N'waiting_for_seat', N'waiting_for_position_approval') THEN r.status
                        ELSE N'unresolved' END,
                    employee_id = CASE WHEN r.status = N'finalized' THEN e.id END,
                    onboarded_at = CASE WHEN r.status = N'finalized' AND e.id IS NOT NULL
                        THEN COALESCE(d.finalized_at, r.updated_at, r.created_at) END,
                    display_name = NULLIF(LTRIM(RTRIM(CONCAT(d.first_name, N' ', d.last_name))), N''),
                    work_email = d.work_email,
                    employee_number = d.employee_number
                FROM dbo.bulk_onboarding_batch_rows r
                LEFT JOIN dbo.onboarding_drafts d ON d.id = r.onboarding_draft_id
                OUTER APPLY (
                    SELECT TOP (1) x.id FROM dbo.employees x
                    WHERE x.tenant_id = r.tenant_id AND x.legal_entity_id = d.legal_entity_id AND x.email = d.work_email
                    ORDER BY x.created_at) e;

                UPDATE b SET
                    onboarded_count = c.onboarded,
                    unresolved_count = b.total_rows - c.onboarded,
                    last_activity_at = COALESCE(b.updated_at, b.created_at),
                    run_status = CASE
                        WHEN c.onboarded > 0 AND c.onboarded >= b.total_rows THEN N'completed'
                        WHEN c.onboarded > 0 THEN N'partially_completed'
                        WHEN b.status = N'mapping_pending' THEN N'draft'
                        WHEN b.status = N'finalize_completed' AND c.waiting = 0 THEN N'failed'
                        ELSE N'in_review' END,
                    current_step = CASE b.status
                        WHEN N'mapping_pending' THEN N'map'
                        WHEN N'finalize_completed' THEN N'finalize'
                        ELSE N'validate' END
                FROM dbo.bulk_onboarding_batches b
                CROSS APPLY (
                    SELECT COUNT(CASE WHEN r.record_status = N'onboarded' THEN 1 END) AS onboarded,
                           COUNT(CASE WHEN r.record_status LIKE N'waiting%' THEN 1 END) AS waiting
                    FROM dbo.bulk_onboarding_batch_rows r WHERE r.batch_id = b.id) c;

                EXEC sp_set_session_context N'app.tenant_context_mode', NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_revisions_uploaded_by_id",
                table: "bulk_onboarding_revisions",
                column: "uploaded_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_plans_requested_by_id",
                table: "bulk_onboarding_plans",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_org_proposals_requested_by_id",
                table: "bulk_onboarding_org_proposals",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_jobs_requested_by_id",
                table: "bulk_onboarding_jobs",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_field_decisions_reviewed_by_id",
                table: "bulk_onboarding_field_decisions",
                column: "reviewed_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_events_actor_user_id",
                table: "bulk_onboarding_events",
                column: "actor_user_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_bulk_onboarding_events_event_type",
                table: "bulk_onboarding_events",
                sql: "event_type IN ('uploaded', 'source_changed', 'validated', 'edited', 'linked', 'decided', 'org_change_staged', 'org_change_removed', 'revision_uploaded', 'confirmed', 'processed', 'downloaded', 'archived', 'restored')");

            migrationBuilder.CreateIndex(
                name: "ix_bulk_onboarding_batches_archived_by_id",
                table: "bulk_onboarding_batches",
                column: "archived_by_id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_batches_users_archived_by_id",
                table: "bulk_onboarding_batches",
                column: "archived_by_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_events_users_actor_user_id",
                table: "bulk_onboarding_events",
                column: "actor_user_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_field_decisions_users_reviewed_by_id",
                table: "bulk_onboarding_field_decisions",
                column: "reviewed_by_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_jobs_users_requested_by_id",
                table: "bulk_onboarding_jobs",
                column: "requested_by_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_org_proposals_users_requested_by_id",
                table: "bulk_onboarding_org_proposals",
                column: "requested_by_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_plans_users_requested_by_id",
                table: "bulk_onboarding_plans",
                column: "requested_by_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "fk_bulk_onboarding_revisions_users_uploaded_by_id",
                table: "bulk_onboarding_revisions",
                column: "uploaded_by_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_revisions", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_revision_rows", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_org_proposals", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_field_decisions", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_plans", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_jobs", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_actions", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_mapping_templates", RlsPredicate.Tenant));
            migrationBuilder.Sql(RlsSql.CreatePolicy("bulk_onboarding_events", RlsPredicate.Tenant));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_events"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_mapping_templates"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_actions"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_jobs"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_plans"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_field_decisions"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_org_proposals"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_revision_rows"));
            migrationBuilder.Sql(RlsSql.DropPolicy("bulk_onboarding_revisions"));

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_batches_users_archived_by_id",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_events_users_actor_user_id",
                table: "bulk_onboarding_events");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_field_decisions_users_reviewed_by_id",
                table: "bulk_onboarding_field_decisions");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_jobs_users_requested_by_id",
                table: "bulk_onboarding_jobs");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_org_proposals_users_requested_by_id",
                table: "bulk_onboarding_org_proposals");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_plans_users_requested_by_id",
                table: "bulk_onboarding_plans");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_revisions_users_uploaded_by_id",
                table: "bulk_onboarding_revisions");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_revisions_uploaded_by_id",
                table: "bulk_onboarding_revisions");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_plans_requested_by_id",
                table: "bulk_onboarding_plans");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_org_proposals_requested_by_id",
                table: "bulk_onboarding_org_proposals");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_jobs_requested_by_id",
                table: "bulk_onboarding_jobs");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_field_decisions_reviewed_by_id",
                table: "bulk_onboarding_field_decisions");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_events_actor_user_id",
                table: "bulk_onboarding_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bulk_onboarding_events_event_type",
                table: "bulk_onboarding_events");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_batches_archived_by_id",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropForeignKey(
                name: "fk_bulk_onboarding_batch_rows_employees_employee_id",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_actions");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_events");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_field_decisions");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_mapping_templates");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_revision_rows");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_jobs");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_org_proposals");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_revisions");

            migrationBuilder.DropTable(
                name: "bulk_onboarding_plans");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_batches_tenant_id_legal_entity_id_archived_at_last_activity_at",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_batches_tenant_id_run_number",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bulk_onboarding_batches_current_step",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bulk_onboarding_batches_run_status",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_batch_rows_employee_id",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropIndex(
                name: "ix_bulk_onboarding_batch_rows_tenant_id_record_status",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bulk_onboarding_batch_rows_record_status",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropCheckConstraint(
                name: "ck_bulk_onboarding_batch_rows_update_status",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "imported_profile_encrypted",
                table: "onboarding_drafts");

            migrationBuilder.DropColumn(
                name: "archived_at",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "archived_by_id",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "current_revision_number",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "current_step",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "edit_version",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "last_activity_at",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "onboarded_count",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "run_number",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "run_status",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "unresolved_count",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "updated_employee_count",
                table: "bulk_onboarding_batches");

            migrationBuilder.DropColumn(
                name: "display_name",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "employee_id",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "employee_number",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "employee_updated_at",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "latest_revision_number",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "onboarded_at",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "record_status",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "update_status",
                table: "bulk_onboarding_batch_rows");

            migrationBuilder.DropColumn(
                name: "work_email",
                table: "bulk_onboarding_batch_rows");
        }
    }
}
