using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.Auth.Entities;
using PersonalCalendarEvent = ONEVO.Domain.Features.Calendar.Entities.CalendarEvent;
using PersonalCalendarEventParticipant = ONEVO.Domain.Features.Calendar.Entities.CalendarEventParticipant;
using ExternalCalendarConnection = ONEVO.Domain.Features.Calendar.Entities.ExternalCalendarConnection;
using ExternalCalendarEventLink = ONEVO.Domain.Features.Calendar.Entities.ExternalCalendarEventLink;
using HolidayCalendarSettings = ONEVO.Domain.Features.Calendar.Entities.HolidayCalendarSettings;
using CalendarEventMeeting = ONEVO.Domain.Features.Calendar.Entities.CalendarEventMeeting;
using CalendarEventMeetingAttendance = ONEVO.Domain.Features.Calendar.Entities.CalendarEventMeetingAttendance;
using CalendarEventGuest = ONEVO.Domain.Features.Calendar.Entities.CalendarEventGuest;
using TimeAttendanceWorkMode = ONEVO.Domain.Features.TimeAttendance.Entities.WorkMode;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.DevPlatform.Compliance.Entities;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using ONEVO.Domain.Features.DevPlatform.SystemConfig.IntegrationCatalog.Entities;
using ONEVO.Domain.Features.SharedPlatform.TenantIntegrations.Entities;
using ONEVO.Domain.Features.DevPlatform.SystemConfig.PlatformOAuthApps.Entities;
using ONEVO.Domain.Features.DevPlatform.SystemConfig.PlatformProviders.Entities;
using ONEVO.Domain.Features.DevPlatform.SystemConfig.PlatformServiceKeys.Entities;
using ONEVO.Domain.Features.DevPlatform.SystemConfig.TrayReleases.Entities;
using ONEVO.Domain.Features.SharedPlatform.PaymentGateway.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.SharedPlatform.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Domain.Features.Monitoring.ActivityMonitoring.Entities;
using MonitoringException = ONEVO.Domain.Features.Monitoring.Exceptions.Entities.Exception;
using ONEVO.Domain.Features.Monitoring.CheckIn.Entities;
using ONEVO.Domain.Features.Monitoring.Screenshots.Entities;
using ONEVO.Domain.Features.Monitoring.Settings.Entities;
using ONEVO.Domain.Features.Monitoring.TrayActivation.Entities;
using MonitoringNotification = ONEVO.Domain.Features.Monitoring.Notifications.Entities.Notification;
using ONEVO.Domain.Features.Monitoring.WorkSessions.Entities;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;
using ONEVO.Domain.Features.Storage.File.Entities;
using ONEVO.Domain.Features.Storage.Quota.Entities;
using ONEVO.Domain.Features.WorkManagement.Approvals.Entities;
using ONEVO.Domain.Features.WorkManagement.Notifications.Entities;
using ONEVO.Domain.Features.WorkManagement.Monitoring.Entities;
using ONEVO.Domain.Features.WorkManagement.CalendarEvents.Entities;
using ONEVO.Domain.Features.WorkManagement.Labels.Entities;

using ONEVO.Domain.Features.WorkManagement.Objectives.Entities;
using ONEVO.Domain.Features.WorkManagement.ProjectInvitations.Entities;
using ONEVO.Domain.Features.WorkManagement.ProjectMembers.Entities;
using ONEVO.Domain.Features.WorkManagement.Projects.Entities;
using ONEVO.Domain.Features.WorkManagement.ReleaseCalendar.Entities;
using ONEVO.Domain.Features.WorkManagement.Sprints.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using TaskStatusEntity = ONEVO.Domain.Features.WorkManagement.Tasks.Entities.TaskStatus;
using ONEVO.Domain.Features.WorkManagement.Versions.Entities;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Blackout.Entities;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.Leave.Type.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.Persistence.Interceptors;

namespace ONEVO.Infrastructure.Persistence;

public class ApplicationDbContext : DbContext
{
    private readonly AuditableEntityInterceptor _auditInterceptor;
    private readonly SoftDeleteInterceptor _softDeleteInterceptor;
    private readonly DomainEventDispatchInterceptor _domainEventInterceptor;
    private readonly ITenantContext _tenantContext;

    /// <summary>Meeting rows to check at commit. See MeetingIntegrityInterceptor.</summary>
    public HashSet<Guid> PendingMeetingTaskIds { get; } = [];

