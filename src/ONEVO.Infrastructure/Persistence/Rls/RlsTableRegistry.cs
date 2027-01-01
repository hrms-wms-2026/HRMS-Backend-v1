namespace ONEVO.Infrastructure.Persistence.Rls;

/// <summary>
/// Every table under tenant isolation and its rule. The list came from the policies PostgreSQL
/// really held (docs/reports/database/2026-11-07-postgres-policy-inventory.json), plus the four
/// tenant_id tables PostgreSQL left uncovered: billing_audit_logs, global_email_directory,
/// outbox_messages and position_access_templates.
/// </summary>
public static class RlsTableRegistry
{
    /// <summary>
    /// Tables created after the SQL Server baseline. Their own migration calls RlsSql.CreatePolicy,
    /// because on a fresh database the baseline AddRowLevelSecurity migration runs before they exist.
    /// </summary>
    public static IReadOnlyDictionary<string, RlsPredicate> AddedAfterBaseline { get; } =
        new Dictionary<string, RlsPredicate>(StringComparer.Ordinal)
        {
            // 20261112072239_AddPlatformSupport
            ["support_tickets"] = RlsPredicate.Tenant,
            ["support_ticket_comments"] = RlsPredicate.Tenant,
            ["support_ticket_attachments"] = RlsPredicate.Tenant,
            // AddRateLimitSettings (task 45): admin mode writes, system mode (the settings loader)
            // reads. Global and plan rows have a null tenant_id, so tenant mode never sees them.
            ["rate_limit_settings"] = RlsPredicate.TenantOrSystem,
            ["rate_limit_setting_changes"] = RlsPredicate.TenantOrSystem,
            // 20261120141304_AddInboxItems (task 37)
            ["inbox_items"] = RlsPredicate.Tenant,
            ["inbox_item_assignees"] = RlsPredicate.Tenant,
            // AddLeaveBlackoutPeriods (MTG-12)
            ["leave_blackout_periods"] = RlsPredicate.Tenant,
            // 20261209074241_AddEmployeeWorkSchedules
            ["employee_work_schedules"] = RlsPredicate.Tenant,
            // AddTenantIdToTaskAndEventLinks (SEC-00 finding 2): link tables that had no tenant_id
            ["task_assignments"] = RlsPredicate.Tenant,
            ["calendar_event_tasks"] = RlsPredicate.Tenant,
            ["calendar_event_objectives"] = RlsPredicate.Tenant,
            // 20261221094227_AddClockInRequired
            ["clock_in_exemptions"] = RlsPredicate.Tenant,
            // AddShifts
            ["shifts"] = RlsPredicate.Tenant,
            ["shift_times"] = RlsPredicate.Tenant,
            ["employee_shift_overrides"] = RlsPredicate.Tenant,
            ["shift_assignment_changes"] = RlsPredicate.Tenant,
            // AddTimeOffInformedPeople
            ["leave_request_informed_people"] = RlsPredicate.Tenant,
            // AddTimeOffTaskCover
            ["leave_task_covers"] = RlsPredicate.Tenant,
            ["leave_task_cover_tasks"] = RlsPredicate.Tenant,
            // AddTimeOffPolicyApprovers
            ["leave_policy_version_approvers"] = RlsPredicate.Tenant,
            // AddBulkOnboardingRuns
            ["bulk_onboarding_revisions"] = RlsPredicate.Tenant,
            ["bulk_onboarding_revision_rows"] = RlsPredicate.Tenant,
            ["bulk_onboarding_org_proposals"] = RlsPredicate.Tenant,
            ["bulk_onboarding_field_decisions"] = RlsPredicate.Tenant,
            ["bulk_onboarding_plans"] = RlsPredicate.Tenant,
            ["bulk_onboarding_jobs"] = RlsPredicate.Tenant,
            ["bulk_onboarding_actions"] = RlsPredicate.Tenant,
            ["bulk_onboarding_mapping_templates"] = RlsPredicate.Tenant,
            ["bulk_onboarding_events"] = RlsPredicate.Tenant,
        };

