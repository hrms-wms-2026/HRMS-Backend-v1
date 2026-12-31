using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using MonitoringNotificationType = ONEVO.Domain.Features.Monitoring.Notifications.Entities.NotificationType;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;

/// <summary>
/// Every notification event the product can send, registered in code. Built from the migration
/// inventory (docs/notifications/event-inventory.md): the shared in-app template codes plus the
/// monitoring tray alerts. Platform/security emails (invites, password reset, invoices) are not
/// tenant-routable and are deliberately absent; <see cref="AlwaysSentEmails"/> lists them for the settings screen.
/// </summary>
public static class NotificationEventCatalog
{
    /// <summary>The first event delivered through the orchestrator on all three channels.</summary>
    public const string FirstSliceEventKey = "work_approval_requested";

    /// <summary>A new leave request is waiting for this approver (the first approvers; later ones get
    /// leave_request_next_approval_required).</summary>
    public const string LeaveRequestSubmittedEventKey = "leave_request_submitted";
    public const string OnboardingPositionApprovalRequestedEventKey = "onboarding_position_approval_requested";
    public const string OnboardingSeatIncreaseRequestedEventKey = "onboarding_seat_increase_requested";

    /// <summary>Someone posted in a chat. Sent by ConversationMessageNotificationOutboxHandler, which applies the chat
    /// alert rules (muted, already read, one alert per chat per minute).</summary>
    public const string ConversationMessageReceivedEventKey = "conversation_message_received";

    /// <summary>Settings row (group key, label) of every event shown in tenant settings. Events sharing a group are
    /// shown and saved as one row.</summary>
    private static readonly Dictionary<string, (string Group, string Label)> Groups = BuildGroups(
        ("work_approval_requests", "Approval requests", [FirstSliceEventKey]),
        ("work_approval_decisions", "Approval decisions", ["work_approval_decided"]),
        ("work_activity", "Activity on my work", ["work_activity_recorded"]),
        ("work_monitor_alerts", "Work monitor alerts", ["work_monitor_alert", "work_monitor_alert_escalated"]),
        ("work_sprint_results", "Sprint results", ["work_sprint_completed", "work_sprint_incomplete", "work_sprint_achieved"]),
        ("work_invitations", "Project and milestone invitations", ["work_project_member_invited", "work_objective_invitation_created"]),
        ("work_invitation_accepted", "Invitation accepted", ["work_project_member_accepted"]),
        ("conversation_added", "Added to a conversation", ["conversation_member_added"]),
        ("conversation_mentions", "Mentions", ["conversation_mentioned"]),
        ("conversation_messages", "Chat message popups", [ConversationMessageReceivedEventKey]),
        ("leave_to_approve", "Time off requests to approve", [LeaveRequestSubmittedEventKey, "leave_request_next_approval_required"]),
        ("leave_decisions", "Time off approved or rejected", ["leave_request_approved", "leave_request_rejected"]),
        ("leave_decision_undone", "Time off decision undone", ["leave_request_decision_undone"]),
        ("leave_cancellations", "Time off cancelled", ["leave_request_cancelled_by_employee", "leave_request_cancelled_by_hr", "leave_request_partially_cancelled"]),
        ("time_off_informed", "Colleagues' time off", ["time_off_informed", "time_off_informed_changed"]),
        ("time_off_cover", "Covering for a colleague", ["time_off_cover_asked", "time_off_cover_updated"]),
        ("attendance_to_approve", "Attendance requests to approve", ["attendance_correction_request_created", "work_area_change_request_created"]),
        ("attendance_request_updates", "Attendance request updates",
            ["attendance_correction_request_decided", "attendance_correction_request_cancelled", "attendance_clock_out_entered", "worked_time_off_reviewed", "work_area_change_request_decided", "work_area_change_request_cancelled"]),
        ("attendance_schedule", "Work schedule changes", ["employee_work_schedule_changed"]),
        ("onboarding_position_approvals", "Position access to approve", [OnboardingPositionApprovalRequestedEventKey]),
        ("onboarding_seat_increases", "Seat increase requests", [OnboardingSeatIncreaseRequestedEventKey]),
        ("calendar_invitations", "Meeting invitations and changes",
            ["calendar_event_participant_added", "calendar_event_updated", "calendar_event_cancelled", "calendar_event_participant_removed", "calendar_event_meeting_link_removed"]),
        ("calendar_responses", "Responses from attendees",
            ["calendar_event_rsvp_accepted", "calendar_event_rsvp_rejected", "calendar_event_resolution_requested", "calendar_event_replacement_nominated", "calendar_event_replacement_nominee"]),
        ("calendar_reminders", "Meeting reminders", ["calendar_event_reminder"]),
        ("calendar_exceptions", "Meeting exceptions", ["calendar_exception_detected", "calendar_exception_raised_for_you", "calendar_exception_escalated"]),
        ("calendar_reconnect", "Calendar needs reconnecting", ["calendar_connection_reauth_required"]),
        ("monitoring_face_overrides", "Face verification overrides", ["face_verification_override"]),
        ("monitoring_exceptions", "Exception alerts", ["exception_alert_detected", "exception_alert_escalated"]),
        ("support_updates", "Support ticket updates", ["support_ticket_replied", "support_ticket_status_changed"]));

