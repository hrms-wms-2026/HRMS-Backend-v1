using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using MonitoringNotificationType = ONEVO.Domain.Features.Monitoring.Notifications.Entities.NotificationType;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;

/// <summary>
/// Every notification event the product can send, registered in code. Built from the migration
/// inventory (docs/notifications/event-inventory.md): the shared in-app template codes plus the
/// monitoring tray alerts. Platform/security emails (invites, password reset, invoices) are not
/// tenant-routable and are deliberately absent.
/// </summary>
public static class NotificationEventCatalog
{
    /// <summary>The first event delivered through the orchestrator on all three channels.</summary>
    public const string FirstSliceEventKey = "work_approval_requested";

    /// <summary>
    /// Events cut over to INotificationOrchestrator - one owner per event, see docs/notifications/rollout.md. Grouped
    /// by module so a rollback removes one module's line. Not listed: the producer-less seeded codes and the
    /// monitoring tray alerts (they stay on the legacy monitoring tray transport).
    /// </summary>
    private static readonly HashSet<string> OrchestratorOwnedEvents = new(StringComparer.Ordinal)
    {
        // Work Management
        FirstSliceEventKey, "work_activity_recorded", "work_approval_decided", "work_monitor_alert", "work_monitor_alert_escalated",
        "work_sprint_completed", "work_sprint_incomplete", "work_sprint_achieved",
        "work_project_member_invited", "work_objective_invitation_created", "work_project_member_accepted",
        // Conversations
        "conversation_member_added", "conversation_mentioned",
        // Time & Attendance
        "attendance_correction_request_created", "attendance_correction_request_decided", "attendance_correction_request_cancelled",
        "work_area_change_request_created", "work_area_change_request_decided", "work_area_change_request_cancelled",
        // Leave
        "leave_request_approved", "leave_request_rejected", "leave_request_next_approval_required",
        "leave_request_cancelled_by_employee", "leave_request_cancelled_by_hr", "leave_request_partially_cancelled", "leave_request_decision_undone",
        // Calendar
        "calendar_event_participant_added", "calendar_event_updated", "calendar_event_cancelled", "calendar_event_resolution_requested",
        "calendar_event_replacement_nominated", "calendar_event_rsvp_accepted", "calendar_event_rsvp_rejected",
        "calendar_event_replacement_nominee", "calendar_event_participant_removed", "calendar_event_meeting_link_removed",
        "calendar_event_meeting_link_failed", "calendar_event_meeting_link_unknown", "calendar_event_meeting_unresolved",
        "calendar_event_meeting_cancel_failed", "calendar_connection_reauth_required", "calendar_connection_failed",
        "calendar_connection_sync_conflict", "calendar_event_reminder",
        "calendar_exception_detected", "calendar_exception_raised_for_you", "calendar_exception_escalated",
        // Planner (delegate task planning, 2026-11-11)
        "planner_block_planned_for_you", "planner_block_moved_for_you", "planner_block_removed_for_you",
        // Monitoring (in-app reviewer notices; not the tray alerts)
        "face_verification_override", "exception_alert_detected", "exception_alert_escalated",
        // Support (replies and status changes from Crownus support)
        "support_ticket_replied", "support_ticket_status_changed",
    };

    /// <summary>
    /// Owned events whose producer still sends its own email (leave emails to the employee-record address; calendar
    /// invite/update/cancel/removal emails with ICS). The catalog does not offer a second email for them.
    /// </summary>
    private static readonly HashSet<string> ProducerSendsOwnEmail = new(StringComparer.Ordinal)
    {
        "leave_request_approved", "leave_request_rejected",
        "leave_request_cancelled_by_employee", "leave_request_cancelled_by_hr", "leave_request_partially_cancelled",
        "calendar_event_participant_added", "calendar_event_updated", "calendar_event_cancelled",
        "calendar_event_participant_removed", "calendar_event_meeting_link_removed",
    };

    private const NotificationChannels OrchestratorChannels = NotificationChannels.InApp | NotificationChannels.Email | NotificationChannels.Tray;