    public HashSet<Guid> PendingMeetingSeriesIds { get; } = [];

    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        AuditableEntityInterceptor auditInterceptor,
        SoftDeleteInterceptor softDeleteInterceptor,
        DomainEventDispatchInterceptor domainEventInterceptor,
        ITenantContext tenantContext)
        : base(options)
    {
        _auditInterceptor = auditInterceptor;
        _softDeleteInterceptor = softDeleteInterceptor;
        _domainEventInterceptor = domainEventInterceptor;
        _tenantContext = tenantContext;
    }

    /// <summary>
    /// Read by the tenant HasQueryFilter below via a reference to `this`, not
    /// a captured ITenantContext service instance. EF Core caches the
    /// compiled model once per process (keyed by DbContext CLR type), so a
    /// filter that closes over a specific scoped service object freezes that
    /// object's state for every later ApplicationDbContext instance in the
    /// process. A filter that instead references DbContext instance
    /// properties is resolved per DbContext instance at query time - EF Core
    /// treats `this`-typed constants in a query filter specially and
    /// substitutes the actual executing context, not the one that happened
    /// to build the model first.
    /// </summary>
    public bool IsTenantFilterActive => _tenantContext.ContextMode == TenantContextMode.Tenant;

    /// <summary>See remarks on <see cref="IsTenantFilterActive"/>.</summary>
    public Guid CurrentTenantId => _tenantContext.TenantId;

    // Monitoring - Tray App Activation
    public DbSet<TrayActivationCode> TrayActivationCodes => Set<TrayActivationCode>();
    public DbSet<TrayDeviceRegistration> TrayDeviceRegistrations => Set<TrayDeviceRegistration>();
    public DbSet<TrayDeviceRefreshToken> TrayDeviceRefreshTokens => Set<TrayDeviceRefreshToken>();
    public DbSet<TrayDeviceAuthorization> TrayDeviceAuthorizations => Set<TrayDeviceAuthorization>();
    public DbSet<DeviceChangeRequest> DeviceChangeRequests => Set<DeviceChangeRequest>();

    // Monitoring - Employee Check-In
    public DbSet<EmployeeCheckIn> EmployeeCheckIns => Set<EmployeeCheckIn>();
    public DbSet<MonitoringFaceScan> MonitoringFaceScans => Set<MonitoringFaceScan>();
    public DbSet<FaceVerificationAttempt> FaceVerificationAttempts => Set<FaceVerificationAttempt>();

    // Monitoring - Work Sessions (clock-in/break/clock-out)
    public DbSet<EmployeeWorkSession> EmployeeWorkSessions => Set<EmployeeWorkSession>();

    // Monitoring - Activity (keyboard/mouse counts)
    public DbSet<ActivitySnapshot> ActivitySnapshots => Set<ActivitySnapshot>();
    public DbSet<ActivityRawBuffer> ActivityRawBuffers => Set<ActivityRawBuffer>();
    public DbSet<ActivityDailySummary> ActivityDailySummaries => Set<ActivityDailySummary>();
    public DbSet<MonitoringException> Exceptions => Set<MonitoringException>();
    public DbSet<ONEVO.Domain.Features.Monitoring.AppUsage.Entities.AppUsageSnapshot> AppUsageSnapshots => Set<ONEVO.Domain.Features.Monitoring.AppUsage.Entities.AppUsageSnapshot>();
    public DbSet<ONEVO.Domain.Features.Monitoring.DeviceState.Entities.DeviceStateSnapshot> DeviceStateSnapshots => Set<ONEVO.Domain.Features.Monitoring.DeviceState.Entities.DeviceStateSnapshot>();
    public DbSet<ONEVO.Domain.Features.Monitoring.Meetings.Entities.MeetingSignal> MeetingSignals => Set<ONEVO.Domain.Features.Monitoring.Meetings.Entities.MeetingSignal>();
    public DbSet<ONEVO.Domain.Features.DevPlatform.AppCatalog.Entities.GlobalApplication> GlobalApplications => Set<ONEVO.Domain.Features.DevPlatform.AppCatalog.Entities.GlobalApplication>();
    public DbSet<ONEVO.Domain.Features.Monitoring.Biometrics.Entities.BiometricEnrollmentAttempt> BiometricEnrollmentAttempts => Set<ONEVO.Domain.Features.Monitoring.Biometrics.Entities.BiometricEnrollmentAttempt>();
    public DbSet<ONEVO.Domain.Features.Monitoring.Biometrics.Entities.BiometricProfile> BiometricProfiles => Set<ONEVO.Domain.Features.Monitoring.Biometrics.Entities.BiometricProfile>();
    public DbSet<ONEVO.Domain.Features.Monitoring.PermissionConsent.Entities.MonitoringPermissionConsent> MonitoringPermissionConsents => Set<ONEVO.Domain.Features.Monitoring.PermissionConsent.Entities.MonitoringPermissionConsent>();
    public DbSet<MonitoringNotification> MonitoringNotifications => Set<MonitoringNotification>();

    // Monitoring - Feature toggles & overrides
    public DbSet<MonitoringFeatureToggles> MonitoringFeatureToggles => Set<MonitoringFeatureToggles>();
    public DbSet<EmployeeMonitoringOverride> EmployeeMonitoringOverrides => Set<EmployeeMonitoringOverride>();
    public DbSet<MonitoringPolicyOverride> MonitoringPolicyOverrides => Set<MonitoringPolicyOverride>();
    /// <summary>Improvements task 36: the one monitoring settings table. The three tables above are kept for one release and unused.</summary>
    public DbSet<MonitoringSetting> MonitoringSettings => Set<MonitoringSetting>();

    // Monitoring - Screenshots & agent commands
    public DbSet<MonitoringEvidenceAsset> MonitoringEvidenceAssets => Set<MonitoringEvidenceAsset>();
    public DbSet<AgentCommand> AgentCommands => Set<AgentCommand>();
    public DbSet<InactivityCaptureAttempt> InactivityCaptureAttempts => Set<InactivityCaptureAttempt>();

    // Infrastructure
    public DbSet<User> Users => Set<User>();

    // Storage quota (Phase 1 tenant_storage_stats)
    public DbSet<TenantStorageStats> TenantStorageStats => Set<TenantStorageStats>();

    // Storage files (Phase 1 file_records + file_upload_reservations)
    public DbSet<FileRecord> FileRecords => Set<FileRecord>();
    public DbSet<FileUploadReservation> FileUploadReservations => Set<FileUploadReservation>();

    // Auth
    public DbSet<RoleTemplate> RoleTemplates => Set<RoleTemplate>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<PermissionChange> PermissionChanges => Set<PermissionChange>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserPermissionOverride> UserPermissionOverrides => Set<UserPermissionOverride>();
    public DbSet<FeatureAccessGrant> FeatureAccessGrants => Set<FeatureAccessGrant>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<UserMfa> UserMfas => Set<UserMfa>();
    public DbSet<MfaChallenge> MfaChallenges => Set<MfaChallenge>();
    public DbSet<LoginWorkspaceSelectionChallenge> LoginWorkspaceSelectionChallenges => Set<LoginWorkspaceSelectionChallenge>();
    public DbSet<LegalLoginChallenge> LegalLoginChallenges => Set<LegalLoginChallenge>();
    public DbSet<TenantSessionExchangeChallenge> TenantSessionExchangeChallenges => Set<TenantSessionExchangeChallenge>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<LegalDocumentVersion> LegalDocumentVersions => Set<LegalDocumentVersion>();
    public DbSet<ONEVO.Domain.Features.DevPlatform.Support.Entities.PlatformAnnouncement> PlatformAnnouncements
        => Set<ONEVO.Domain.Features.DevPlatform.Support.Entities.PlatformAnnouncement>();
    public DbSet<ONEVO.Domain.Features.DevPlatform.Support.Entities.SupportTicket> SupportTickets
        => Set<ONEVO.Domain.Features.DevPlatform.Support.Entities.SupportTicket>();
    public DbSet<ONEVO.Domain.Features.DevPlatform.Support.Entities.SupportTicketComment> SupportTicketComments
        => Set<ONEVO.Domain.Features.DevPlatform.Support.Entities.SupportTicketComment>();
    public DbSet<ONEVO.Domain.Features.DevPlatform.Support.Entities.SupportTicketAttachment> SupportTicketAttachments
        => Set<ONEVO.Domain.Features.DevPlatform.Support.Entities.SupportTicketAttachment>();
    public DbSet<LegalAcceptanceRecord> LegalAcceptanceRecords => Set<LegalAcceptanceRecord>();
    public DbSet<UserExternalIdentity> UserExternalIdentities => Set<UserExternalIdentity>();
    public DbSet<TenantAuthPolicy> TenantAuthPolicies => Set<TenantAuthPolicy>();
    public DbSet<InvitationToken> InvitationTokens => Set<InvitationToken>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<PositionReportingHistory> PositionReportingHistories => Set<PositionReportingHistory>();
    public DbSet<ManagementCoverageRecord> ManagementCoverageRecords => Set<ManagementCoverageRecord>();
    public DbSet<PositionAccessTemplate> PositionAccessTemplates => Set<PositionAccessTemplate>();

    // Developer Platform (canonical Phase 1 inventory tables)
    public DbSet<PlatformUser> PlatformUsers => Set<PlatformUser>();
    public DbSet<PlatformUserCredential> PlatformUserCredentials => Set<PlatformUserCredential>();
    public DbSet<PlatformUserInvite> PlatformUserInvites => Set<PlatformUserInvite>();
    public DbSet<PlatformRole> PlatformRoles => Set<PlatformRole>();
    public DbSet<PlatformPermission> PlatformPermissions => Set<PlatformPermission>();
    public DbSet<PlatformRolePermission> PlatformRolePermissions => Set<PlatformRolePermission>();
    public DbSet<PlatformUserRole> PlatformUserRoles => Set<PlatformUserRole>();
    public DbSet<PlatformUserSession> PlatformUserSessions => Set<PlatformUserSession>();
    public DbSet<PlatformAuthEvent> PlatformAuthEvents => Set<PlatformAuthEvent>();
    public DbSet<ONEVO.Domain.Features.DevPlatform.Audit.Entities.PlatformAuditLog> PlatformAuditLogs
        => Set<ONEVO.Domain.Features.DevPlatform.Audit.Entities.PlatformAuditLog>();

    // Developer Platform
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantStatusHistory> TenantStatusHistories => Set<TenantStatusHistory>();

    // SharedPlatform
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<ONEVO.Domain.Features.SharedPlatform.RateLimiting.Entities.RateLimitSetting> RateLimitSettings
        => Set<ONEVO.Domain.Features.SharedPlatform.RateLimiting.Entities.RateLimitSetting>();
    public DbSet<ONEVO.Domain.Features.SharedPlatform.RateLimiting.Entities.RateLimitSettingChange> RateLimitSettingChanges
        => Set<ONEVO.Domain.Features.SharedPlatform.RateLimiting.Entities.RateLimitSettingChange>();
    public DbSet<ModuleCatalogItem> ModuleCatalog => Set<ModuleCatalogItem>();
    public DbSet<ModuleFeature> ModuleFeatures => Set<ModuleFeature>();
    public DbSet<ModulePermissionOwnership> ModulePermissionOwnerships => Set<ModulePermissionOwnership>();
    public DbSet<ModuleCatalogPriceHistory> ModuleCatalogPriceHistories => Set<ModuleCatalogPriceHistory>();
    public DbSet<TenantSubscription> TenantSubscriptions => Set<TenantSubscription>();
    public DbSet<TenantProvisioningState> TenantProvisioningStates => Set<TenantProvisioningState>();
    public DbSet<TenantSetupSelection> TenantSetupSelections => Set<TenantSetupSelection>();
    public DbSet<TenantOneTimeCharge> TenantOneTimeCharges => Set<TenantOneTimeCharge>();
    public DbSet<SubscriptionInvoice> SubscriptionInvoices => Set<SubscriptionInvoice>();
    public DbSet<BillingAuditLog> BillingAuditLogs => Set<BillingAuditLog>();

    // System Config - Payment Gateway (Phase 1 canonical tables)
    public DbSet<PaymentGatewayConfig> PaymentGatewayConfigs => Set<PaymentGatewayConfig>();
    public DbSet<PaymentGatewayCredential> PaymentGatewayCredentials => Set<PaymentGatewayCredential>();
    public DbSet<PaymentGatewayCountryRoute> PaymentGatewayCountryRoutes => Set<PaymentGatewayCountryRoute>();

    // System Config - Platform Service Keys (Phase 1 canonical table)
    public DbSet<PlatformServiceKey> PlatformServiceKeys => Set<PlatformServiceKey>();
    public DbSet<TrayAppRelease> TrayAppReleases => Set<TrayAppRelease>();

    // System Config - Provider Catalog (Phase 1 canonical table)
    public DbSet<PlatformProvider> PlatformProviders => Set<PlatformProvider>();

    // System Config - Platform OAuth Apps (Phase 1 canonical tables)
    public DbSet<PlatformOAuthApp> PlatformOAuthApps => Set<PlatformOAuthApp>();
    public DbSet<PlatformOAuthAppCredential> PlatformOAuthAppCredentials => Set<PlatformOAuthAppCredential>();

    // System Config - Integration Catalog (Phase 1 canonical tables)
    public DbSet<IntegrationCatalogEntry> IntegrationCatalogEntries => Set<IntegrationCatalogEntry>();
    public DbSet<ModuleIntegrationLink> ModuleIntegrationLinks => Set<ModuleIntegrationLink>();
    public DbSet<TenantIntegrationCredential> TenantIntegrationCredentials => Set<TenantIntegrationCredential>();
    public DbSet<UserIntegrationConnection> UserIntegrationConnections => Set<UserIntegrationConnection>();

    // System Config - Configuration Templates (Phase 1 canonical tables)
    public DbSet<ConfigurationTemplate> ConfigurationTemplates => Set<ConfigurationTemplate>();
    public DbSet<TenantConfigurationTemplateApplication> TenantConfigurationTemplateApplications => Set<TenantConfigurationTemplateApplication>();

    // CoreHR
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<PositionAssignment> PositionAssignments => Set<PositionAssignment>();
    public DbSet<ReportingManagerChange> ReportingManagerChanges => Set<ReportingManagerChange>();
    public DbSet<EmployeeHierarchyClosure> EmployeeHierarchyClosures => Set<EmployeeHierarchyClosure>();
    public DbSet<EmployeeAddress> EmployeeAddresses => Set<EmployeeAddress>();
    public DbSet<EmployeeEmergencyContact> EmployeeEmergencyContacts => Set<EmployeeEmergencyContact>();
    public DbSet<EmployeeDependent> EmployeeDependents => Set<EmployeeDependent>();
    public DbSet<EmployeeBankDetail> EmployeeBankDetails => Set<EmployeeBankDetail>();
    public DbSet<OnboardingDraft> OnboardingDrafts => Set<OnboardingDraft>();
    public DbSet<BulkOnboardingBatch> BulkOnboardingBatches => Set<BulkOnboardingBatch>();
    public DbSet<BulkOnboardingBatchRow> BulkOnboardingBatchRows => Set<BulkOnboardingBatchRow>();
    public DbSet<BulkOnboardingRevision> BulkOnboardingRevisions => Set<BulkOnboardingRevision>();
    public DbSet<BulkOnboardingRevisionRow> BulkOnboardingRevisionRows => Set<BulkOnboardingRevisionRow>();
    public DbSet<BulkOnboardingOrgProposal> BulkOnboardingOrgProposals => Set<BulkOnboardingOrgProposal>();
    public DbSet<BulkOnboardingFieldDecision> BulkOnboardingFieldDecisions => Set<BulkOnboardingFieldDecision>();
    public DbSet<BulkOnboardingPlan> BulkOnboardingPlans => Set<BulkOnboardingPlan>();
    public DbSet<BulkOnboardingJob> BulkOnboardingJobs => Set<BulkOnboardingJob>();
    public DbSet<BulkOnboardingAction> BulkOnboardingActions => Set<BulkOnboardingAction>();
    public DbSet<BulkOnboardingMappingTemplate> BulkOnboardingMappingTemplates => Set<BulkOnboardingMappingTemplate>();
    public DbSet<BulkOnboardingEvent> BulkOnboardingEvents => Set<BulkOnboardingEvent>();
    public DbSet<ChecklistTemplate> ChecklistTemplates => Set<ChecklistTemplate>();
    public DbSet<EmployeeChecklistTask> EmployeeChecklistTasks => Set<EmployeeChecklistTask>();
    public DbSet<AccessGrantRequest> AccessGrantRequests => Set<AccessGrantRequest>();
    public DbSet<SeatIncreaseRequest> SeatIncreaseRequests => Set<SeatIncreaseRequest>();
    public DbSet<OffboardingRecord> OffboardingRecords => Set<OffboardingRecord>();
    public DbSet<OffboardingTaskBypassRequest> OffboardingTaskBypassRequests => Set<OffboardingTaskBypassRequest>();

    // Lookups
    public DbSet<EmploymentType> EmploymentTypes => Set<EmploymentType>();
    public DbSet<EmploymentStatus> EmploymentStatuses => Set<EmploymentStatus>();
    public DbSet<ApprovalStatus> ApprovalStatuses => Set<ApprovalStatus>();
    public DbSet<Severity> Severities => Set<Severity>();

    // OrgStructure
    public DbSet<LegalEntity> LegalEntities => Set<LegalEntity>();
    public DbSet<Department> Departments => Set<Department>();

    // Leave Management
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeavePolicy> LeavePolicies => Set<LeavePolicy>();
    public DbSet<LeavePolicyVersion> LeavePolicyVersions => Set<LeavePolicyVersion>();
    public DbSet<LeavePolicyVersionApprover> LeavePolicyVersionApprovers => Set<LeavePolicyVersionApprover>();
    public DbSet<LeavePolicyBlackoutPeriod> LeavePolicyBlackoutPeriods => Set<LeavePolicyBlackoutPeriod>();
    public DbSet<LeaveBlackoutPeriod> LeaveBlackoutPeriods => Set<LeaveBlackoutPeriod>();
    public DbSet<EmployeeWorkSchedule> EmployeeWorkSchedules => Set<EmployeeWorkSchedule>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<ShiftTime> ShiftTimes => Set<ShiftTime>();
    public DbSet<EmployeeShiftOverride> EmployeeShiftOverrides => Set<EmployeeShiftOverride>();
    public DbSet<ShiftAssignmentChange> ShiftAssignmentChanges => Set<ShiftAssignmentChange>();
    public DbSet<ClockInExemption> ClockInExemptions => Set<ClockInExemption>();
    public DbSet<LeavePolicyAssignment> LeavePolicyAssignments => Set<LeavePolicyAssignment>();
    public DbSet<LeaveEntitlement> LeaveEntitlements => Set<LeaveEntitlement>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<LeaveRequestApprover> LeaveRequestApprovers => Set<LeaveRequestApprover>();
    public DbSet<LeaveRequestInformedPerson> LeaveRequestInformedPeople => Set<LeaveRequestInformedPerson>();
    public DbSet<LeaveTaskCover> LeaveTaskCovers => Set<LeaveTaskCover>();
    public DbSet<LeaveTaskCoverTask> LeaveTaskCoverTasks => Set<LeaveTaskCoverTask>();
    public DbSet<LeaveRequestDocument> LeaveRequestDocuments => Set<LeaveRequestDocument>();
    public DbSet<LeaveApprovalDelegate> LeaveApprovalDelegates => Set<LeaveApprovalDelegate>();
    public DbSet<LeaveBalanceAudit> LeaveBalanceAudits => Set<LeaveBalanceAudit>();
    public DbSet<LeaveRequestDayAllocation> LeaveRequestDayAllocations => Set<LeaveRequestDayAllocation>();

    // Time & Attendance - Work Mode (per-legal-entity, Guid-keyed)
    public DbSet<TimeAttendanceWorkMode> TimeAttendanceWorkModes => Set<TimeAttendanceWorkMode>();

    // Time & Attendance - Clock-in Policy foundation
    public DbSet<ClockInPolicy> ClockInPolicies => Set<ClockInPolicy>();
    public DbSet<ClockInLateDeductionRule> ClockInLateDeductionRules => Set<ClockInLateDeductionRule>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<PresenceSession> PresenceSessions => Set<PresenceSession>();
    public DbSet<BreakRecord> BreakRecords => Set<BreakRecord>();
    public DbSet<AttendanceCorrection> AttendanceCorrections => Set<AttendanceCorrection>();
    public DbSet<WorkAreaChangeRequest> WorkAreaChangeRequests => Set<WorkAreaChangeRequest>();
    public DbSet<EmployeeWorkLocation> EmployeeWorkLocations => Set<EmployeeWorkLocation>();
    public DbSet<LocationChangeRequest> LocationChangeRequests => Set<LocationChangeRequest>();
    public DbSet<ONEVO.Domain.Features.TimeAttendance.Entities.DailyWorkLocationConfirmation> DailyWorkLocationConfirmations
        => Set<ONEVO.Domain.Features.TimeAttendance.Entities.DailyWorkLocationConfirmation>();

    // Storage - EntityAssets (Phase 1 entity_assets, scoped to owner_type "project" for now)
    public DbSet<EntityAsset> EntityAssets => Set<EntityAsset>();

    // Work Management - Foundation slice
    public DbSet<ProjectCategory> ProjectCategories => Set<ProjectCategory>();
        public DbSet<Project> Projects => Set<Project>();
    public DbSet<Objective> Objectives => Set<Objective>();
    public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();
    public DbSet<CalendarEventActivityLog> CalendarEventActivityLogs => Set<CalendarEventActivityLog>();
    public DbSet<CalendarEventObjective> CalendarEventObjectives => Set<CalendarEventObjective>();
    public DbSet<CalendarEventTask> CalendarEventTasks => Set<CalendarEventTask>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<ProjectMemberInvitation> ProjectMemberInvitations => Set<ProjectMemberInvitation>();
    public DbSet<VersionStatus> VersionStatuses => Set<VersionStatus>();
    public DbSet<ProjectVersion> ProjectVersions => Set<ProjectVersion>();
    public DbSet<ReleaseCalendarEntry> ReleaseCalendarEntries => Set<ReleaseCalendarEntry>();
    public DbSet<Label> Labels => Set<Label>();
    public DbSet<TaskStatusEntity> TaskStatuses => Set<TaskStatusEntity>();
    public DbSet<TaskCategory> TaskCategories => Set<TaskCategory>();
    public DbSet<WorkTask> WorkTasks => Set<WorkTask>();
    public DbSet<Sprint> Sprints => Set<Sprint>();
    public DbSet<SprintActivityLog> SprintActivityLogs => Set<SprintActivityLog>();
    public DbSet<TaskAssignment> TaskAssignments => Set<TaskAssignment>();
    public DbSet<WorkApprovalRequest> WorkApprovalRequests => Set<WorkApprovalRequest>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.Conversation> Conversations
        => Set<ONEVO.Domain.Features.Conversations.Entities.Conversation>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationParticipant> ConversationParticipants
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationParticipant>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationFavorite> ConversationFavorites
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationFavorite>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMute> ConversationMutes
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMute>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMessage> ConversationMessages
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMessage>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageRevision> ConversationMessageRevisions
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageRevision>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageHide> ConversationMessageHides
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageHide>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageAttachment> ConversationMessageAttachments
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageAttachment>();
    public DbSet<ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlert> AttendanceAlerts
        => Set<ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlert>();
    public DbSet<ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertDeduction> AttendanceAlertDeductions
        => Set<ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertDeduction>();
    public DbSet<ONEVO.Domain.Features.Inbox.Entities.InboxDecisionJournalEntry> InboxDecisionJournal
        => Set<ONEVO.Domain.Features.Inbox.Entities.InboxDecisionJournalEntry>();
    public DbSet<ONEVO.Domain.Features.Inbox.Entities.InboxEntry> InboxEntries
        => Set<ONEVO.Domain.Features.Inbox.Entities.InboxEntry>();
    public DbSet<ONEVO.Domain.Features.Inbox.Entities.InboxEntryAssignee> InboxEntryAssignees
        => Set<ONEVO.Domain.Features.Inbox.Entities.InboxEntryAssignee>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageMention> ConversationMessageMentions
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageMention>();
    public DbSet<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageReaction> ConversationMessageReactions
        => Set<ONEVO.Domain.Features.Conversations.Entities.ConversationMessageReaction>();
    public DbSet<WorkNotificationLog> WorkNotificationLogs => Set<WorkNotificationLog>();
    public DbSet<MonitorAlert> MonitorAlerts => Set<MonitorAlert>();
    public DbSet<TaskRateSetting> TaskRateSettings => Set<TaskRateSetting>();
    public DbSet<ModuleHourSummary> ModuleHourSummaries => Set<ModuleHourSummary>();
    public DbSet<ONEVO.Domain.Features.Dashboard.Entities.UserDashboard> UserDashboards
        => Set<ONEVO.Domain.Features.Dashboard.Entities.UserDashboard>();
    public DbSet<ONEVO.Domain.Features.Dashboard.Entities.DashboardWidget> DashboardWidgets
        => Set<ONEVO.Domain.Features.Dashboard.Entities.DashboardWidget>();
    public DbSet<ONEVO.Domain.Features.Dashboard.Entities.DashboardWidgetLayout> DashboardWidgetLayouts
        => Set<ONEVO.Domain.Features.Dashboard.Entities.DashboardWidgetLayout>();
    public DbSet<ONEVO.Domain.Features.Dashboard.Entities.DashboardTemplate> DashboardTemplates
        => Set<ONEVO.Domain.Features.Dashboard.Entities.DashboardTemplate>();
    public DbSet<ONEVO.Domain.Features.Dashboard.Entities.DashboardTemplateWidget> DashboardTemplateWidgets
        => Set<ONEVO.Domain.Features.Dashboard.Entities.DashboardTemplateWidget>();
    public DbSet<ONEVO.Domain.Features.Dashboard.Entities.DashboardTemplateWidgetLayout> DashboardTemplateWidgetLayouts
        => Set<ONEVO.Domain.Features.Dashboard.Entities.DashboardTemplateWidgetLayout>();
    public DbSet<TaskEditLog> TaskEditLogs => Set<TaskEditLog>();
    public DbSet<TaskStatusChangeLog> TaskStatusChangeLogs => Set<TaskStatusChangeLog>();
    public DbSet<TaskClockingSession> TaskClockingSessions => Set<TaskClockingSession>();
    public DbSet<TaskPercentageLog> TaskPercentageLogs => Set<TaskPercentageLog>();
    public DbSet<TaskComment> TaskComments => Set<TaskComment>();
    public DbSet<TaskDraft> TaskDrafts => Set<TaskDraft>();
    public DbSet<TaskCommentLog> TaskCommentLogs => Set<TaskCommentLog>();
    public DbSet<TaskCommentReaction> TaskCommentReactions => Set<TaskCommentReaction>();

    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationTemplateVersion> NotificationTemplateVersions => Set<NotificationTemplateVersion>();
    public DbSet<TenantNotificationRule> TenantNotificationRules => Set<TenantNotificationRule>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();
    public DbSet<PersonalCalendarEvent> PersonalCalendarEvents => Set<PersonalCalendarEvent>();
    public DbSet<PersonalCalendarEventParticipant> CalendarEventParticipants => Set<PersonalCalendarEventParticipant>();
    public DbSet<ONEVO.Domain.Features.Calendar.Entities.CalendarEventParticipantRsvpHistory> CalendarEventParticipantRsvpHistory => Set<ONEVO.Domain.Features.Calendar.Entities.CalendarEventParticipantRsvpHistory>();
    public DbSet<ONEVO.Domain.Features.Calendar.Entities.CalendarEventReminderLog> CalendarEventRemindersSent => Set<ONEVO.Domain.Features.Calendar.Entities.CalendarEventReminderLog>();
    public DbSet<ONEVO.Domain.Features.Calendar.Entities.CalendarMeetingIncident> CalendarMeetingIncidents => Set<ONEVO.Domain.Features.Calendar.Entities.CalendarMeetingIncident>();
    public DbSet<ExternalCalendarConnection> ExternalCalendarConnections => Set<ExternalCalendarConnection>();
    public DbSet<ExternalCalendarEventLink> ExternalCalendarEventLinks => Set<ExternalCalendarEventLink>();
    public DbSet<HolidayCalendarSettings> HolidayCalendarSettings => Set<HolidayCalendarSettings>();
    public DbSet<CalendarEventGuest> CalendarEventGuests => Set<CalendarEventGuest>();
    public DbSet<CalendarEventMeeting> CalendarEventMeetings => Set<CalendarEventMeeting>();
    public DbSet<CalendarEventMeetingAttendance> CalendarEventMeetingAttendances => Set<CalendarEventMeetingAttendance>();

    // Meetings-as-tasks Phase 2: a meeting occurrence is a WorkTask (task_kind = 'meeting') plus its MeetingDetails.
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingSeries> MeetingSeries => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingSeries>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Planner.Entities.PlannedTaskBlock> PlannedTaskBlocks => Set<ONEVO.Domain.Features.WorkManagement.Planner.Entities.PlannedTaskBlock>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingDetails> MeetingDetails => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingDetails>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingOccurrenceSuppression> MeetingOccurrenceSuppressions => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingOccurrenceSuppression>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingOccurrenceAttendee> MeetingOccurrenceAttendees => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingOccurrenceAttendee>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingSeriesLink> MeetingSeriesLinks => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingSeriesLink>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingAttendanceSession> MeetingAttendanceSessions => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingAttendanceSession>();
    public DbSet<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingActionItem> MeetingActionItems => Set<ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingActionItem>();
    public DbSet<ONEVO.Domain.Features.SharedPlatform.Jobs.Entities.JobLease> JobLeases => Set<ONEVO.Domain.Features.SharedPlatform.Jobs.Entities.JobLease>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder
            .AddInterceptors(_auditInterceptor, _softDeleteInterceptor, _domainEventInterceptor, MeetingIntegrityInterceptor.Instance);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTimeOffset>()
            .HaveConversion<ONEVO.Infrastructure.Persistence.SqlServer.UtcDateTimeOffsetConverter>();
    }

    // Task 42: rows with a task-42 rowversion token that were loaded without tracking and then Update()d carry no
    // original version, so the UPDATE would match nothing. For those (and only those) the current version is read
    // first: they keep today's last-write-wins behaviour. A version the client sent (SetExpectedVersion) is not null,
    // so it is left alone and a stale one fails with DbUpdateConcurrencyException (409).
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        foreach (var entry in DetachedRowVersionEntries())
            FillRowVersion(entry, entry.GetDatabaseValues());
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var entry in DetachedRowVersionEntries())
            FillRowVersion(entry, await entry.GetDatabaseValuesAsync(cancellationToken));
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private List<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> DetachedRowVersionEntries()
        => ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Modified
                && e.Metadata.FindProperty(Persistence.SqlServer.RowVersionConfiguration.PropertyName) is { } p
                && p.FindAnnotation(Persistence.SqlServer.RowVersionConfiguration.FillDetachedAnnotation) is not null
                && e.Property(Persistence.SqlServer.RowVersionConfiguration.PropertyName).OriginalValue is null)
            .ToList();

    private static void FillRowVersion(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, Microsoft.EntityFrameworkCore.ChangeTracking.PropertyValues? current)
    {
        // A row that is gone stays null: the save then fails as a concurrency conflict, which is correct.
        if (current?[Persistence.SqlServer.RowVersionConfiguration.PropertyName] is { } version)
            entry.Property(Persistence.SqlServer.RowVersionConfiguration.PropertyName).OriginalValue = version;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
        ONEVO.Infrastructure.Persistence.Integrity.ReferenceForeignKeys.Apply(modelBuilder);
        ONEVO.Infrastructure.Persistence.Integrity.StatusCheckConstraints.Apply(modelBuilder);
        ONEVO.Infrastructure.Persistence.Integrity.CascadeDeleteRules.Apply(modelBuilder);

        // Case-sensitive so = keeps PostgreSQL behaviour on hashes, tokens and unique indexes.
        modelBuilder.UseCollation("Latin1_General_100_CS_AS_SC");
        if (Database.IsSqlServer())
        {
            ONEVO.Infrastructure.Persistence.SqlServer.JsonColumnConvention.Apply(modelBuilder);
        }

        var dbContextConst = Expression.Constant(this, typeof(ApplicationDbContext));
        var isTenantFilterActiveProperty = typeof(ApplicationDbContext).GetProperty(nameof(IsTenantFilterActive))!;
        var currentTenantIdProperty = typeof(ApplicationDbContext).GetProperty(nameof(CurrentTenantId))!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(ITenantOwnedEntity).IsAssignableFrom(entityType.ClrType) || entityType.BaseType != null)
                continue;

            var composedFilter = ComposeTenantAndSoftDeleteFilter(
                entityType,
                dbContextConst,
                isTenantFilterActiveProperty,
                currentTenantIdProperty);

            // An entity whose configuration declared named filters (WorkTask's ExcludeMeetings) gets the tenant filter
            // by name too: anonymous and named filters are never mixed on one entity, and a caller can then ignore
            // one named filter while keeping the other.
            if (entityType.GetDeclaredQueryFilters().Any(f => f.Key is not null))
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(WorkTaskQueryFilters.TenantScope, composedFilter);
            else
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(composedFilter);
        }

        base.OnModelCreating(modelBuilder);
    }

    /// <summary>
    /// HasQueryFilter replaces rather than combines the entity's existing
    /// (default-keyed) query filter. Some entity configurations - e.g.
    /// UserRoleConfiguration, RolePermissionConfiguration - declare their own
    /// HasQueryFilter for reasons unrelated to tenant scoping (hiding rows
    /// whose Role has been soft-deleted). Reading back whatever filter
    /// ApplyConfigurationsFromAssembly already recorded for the entity and
    /// AND-ing it with the generic tenant/soft-delete predicate here
    /// preserves that entity-specific condition instead of silently
    /// dropping it, while entities with no prior filter simply get the
    /// generic predicate on its own.
    /// </summary>
    private static LambdaExpression ComposeTenantAndSoftDeleteFilter(
        IMutableEntityType entityType,
        ConstantExpression dbContextConst,
        PropertyInfo isTenantFilterActiveProperty,
        PropertyInfo currentTenantIdProperty)
    {
        var parameter = Expression.Parameter(entityType.ClrType, "e");

        var genericFilterBody = BuildGenericTenantAndSoftDeleteFilterBody(
            entityType,
            parameter,
            dbContextConst,
            isTenantFilterActiveProperty,
            currentTenantIdProperty);

        // EF Core keys the query filter declared by a plain, unkeyed
        // HasQueryFilter(expression) call (the overload IEntityTypeConfiguration
        // implementations such as UserRoleConfiguration/RolePermissionConfiguration
        // use) under a null key, not string.Empty - FindDeclaredQueryFilter(null)
        // is what actually finds it.
        var existingFilter = entityType.FindDeclaredQueryFilter(null!);
        if (existingFilter is null)
        {
            return Expression.Lambda(genericFilterBody, parameter);
        }

        var existingLambda = existingFilter.Expression!;
        var existingParameter = existingLambda.Parameters[0];
        var existingBody = new QueryFilterParameterReplacer(existingParameter, parameter)
            .Visit(existingLambda.Body);

        var combinedBody = Expression.AndAlso(existingBody, genericFilterBody);
        return Expression.Lambda(combinedBody, parameter);
    }

    private static Expression BuildGenericTenantAndSoftDeleteFilterBody(
        IMutableEntityType entityType,
        ParameterExpression parameter,
        ConstantExpression dbContextConst,
        PropertyInfo isTenantFilterActiveProperty,
        PropertyInfo currentTenantIdProperty)
    {
        // Tenant filter: only active when IsTenantFilterActive is true.
        // System/Admin mode bypasses the tenant predicate (passes all rows through)
        var isTenantFilterActive = Expression.Property(dbContextConst, isTenantFilterActiveProperty);
        var tenantIdProp = Expression.Property(parameter, nameof(ITenantOwnedEntity.TenantId));
        var currentTenantId = Expression.Property(dbContextConst, currentTenantIdProperty);
        var tenantIdMatches = Expression.Equal(tenantIdProp, currentTenantId);
        // (!IsTenantFilterActive) OR (TenantId == CurrentTenantId)
        Expression filter = Expression.OrElse(Expression.Not(isTenantFilterActive), tenantIdMatches);

        // BaseEntity subclasses have IsDeleted - always filter soft-deleted records
        if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
        {
            var isDeletedProp = Expression.Property(parameter, nameof(BaseEntity.IsDeleted));
            filter = Expression.AndAlso(filter, Expression.Not(isDeletedProp));
        }

        return filter;
    }

    private sealed class QueryFilterParameterReplacer : ExpressionVisitor
    {
        private readonly ParameterExpression _oldParameter;
        private readonly ParameterExpression _newParameter;

        public QueryFilterParameterReplacer(ParameterExpression oldParameter, ParameterExpression newParameter)
        {
            _oldParameter = oldParameter;
            _newParameter = newParameter;
        }

        protected override Expression VisitParameter(ParameterExpression node)
            => node == _oldParameter ? _newParameter : base.VisitParameter(node);
    }
}