    /// <summary>Not shown in tenant settings, always delivered with the catalog defaults (in-app): events nothing sends
    /// any more (task, allocation and objective requests go through work_approval_requested/decided), and technical
    /// faults the organizer sees in the event itself.</summary>
    private static readonly HashSet<string> HiddenEvents = new(StringComparer.Ordinal)
    {
        "work_task_creation_request_created", "work_task_creation_request_decided", "work_task_edit_request_decided",
        "work_task_status_change_request_created", "work_task_status_change_request_decided",
        "work_allocation_extend_request_created", "work_allocation_extend_request_decided",
        "work_objective_edit_request_created", "work_objective_edit_request_decided",
        "calendar_connection_failed", "calendar_connection_sync_conflict",
        "calendar_event_meeting_link_failed", "calendar_event_meeting_link_unknown",
        "calendar_event_meeting_unresolved", "calendar_event_meeting_cancel_failed",
    };

    /// <summary>Events a tenant cannot switch email off for: a broken calendar connection silently stops syncing until
    /// the person reconnects, so they must hear about it even when they are not in the app.</summary>
    private static readonly HashSet<string> EmailRequiredEvents = new(StringComparer.Ordinal)
    {
        "calendar_connection_reauth_required",
    };

    /// <summary>The emails every person or company gets whatever these settings say: account and security mail, and
    /// mail other products expect (calendar invites). Shown read-only so admins know they are sent.</summary>
    public static readonly IReadOnlyList<AlwaysSentEmail> AlwaysSentEmails =
    [
        new("employee_invite", "Employee invitation", "A new employee's invitation to set up their account."),
        new("password_reset", "Password reset", "The link a person asks for to reset their password."),
        new("position_access_request", "Position access request", "Asks the people who manage roles to approve a new employee's position access."),
        new("leave_decision", "Time off decision", "Tells the employee their time off was approved, rejected or cancelled."),
        new("calendar_invite", "Meeting invitations", "Calendar invites, updates and cancellations, with the calendar file attached."),
        new("invoice", "Invoices", "Billing invoices, sent to the company's billing contact."),
    ];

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
        "attendance_clock_out_entered", "worked_time_off_reviewed",
        "work_area_change_request_created", "work_area_change_request_decided", "work_area_change_request_cancelled",
        "employee_work_schedule_changed",
        // Leave
        "leave_request_approved", "leave_request_rejected", "leave_request_next_approval_required",
        "leave_request_cancelled_by_employee", "leave_request_cancelled_by_hr", "leave_request_partially_cancelled", "leave_request_decision_undone",
        LeaveRequestSubmittedEventKey, "time_off_informed", "time_off_informed_changed",
        "time_off_cover_asked", "time_off_cover_updated",
        // Onboarding (approval requests that also appear in the Inbox)
        OnboardingPositionApprovalRequestedEventKey, OnboardingSeatIncreaseRequestedEventKey,
        // Calendar
        "calendar_event_participant_added", "calendar_event_updated", "calendar_event_cancelled", "calendar_event_resolution_requested",
        "calendar_event_replacement_nominated", "calendar_event_rsvp_accepted", "calendar_event_rsvp_rejected",
        "calendar_event_replacement_nominee", "calendar_event_participant_removed", "calendar_event_meeting_link_removed",
        "calendar_event_meeting_link_failed", "calendar_event_meeting_link_unknown", "calendar_event_meeting_unresolved",
        "calendar_event_meeting_cancel_failed", "calendar_connection_reauth_required", "calendar_connection_failed",
        "calendar_connection_sync_conflict", "calendar_event_reminder",
        "calendar_exception_detected", "calendar_exception_raised_for_you", "calendar_exception_escalated",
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
        // The position access request email to every roles:manage holder (PositionChangeApprovalRequestEmail).
        OnboardingPositionApprovalRequestedEventKey,
    };

    /// <summary>
    /// Events that also pop up outside the open web app (tray or Web Push, DEC-251) unless the tenant chose otherwise:
    /// something waits for the person, or they were invited or added. A mention is not listed: the chat message that
    /// carries it already pops up (<see cref="ConversationMessageReceivedEventKey"/>), so it would pop up twice.
    /// </summary>
    private static readonly HashSet<string> PopupByDefaultEvents = new(StringComparer.Ordinal)
    {
        // Approvals and requests to decide
        FirstSliceEventKey, LeaveRequestSubmittedEventKey, "leave_request_next_approval_required",
        "attendance_correction_request_created", "work_area_change_request_created",
        OnboardingPositionApprovalRequestedEventKey, OnboardingSeatIncreaseRequestedEventKey,
        // Invitations (the calendar events share one settings row, so they share its defaults)
        "work_project_member_invited", "work_objective_invitation_created", "conversation_member_added",
        "calendar_event_participant_added", "calendar_event_updated", "calendar_event_cancelled",
        "calendar_event_participant_removed", "calendar_event_meeting_link_removed",
    };

    /// <summary>An old chat alert says nothing the unread badge does not: no pile of popups when the tray or the browser starts.</summary>
    private static readonly TimeSpan ChatMessagePopupLifetime = TimeSpan.FromMinutes(5);

    private const NotificationChannels PopupChannels = NotificationChannels.Tray | NotificationChannels.WebPush;
    private const NotificationChannels OrchestratorChannels = NotificationChannels.InApp | NotificationChannels.Email | PopupChannels;

    public static readonly IReadOnlyList<NotificationEventDefinition> All =
    [
        Shared("work_task_creation_request_created", "work_management", "Work task creation request created", [V("requesterName"), V("taskTitle"), V("objectiveName")]),
        Shared("work_task_creation_request_decided", "work_management", "Work task creation request decided", [V("decision"), V("taskTitle"), V("objectiveName")]),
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
        // Popup only: the open web app alerts from its own live message, and a bell entry per message would flood the bell.
        new(ConversationMessageReceivedEventKey, "conversations", "Chat message received",
            SupportedChannels: PopupChannels,
            DefaultChannels: PopupChannels,
            RequiredChannels: NotificationChannels.None,
            AllowedVariables: [V("actorName"), V("itemTitle"), V("preview")],
            AllowedRecipientRules: [NotificationRecipientRules.Default],
            AllowedActionKeys: [NotificationActionKeys.OpenRelated, NotificationActionKeys.None],
            OrchestratorOwned: true,
            Group: Groups[ConversationMessageReceivedEventKey].Group,
            GroupLabel: Groups[ConversationMessageReceivedEventKey].Label,
            PopupLifetime: ChatMessagePopupLifetime,
            WebAppAlertsItself: true),
        Shared("leave_request_approved", "leave", "Time off request approved", [V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared("leave_request_rejected", "leave", "Time off request rejected", [V("leaveTypeName"), V("startDate"), V("endDate"), V("reason")]),
        Shared("leave_request_next_approval_required", "leave", "Time off request next approval required", [V("employeeName"), V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared("leave_request_cancelled_by_employee", "leave", "Time off request cancelled by employee", [V("employeeName"), V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared("leave_request_cancelled_by_hr", "leave", "Time off request cancelled by hr", [V("cancelledByName"), V("leaveTypeName"), V("startDate"), V("endDate"), V("reason")]),
        Shared("leave_request_partially_cancelled", "leave", "Time off request partially cancelled", [V("leaveTypeName"), V("effectiveDate"), V("endDate"), V("restoredDays")]),
        // Never add the kind of time off or its reason here: the people told may not know them.
        Shared("time_off_informed", "leave", "A colleague will be away", [V("employeeName"), V("message", required: true)]),
        Shared("time_off_informed_changed", "leave", "A colleague's time off changed", [V("employeeName"), V("message", required: true)]),
        Shared("time_off_cover_asked", "leave", "Someone asks you to cover their tasks", [V("message", required: true)]),
        Shared("time_off_cover_updated", "leave", "Task cover changed", [V("message", required: true)]),
        Shared("face_verification_override", "monitoring", "Face verification override", [V("employeeName"), V("attempts"), V("action"), V("time"), V("reasons")]),
        Shared("exception_alert_detected", "monitoring", "Exception alert detected", [V("title"), V("employeeName"), V("description")]),
        Shared("exception_alert_escalated", "monitoring", "Exception alert escalated", [V("title"), V("employeeName"), V("description")]),
        Shared("attendance_correction_request_created", "time_attendance", "Attendance correction request created", [V("employeeName")]),
        Shared("attendance_correction_request_decided", "time_attendance", "Attendance correction request decided", [V("decision")]),
        Shared("attendance_correction_request_cancelled", "time_attendance", "Attendance correction request cancelled", []),
        Shared("worked_time_off_reviewed", "time_attendance", "Work during time off reviewed", [V("workDate"), V("reviewerName"), V("message")]),
        Shared("attendance_clock_out_entered", "time_attendance", "Clock-out entered by an approver", [V("enteredBy"), V("date"), V("time")]),
        Shared("work_area_change_request_created", "time_attendance", "Work area change request created", [V("employeeName"), V("requestedWorkArea"), V("date")]),
        Shared("work_area_change_request_decided", "time_attendance", "Work area change request decided", [V("decision"), V("date"), V("reviewComment")]),
        Shared("work_area_change_request_cancelled", "time_attendance", "Work area change request cancelled", [V("employeeName"), V("date")]),
        Shared("employee_work_schedule_changed", "time_attendance", "Employee work schedule changed", [V("effectiveFrom"), V("schedule")]),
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
        Shared("leave_request_decision_undone", "leave", "Time off request decision undone", [V("decision"), V("leaveType"), V("startDate")]),
        Shared(LeaveRequestSubmittedEventKey, "leave", "Time off request submitted", [V("employeeName"), V("leaveTypeName"), V("startDate"), V("endDate")]),
        Shared(OnboardingPositionApprovalRequestedEventKey, "onboarding", "Position access approval requested", [V("employeeName"), V("positionName")]),
        Shared(OnboardingSeatIncreaseRequestedEventKey, "onboarding", "Seat increase requested", [V("requesterName"), V("requestedSeats")]),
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
    /// and popups (tray, Web Push) become available; email is OFF by default, popups ON only for
    /// <see cref="PopupByDefaultEvents"/>.</summary>
    private static NotificationEventDefinition Shared(
        string key, string module, string displayName, IReadOnlyList<NotificationVariableDefinition> variables)
        => new(key, module, displayName,
            SupportedChannels: !OrchestratorOwnedEvents.Contains(key)
                ? NotificationChannels.InApp
                : ProducerSendsOwnEmail.Contains(key) ? OrchestratorChannels & ~NotificationChannels.Email : OrchestratorChannels,
            DefaultChannels: PopupByDefaultEvents.Contains(key)
                ? NotificationChannels.InApp | PopupChannels
                : NotificationChannels.InApp,
            RequiredChannels: EmailRequiredEvents.Contains(key) ? NotificationChannels.Email : NotificationChannels.None,
            AllowedVariables: variables,
            AllowedRecipientRules: [NotificationRecipientRules.Default],
            AllowedActionKeys: [NotificationActionKeys.OpenRelated, NotificationActionKeys.None],
            OrchestratorOwned: OrchestratorOwnedEvents.Contains(key),
            Group: Groups.TryGetValue(key, out var group) ? group.Group : key,
            GroupLabel: Groups.TryGetValue(key, out var labelled) ? labelled.Label : displayName,
            Hidden: HiddenEvents.Contains(key),
            SendsOwnEmail: OrchestratorOwnedEvents.Contains(key) && ProducerSendsOwnEmail.Contains(key));

    /// <summary>A monitoring alert produced straight into the monitoring notification table and polled by the
    /// tray. Tray-only until its producer is migrated (Task 8).</summary>
    private static NotificationEventDefinition Monitoring(MonitoringNotificationType type, string displayName)
        => new(MonitoringEventKey(type), "monitoring", displayName,
            SupportedChannels: NotificationChannels.Tray,
            DefaultChannels: NotificationChannels.Tray,
            RequiredChannels: NotificationChannels.None,
            AllowedVariables: [V("title"), V("message")],
            AllowedRecipientRules: [NotificationRecipientRules.Default],
            AllowedActionKeys: [NotificationActionKeys.None],
            Group: "monitoring_tray_alerts",
            GroupLabel: "Activity alerts on the tray app");

    private static Dictionary<string, (string Group, string Label)> BuildGroups(
        params (string Group, string Label, string[] EventKeys)[] groups)
    {
        var byEvent = new Dictionary<string, (string Group, string Label)>(StringComparer.Ordinal);
        foreach (var (groupKey, label, eventKeys) in groups)
            foreach (var eventKey in eventKeys)
                byEvent.Add(eventKey, (groupKey, label));
        return byEvent;
    }

    private static NotificationVariableDefinition V(string key, bool required = false) => new(key, "string", required);

    private static string ToSnakeCase(string pascal)
        => string.Concat(pascal.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