    public static readonly IReadOnlyList<NotificationEventDefinition> All =
    [
        Shared("work_task_creation_request_created", "work_management", "Work task creation request created", [V("requesterName"), V("taskTitle"), V("objectiveName")]),
        Shared("work_task_creation_request_decided", "work_management", "Work task creation request decided", [V("decision"), V("taskTitle"), V("objectiveName")]),
        Shared("planner_block_planned_for_you", "work_management", "Planner time planned by your delegate",
            [V("delegateName"), V("taskTitle"), V("when")]),
        Shared("planner_block_moved_for_you", "work_management", "Planner time moved by your delegate",
            [V("delegateName"), V("taskTitle"), V("when")]),
        Shared("planner_block_removed_for_you", "work_management", "Planner time removed by your delegate",
            [V("delegateName"), V("taskTitle"), V("when")]),
        Shared("work_task_edit_request_decided", "work_management", "Work task edit request decided", [V("decision"), V("taskTitle"), V("objectiveName")]),
        Shared("work_task_status_change_request_created", "work_management", "Work task status change request created", [V("requesterName"), V("projectName")]),
        Shared("work_task_status_change_request_decided", "work_management", "Work task status change request decided", [V("decision"), V("projectName")]),
        Shared("work_allocation_extend_request_created", "work_management", "Work allocation extend request created", [V("requesterName"), V("requestedHours"), V("objectiveName")]),
        Shared("work_allocation_extend_request_decided", "work_management", "Work allocation extend request decided", [V("decision"), V("objectiveName")]),
        Shared("work_objective_edit_request_created", "work_management", "Work objective edit request created", [V("requesterName"), V("objectiveName")]),
        Shared("work_objective_edit_request_decided", "work_management", "Work objective edit request decided", [V("decision"), V("objectiveName")]),
        Shared("work_sprint_completed", "work_management", "Work sprint completed", [V("sprintName"), V("objectiveName")]),
        Shared("work_sprint_incomplete", "work_management", "Work sprint incomplete", [V("sprintName"), V("objectiveName")]),
        Shared("work_sprint_achieved", "work_management", "Work sprint achieved", [V("sprintName"), V("objectiveName")]),
        Shared("work_activity_recorded", "work_management", "Work activity recorded", [V("actorName"), V("actionLabel"), V("targetTitle")]),
        Shared("work_approval_requested", "work_management", "Work approval requested", [V("actorName", required: true), V("actionLabel", required: true), V("targetTitle", required: true)]),
        Shared("work_approval_decided", "work_management", "Work approval decided", [V("decision"), V("actorName"), V("actionLabel"), V("targetTitle")]),
        Shared("work_monitor_alert", "work_management", "Work monitor alert", [V("actionLabel"), V("targetTitle")]),
        Shared("conversation_member_added", "conversations", "Conversation member added", [V("actorName"), V("itemTitle")]),
        Shared("conversation_mentioned", "conversations", "Conversation mentioned", [V("actorName"), V("itemTitle")]),
        Shared("leave_request_approved", "leave", "Leave request approved", [V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared("leave_request_rejected", "leave", "Leave request rejected", [V("leaveTypeName"), V("startDate"), V("endDate"), V("reason")]),
        Shared("leave_request_next_approval_required", "leave", "Leave request next approval required", [V("employeeName"), V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared("leave_request_cancelled_by_employee", "leave", "Leave request cancelled by employee", [V("employeeName"), V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared("leave_request_cancelled_by_hr", "leave", "Leave request cancelled by hr", [V("cancelledByName"), V("leaveTypeName"), V("startDate"), V("endDate"), V("reason")]),
        Shared("leave_request_partially_cancelled", "leave", "Leave request partially cancelled", [V("leaveTypeName"), V("effectiveDate"), V("endDate"), V("restoredDays")]),
        Shared("face_verification_override", "monitoring", "Face verification override", [V("employeeName"), V("attempts"), V("action"), V("time"), V("reasons")]),
        Shared("exception_alert_detected", "monitoring", "Exception alert detected", [V("title"), V("employeeName"), V("description")]),
        Shared("exception_alert_escalated", "monitoring", "Exception alert escalated", [V("title"), V("employeeName"), V("description")]),
        Shared("attendance_correction_request_created", "time_attendance", "Attendance correction request created", [V("employeeName")]),
        Shared("attendance_correction_request_decided", "time_attendance", "Attendance correction request decided", [V("decision")]),
        Shared("attendance_correction_request_cancelled", "time_attendance", "Attendance correction request cancelled", []),
        Shared("work_area_change_request_created", "time_attendance", "Work area change request created", [V("employeeName"), V("requestedWorkArea"), V("date")]),
        Shared("work_area_change_request_decided", "time_attendance", "Work area change request decided", [V("decision"), V("date"), V("reviewComment")]),
        Shared("work_area_change_request_cancelled", "time_attendance", "Work area change request cancelled", [V("employeeName"), V("date")]),
        Shared("work_project_member_invited", "work_management", "Work project member invited", [V("inviterName"), V("projectName")]),
        Shared("work_objective_invitation_created", "work_management", "Work objective invitation created", [V("inviterName"), V("objectiveName"), V("inviteType")]),
        Shared("work_project_member_accepted", "work_management", "Work project member accepted", [V("accepterName"), V("projectName")]),
        Shared("calendar_event_participant_added", "calendar", "Calendar event participant added", [V("organizerName"), V("eventTitle"), V("eventDate")]),
        Shared("calendar_event_updated", "calendar", "Calendar event updated", [V("organizerName"), V("eventTitle")]),
        Shared("calendar_event_cancelled", "calendar", "Calendar event cancelled", [V("organizerName"), V("eventTitle")]),
        Shared("calendar_event_resolution_requested", "calendar", "Calendar event resolution requested", [V("responderName"), V("eventTitle"), V("reason")]),
        Shared("calendar_event_replacement_nominated", "calendar", "Calendar event replacement nominated", [V("responderName"), V("nomineeName"), V("eventTitle")]),
        Shared("calendar_event_rsvp_accepted", "calendar", "Calendar event rsvp accepted", [V("responderName"), V("eventTitle")]),
        Shared("calendar_event_rsvp_rejected", "calendar", "Calendar event rsvp rejected", [V("responderName"), V("eventTitle")]),
        Shared("calendar_event_replacement_nominee", "calendar", "Calendar event replacement nominee", [V("responderName"), V("eventTitle")]),
        Shared("calendar_event_participant_removed", "calendar", "Calendar event participant removed", [V("organizerName"), V("eventTitle")]),
        Shared("calendar_event_meeting_link_removed", "calendar", "Calendar event meeting link removed", [V("organizerName"), V("eventTitle")]),
        Shared("calendar_event_meeting_link_failed", "calendar", "Calendar event meeting link failed", [V("provider"), V("eventTitle")]),
        Shared("calendar_event_meeting_link_unknown", "calendar", "Calendar event meeting link unknown", [V("provider"), V("eventTitle")]),
        Shared("calendar_event_meeting_unresolved", "calendar", "Calendar event meeting unresolved", [V("provider"), V("eventTitle")]),
        Shared("calendar_event_meeting_cancel_failed", "calendar", "Calendar event meeting cancel failed", [V("provider"), V("eventTitle")]),
        Shared("calendar_connection_reauth_required", "calendar", "Calendar connection reauth required", [V("provider")]),
        Shared("calendar_connection_failed", "calendar", "Calendar connection failed", [V("provider")]),
        Shared("calendar_connection_sync_conflict", "calendar", "Calendar connection sync conflict", [V("provider")]),
        Shared("calendar_event_reminder", "calendar", "Calendar event reminder", [V("eventTitle"), V("eventTime")]),
        Shared("calendar_exception_detected", "calendar", "Calendar exception detected", [V("employeeName"), V("title"), V("description")]),
        Shared("calendar_exception_raised_for_you", "calendar", "Calendar exception raised for you", [V("title"), V("description")]),
        Shared("calendar_exception_escalated", "calendar", "Calendar exception escalated", [V("title"), V("description")]),
        Shared("work_monitor_alert_escalated", "work_management", "Work monitor alert escalated", [V("title"), V("message")]),
        Shared("leave_request_decision_undone", "leave", "Leave request decision undone", [V("decision"), V("leaveType"), V("startDate")]),
        Shared("support_ticket_replied", "support", "Support replied to a ticket", [V("subject", required: true), V("authorName", required: true)]),
        Shared("support_ticket_status_changed", "support", "Support ticket status changed", [V("subject", required: true), V("status", required: true)]),
        Monitoring(MonitoringNotificationType.BreakReminder, "Break reminder"),
        Monitoring(MonitoringNotificationType.LongIdleAlert, "Long idle alert"),
        Monitoring(MonitoringNotificationType.LowActivityAlert, "Low activity alert"),
        Monitoring(MonitoringNotificationType.FocusNudge, "Focus nudge"),
        Monitoring(MonitoringNotificationType.OutsideWorkLocationAlert, "Outside work location alert"),
        Monitoring(MonitoringNotificationType.BreakAllowanceExceeded, "Break allowance exceeded"),
        Monitoring(MonitoringNotificationType.IdentityVerificationAlert, "Identity verification alert"),
    ];

    private static readonly Dictionary<string, NotificationEventDefinition> ByKey =
        All.ToDictionary(e => e.Key, StringComparer.Ordinal);

    public static bool IsRegistered(string eventKey) => ByKey.ContainsKey(eventKey);

    public static bool TryGet(string eventKey, out NotificationEventDefinition definition)
        => ByKey.TryGetValue(eventKey, out definition!);

    public static NotificationEventDefinition Get(string eventKey)
        => ByKey.TryGetValue(eventKey, out var definition)
            ? definition
            : throw new KeyNotFoundException($"Notification event '{eventKey}' is not registered.");

    /// <summary>Catalog key for a legacy monitoring alert type, e.g. <c>monitoring_long_idle_alert</c>.</summary>
    public static string MonitoringEventKey(MonitoringNotificationType type) => "monitoring_" + ToSnakeCase(type.ToString());

    /// <summary>An event the shared dispatcher sends in-app. While the legacy dispatcher owns it, in-app is the only
    /// channel anything delivers, so it is the only one advertised. Once cut over to the orchestrator, email becomes
    /// and tray (generic tray transport) become available, both OFF by default.</summary>
    private static NotificationEventDefinition Shared(
        string key, string module, string displayName, IReadOnlyList<NotificationVariableDefinition> variables)
        => new(key, module, displayName,
            SupportedChannels: !OrchestratorOwnedEvents.Contains(key)
                ? NotificationChannels.InApp
                : ProducerSendsOwnEmail.Contains(key) ? OrchestratorChannels & ~NotificationChannels.Email : OrchestratorChannels,
            DefaultChannels: NotificationChannels.InApp,
            RequiredChannels: NotificationChannels.None,
            AllowedVariables: variables,
            AllowedRecipientRules: [NotificationRecipientRules.Default],
            AllowedActionKeys: [NotificationActionKeys.OpenRelated, NotificationActionKeys.None],
            OrchestratorOwned: OrchestratorOwnedEvents.Contains(key));

    /// <summary>A monitoring alert produced straight into the monitoring notification table and polled by the
    /// tray. Tray-only until its producer is migrated (Task 8).</summary>
    private static NotificationEventDefinition Monitoring(MonitoringNotificationType type, string displayName)
        => new(MonitoringEventKey(type), "monitoring", displayName,
            SupportedChannels: NotificationChannels.Tray,
            DefaultChannels: NotificationChannels.Tray,
            RequiredChannels: NotificationChannels.None,
            AllowedVariables: [V("title"), V("message")],
            AllowedRecipientRules: [NotificationRecipientRules.Default],
            AllowedActionKeys: [NotificationActionKeys.None]);

    private static NotificationVariableDefinition V(string key, bool required = false) => new(key, "string", required);

    private static string ToSnakeCase(string pascal)
        => string.Concat(pascal.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