    /// <summary>
    /// SEC-00 finding 3 (DEC-269): platform tables with no tenant_id, readable and writable in admin and system mode
    /// only (RlsSql.CreatePlatformPolicy, migration AddPlatformTablePolicies). Not listed: tables a tenant request
    /// reads on purpose (platform_oauth_apps and their credentials, platform_service_keys, platform_announcements).
    /// </summary>
    public static IReadOnlyList<string> PlatformTables { get; } =
    [
        "platform_users",
        "platform_user_credentials",
        "platform_user_sessions",
        "platform_user_invites",
        "platform_user_roles",
        "platform_roles",
        "platform_role_permissions",
        "platform_permissions",
        "platform_auth_events",
        "platform_audit_logs",
        "payment_gateway_configs",
        "payment_gateway_country_routes",
        "payment_gateway_credentials",
    ];

    /// <summary>Every table under tenant isolation: the baseline plus everything added after it.</summary>
    public static IReadOnlyDictionary<string, RlsPredicate> Tables => AllTables;

    /// <summary>The tables the baseline AddRowLevelSecurity migration covers. Never add to this list.</summary>
    public static IReadOnlyDictionary<string, RlsPredicate> Baseline => BaselineTables;

    private static readonly IReadOnlyDictionary<string, RlsPredicate> BaselineTables =
        new Dictionary<string, RlsPredicate>(StringComparer.Ordinal)
        {
            ["billing_audit_logs"] = RlsPredicate.PlatformShared,
            ["global_email_directory"] = RlsPredicate.Tenant,
            ["outbox_messages"] = RlsPredicate.PlatformShared,
            ["position_access_templates"] = RlsPredicate.Tenant,
            ["access_grant_requests"] = RlsPredicate.Tenant,
            ["activity_daily_summary"] = RlsPredicate.Tenant,
            ["activity_raw_buffer"] = RlsPredicate.Tenant,
            ["activity_snapshots"] = RlsPredicate.Tenant,
            ["agent_commands"] = RlsPredicate.Tenant,
            ["app_usage_snapshots"] = RlsPredicate.Tenant,
            ["attendance_alert_deductions"] = RlsPredicate.Tenant,
            ["attendance_alerts"] = RlsPredicate.Tenant,
            ["attendance_corrections"] = RlsPredicate.Tenant,
            ["attendance_records"] = RlsPredicate.Tenant,
            ["audit_logs"] = RlsPredicate.Tenant,
            ["biometric_enrollment_attempts"] = RlsPredicate.Tenant,
            ["biometric_profiles"] = RlsPredicate.Tenant,
            ["break_records"] = RlsPredicate.Tenant,
            ["bulk_onboarding_batch_rows"] = RlsPredicate.Tenant,
            ["bulk_onboarding_batches"] = RlsPredicate.Tenant,
            ["calendar_event_activity_logs"] = RlsPredicate.Tenant,
            ["calendar_event_guests"] = RlsPredicate.Tenant,
            ["calendar_event_meeting_attendances"] = RlsPredicate.Tenant,
            ["calendar_event_meetings"] = RlsPredicate.Tenant,
            ["calendar_event_participant_rsvp_history"] = RlsPredicate.Tenant,
            ["calendar_event_participants"] = RlsPredicate.Tenant,
            ["calendar_event_reminders_sent"] = RlsPredicate.Tenant,
            ["calendar_events"] = RlsPredicate.Tenant,
            ["calendar_meeting_incidents"] = RlsPredicate.Tenant,
            ["checklist_templates"] = RlsPredicate.Tenant,
            ["clock_in_late_deduction_rules"] = RlsPredicate.Tenant,
            ["clock_in_policies"] = RlsPredicate.Tenant,
            ["conversation_favorites"] = RlsPredicate.Tenant,
            ["conversation_message_attachments"] = RlsPredicate.Tenant,
            ["conversation_message_hides"] = RlsPredicate.Tenant,
            ["conversation_message_mentions"] = RlsPredicate.Tenant,
            ["conversation_message_reactions"] = RlsPredicate.Tenant,
            ["conversation_message_revisions"] = RlsPredicate.Tenant,
            ["conversation_messages"] = RlsPredicate.Tenant,
            ["conversation_mutes"] = RlsPredicate.Tenant,
            ["conversation_participants"] = RlsPredicate.Tenant,
            ["conversations"] = RlsPredicate.Tenant,
            ["daily_work_location_confirmations"] = RlsPredicate.Tenant,
            ["dashboard_template_widget_layouts"] = RlsPredicate.Tenant,
            ["dashboard_template_widgets"] = RlsPredicate.Tenant,
            ["dashboard_templates"] = RlsPredicate.Tenant,
            ["dashboard_widget_layouts"] = RlsPredicate.Tenant,
            ["dashboard_widgets"] = RlsPredicate.Tenant,
            ["departments"] = RlsPredicate.Tenant,
            ["device_change_requests"] = RlsPredicate.Tenant,
            ["device_state_snapshots"] = RlsPredicate.Tenant,
            ["employee_addresses"] = RlsPredicate.Tenant,
            ["employee_bank_details"] = RlsPredicate.Tenant,
            ["employee_check_ins"] = RlsPredicate.Tenant,
            ["employee_checklist_tasks"] = RlsPredicate.Tenant,
            ["employee_dependents"] = RlsPredicate.Tenant,
            ["employee_emergency_contacts"] = RlsPredicate.Tenant,
            ["employee_hierarchy_closure"] = RlsPredicate.Tenant,
            ["employee_monitoring_overrides"] = RlsPredicate.Tenant,
            ["employee_work_locations"] = RlsPredicate.Tenant,
            ["employee_work_sessions"] = RlsPredicate.Tenant,
            ["employees"] = RlsPredicate.Tenant,
            ["entity_assets"] = RlsPredicate.Tenant,
            ["exceptions"] = RlsPredicate.Tenant,
            ["external_calendar_connections"] = RlsPredicate.Tenant,
            ["external_calendar_event_links"] = RlsPredicate.Tenant,
            ["face_verification_attempts"] = RlsPredicate.Tenant,
            ["feature_access_grants"] = RlsPredicate.Tenant,
            ["file_records"] = RlsPredicate.TenantStrict,
            ["file_upload_reservations"] = RlsPredicate.TenantStrict,
            ["holiday_calendar_settings"] = RlsPredicate.Tenant,
            ["inactivity_capture_attempts"] = RlsPredicate.Tenant,
            ["inbox_decision_journal"] = RlsPredicate.Tenant,
            ["invitation_tokens"] = RlsPredicate.Tenant,
            ["labels"] = RlsPredicate.Tenant,
            ["leave_approval_delegates"] = RlsPredicate.Tenant,
            ["leave_balance_audits"] = RlsPredicate.Tenant,
            ["leave_entitlements"] = RlsPredicate.Tenant,
            ["leave_policies"] = RlsPredicate.Tenant,
            ["leave_policy_assignments"] = RlsPredicate.Tenant,
            ["leave_policy_blackout_periods"] = RlsPredicate.Tenant,
            ["leave_policy_versions"] = RlsPredicate.Tenant,
            ["leave_request_approvers"] = RlsPredicate.Tenant,
            ["leave_request_day_allocations"] = RlsPredicate.Tenant,
            ["leave_request_documents"] = RlsPredicate.Tenant,
            ["leave_requests"] = RlsPredicate.Tenant,
            ["leave_types"] = RlsPredicate.Tenant,
            ["legal_acceptance_records"] = RlsPredicate.Tenant,
            ["legal_entities"] = RlsPredicate.Tenant,
            ["legal_login_challenges"] = RlsPredicate.Tenant,
            ["location_change_requests"] = RlsPredicate.Tenant,
            ["management_coverage_records"] = RlsPredicate.Tenant,
            ["meeting_action_items"] = RlsPredicate.Tenant,
            ["meeting_attendance_sessions"] = RlsPredicate.Tenant,
            ["meeting_details"] = RlsPredicate.Tenant,
            ["meeting_occurrence_attendees"] = RlsPredicate.Tenant,
            ["meeting_occurrence_suppressions"] = RlsPredicate.Tenant,
            ["meeting_series"] = RlsPredicate.Tenant,
            ["meeting_series_links"] = RlsPredicate.Tenant,
            ["meeting_signals"] = RlsPredicate.Tenant,
            ["mfa_challenges"] = RlsPredicate.Tenant,
            ["monitoring_evidence_assets"] = RlsPredicate.Tenant,
            ["monitoring_face_scans"] = RlsPredicate.Tenant,
            ["monitoring_feature_toggles"] = RlsPredicate.Tenant,
            ["monitoring_notifications"] = RlsPredicate.Tenant,
            ["monitoring_permission_consents"] = RlsPredicate.Tenant,
            ["monitoring_policy_overrides"] = RlsPredicate.Tenant,
            ["notification_deliveries"] = RlsPredicate.Tenant,
            ["notifications"] = RlsPredicate.Tenant,
            ["objectives"] = RlsPredicate.Tenant,
            ["offboarding_records"] = RlsPredicate.Tenant,
            ["offboarding_task_bypass_requests"] = RlsPredicate.Tenant,
            ["onboarding_drafts"] = RlsPredicate.Tenant,
            ["password_reset_tokens"] = RlsPredicate.Tenant,
            ["personal_calendar_events"] = RlsPredicate.Tenant,
            ["planned_task_blocks"] = RlsPredicate.Tenant,
            ["position_assignments"] = RlsPredicate.Tenant,
            ["position_reporting_history"] = RlsPredicate.Tenant,
            ["positions"] = RlsPredicate.Tenant,
            ["presence_sessions"] = RlsPredicate.Tenant,
            ["project_categories"] = RlsPredicate.Tenant,
            ["project_member_invitations"] = RlsPredicate.Tenant,
            ["project_members"] = RlsPredicate.Tenant,
            ["projects"] = RlsPredicate.Tenant,
            ["refresh_tokens"] = RlsPredicate.Tenant,
            ["release_calendar"] = RlsPredicate.Tenant,
            ["reporting_manager_changes"] = RlsPredicate.Tenant,
            ["role_permissions"] = RlsPredicate.Tenant,
            ["roles"] = RlsPredicate.Tenant,
            ["seat_increase_requests"] = RlsPredicate.Tenant,
            ["sessions"] = RlsPredicate.Sessions,
            ["sprint_activity_logs"] = RlsPredicate.Tenant,
            ["sprints"] = RlsPredicate.Tenant,
            ["subscription_invoices"] = RlsPredicate.Tenant,
            ["task_categories"] = RlsPredicate.Tenant,
            ["task_clocking_sessions"] = RlsPredicate.Tenant,
            ["task_comment_logs"] = RlsPredicate.Tenant,
            ["task_comment_reactions"] = RlsPredicate.Tenant,
            ["task_comments"] = RlsPredicate.Tenant,
            ["task_drafts"] = RlsPredicate.Tenant,
            ["task_edit_logs"] = RlsPredicate.Tenant,
            ["task_percentage_logs"] = RlsPredicate.Tenant,
            ["task_status_change_logs"] = RlsPredicate.Tenant,
            ["task_statuses"] = RlsPredicate.Tenant,
            ["tasks"] = RlsPredicate.Tenant,
            ["tenant_auth_policies"] = RlsPredicate.Users,
            ["tenant_configuration_template_applications"] = RlsPredicate.Tenant,
            ["tenant_integration_credentials"] = RlsPredicate.Tenant,
            ["tenant_notification_rules"] = RlsPredicate.Tenant,
            ["tenant_one_time_charges"] = RlsPredicate.Tenant,
            ["tenant_provisioning_states"] = RlsPredicate.Tenant,
            ["tenant_session_exchange_challenges"] = RlsPredicate.Tenant,
            ["tenant_setup_selections"] = RlsPredicate.Tenant,
            ["tenant_status_histories"] = RlsPredicate.Tenant,
            ["tenant_storage_stats"] = RlsPredicate.Tenant,
            ["tenant_subscriptions"] = RlsPredicate.Tenant,
            ["tenant_work_modes"] = RlsPredicate.Tenant,
            ["tray_activation_codes"] = RlsPredicate.TenantOrSystem,
            ["tray_device_refresh_tokens"] = RlsPredicate.TenantOrSystem,
            ["tray_device_registrations"] = RlsPredicate.TenantOrSystem,
            ["user_dashboards"] = RlsPredicate.Tenant,
            ["user_external_identities"] = RlsPredicate.Users,
            ["user_integration_connections"] = RlsPredicate.Tenant,
            ["user_mfa"] = RlsPredicate.Tenant,
            ["user_permission_overrides"] = RlsPredicate.Tenant,
            ["user_roles"] = RlsPredicate.Tenant,
            ["users"] = RlsPredicate.Users,
            ["versions"] = RlsPredicate.Tenant,
            ["wm_approval_requests"] = RlsPredicate.Tenant,
            ["wm_module_hour_summaries"] = RlsPredicate.Tenant,
            ["wm_monitor_alerts"] = RlsPredicate.Tenant,
            ["wm_notification_log"] = RlsPredicate.Tenant,
            ["wm_task_rate_settings"] = RlsPredicate.Tenant,
            ["work_area_change_requests"] = RlsPredicate.TenantStrict,
        };

    // Declared after BaselineTables and AddedAfterBaseline: static initializers run in textual order.
    private static readonly IReadOnlyDictionary<string, RlsPredicate> AllTables =
        BaselineTables.Concat(AddedAfterBaseline).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
}
