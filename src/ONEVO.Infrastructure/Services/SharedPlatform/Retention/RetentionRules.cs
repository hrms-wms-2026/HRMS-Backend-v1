using Microsoft.Extensions.Configuration;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Retention;

/// <summary>
/// One table's retention rule (task 30, periods approved in DEC-143).
/// <para><see cref="Where"/> is a fixed T-SQL filter on alias <c>t</c> that must use <c>@cutoff</c>
/// (a <c>datetimeoffset</c>); it is code, never input. Rows other tables still point at (NO ACTION foreign
/// keys) are excluded with <c>NOT EXISTS</c>, so a purge never fails on a constraint.</para>
/// </summary>
public sealed record RetentionRule(string Group, string Table, int DefaultDays, string Where, bool HasTenantId = true);

/// <summary>
/// The tables that grow with time and how long each is kept. Order matters: a table is purged before the
/// table its rows point at (deliveries before notifications). Not listed on purpose, see
/// <c>docs/deployment/data-retention.md</c>: legal and audit records (kept), chat messages (kept), and rows that
/// point at stored files (face scans, verification photos, upload reservations), which need the file deleted too.
/// </summary>
public static class RetentionRules
{
    public const string SettingsSection = "Retention";

    /// <summary><c>Retention:{group}:Days</c>; 0 or less turns the group off.</summary>
    public static string DaysKey(string group) => $"{SettingsSection}:{group}:Days";

    public static int DaysFor(RetentionRule rule, IConfiguration configuration)
        => configuration.GetValue(DaysKey(rule.Group), rule.DefaultDays);

    private const string NotReferenced = "NOT EXISTS (SELECT 1 FROM [{0}] x WHERE x.[{1}] = t.[id])";

    private static string AndNotReferenced(string where, string table, string column)
        => $"{where} AND {string.Format(NotReferenced, table, column)}";

    public static IReadOnlyList<RetentionRule> All { get; } =
    [
        // Monitoring: one row per employee every 150 s; daily totals stay in activity_daily_summary.
        new("monitoring_snapshots", "activity_snapshots", 90, "t.[captured_at] < @cutoff"),
        new("monitoring_snapshots", "app_usage_snapshots", 90, "t.[captured_at] < @cutoff"),
        new("monitoring_snapshots", "device_state_snapshots", 90, "t.[captured_at] < @cutoff"),
        new("biometric_attempts", "inactivity_capture_attempts", 90, "t.[created_at] < @cutoff"),
        new("biometric_attempts", "biometric_enrollment_attempts", 90, "t.[created_at] < @cutoff"),
        new("monitoring_notifications", "monitoring_notifications", 90, "t.[created_at] < @cutoff"),
        new("activity_daily_summaries", "activity_daily_summary", 760, "t.[date] < CAST(@cutoff AS date)"),
        new("resolved_alerts", "exceptions", 395,
            AndNotReferenced("t.[resolved_at] < @cutoff", "calendar_meeting_incidents", "exception_id")),
        new("resolved_alerts", "wm_monitor_alerts", 395, "t.[resolved_at] < @cutoff"),
        new("resolved_alerts", "attendance_alerts", 395, "t.[resolved_at] < @cutoff"),
        new("presence_sessions", "presence_sessions", 395,
            AndNotReferenced("t.[date] < CAST(@cutoff AS date)", "attendance_corrections", "presence_session_id")),
        new("agent_commands", "agent_commands", 30,
            AndNotReferenced("COALESCE(t.[completed_at], t.[expires_at]) < @cutoff", "monitoring_evidence_assets", "agent_command_id")),

        // Work management: the planner looks forward; old blocks are not opened again.
        new("planned_task_blocks", "planned_task_blocks", 395, "t.[end_at] < @cutoff"),

        // Notifications: deliveries first, then the notifications nothing points at any more.
        new("notification_deliveries", "notification_deliveries", 30, "t.[created_at] < @cutoff"),
        new("notifications_read", "notifications", 90,
            AndNotReferenced("t.[is_read] = 1 AND COALESCE(t.[read_at], t.[created_at]) < @cutoff", "notification_deliveries", "notification_id")),
        new("notifications_unread", "notifications", 180,
            AndNotReferenced("t.[is_read] = 0 AND t.[created_at] < @cutoff", "notification_deliveries", "notification_id")),
        new("inbox_decision_journal", "inbox_decision_journal", 395,
            AndNotReferenced("t.[decided_at] < @cutoff", "inbox_decision_journal", "reverted_by_journal_id")),
        new("calendar_reminders_sent", "calendar_event_reminders_sent", 30, "t.[sent_at] < @cutoff"),

        // Sign-in state: 30 days after it expired or was revoked.
        new("expired_sessions", "sessions", 30, "t.[expires_at] < @cutoff"),
        new("expired_sessions", "refresh_tokens", 30,
            AndNotReferenced("(t.[expires_at] < @cutoff OR t.[revoked_at] < @cutoff)", "refresh_tokens", "replaced_by_id")),
        new("expired_sessions", "platform_user_sessions", 30, "(t.[expires_at] < @cutoff OR t.[revoked_at] < @cutoff)",
            HasTenantId: false),
        new("expired_sessions", "tray_device_refresh_tokens", 30, "(t.[expires_at] < @cutoff OR t.[revoked_at] < @cutoff)"),

        // One-time codes: 7 days after they expired.
        new("one_time_codes", "password_reset_tokens", 7, "t.[expires_at] < @cutoff"),
        new("one_time_codes", "mfa_challenges", 7, "t.[expires_at] < @cutoff"),
        new("one_time_codes", "legal_login_challenges", 7,
            AndNotReferenced("t.[expires_at] < @cutoff", "legal_login_challenges", "superseded_by_id")),
        new("one_time_codes", "tray_activation_codes", 7, "t.[expires_at] < @cutoff"),
    ];
}
