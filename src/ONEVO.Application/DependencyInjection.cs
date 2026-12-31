using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Common.Behaviors;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.OutboxHandlers;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.OutboxHandlers;
using ONEVO.Application.Features.DevPlatform.Provisioning.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.Onboarding.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.OnboardingDraft.OutboxHandlers;
using ONEVO.Application.Features.DevPlatform.Billing.OutboxHandlers;
using ONEVO.Application.Features.OrgStructure.OutboxHandlers;
using ONEVO.Application.Features.Leave.Approval.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.GetBulkOnboardingTemplate;
using ONEVO.Application.Features.SharedPlatform.TenantIntegrations.Helpers;
using ONEVO.Application.Features.WorkManagement.Common.OutboxHandlers;


namespace ONEVO.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(assembly);
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(UnhandledExceptionBehavior<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(AdminTenantContextBehavior<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
            // Outside AuditingBehavior, so the rate limit reload runs after the audit transaction commits.
            cfg.AddBehavior(typeof(IPipelineBehavior<,>),
                typeof(ONEVO.Application.Features.DevPlatform.SystemConfig.RateLimits.Services.RateLimitReloadBehavior<,>));
            // After validation (a rejected request is not a privileged attempt) and around the handler,
            // so the audit row commits in the handler's transaction. See AuditingBehavior.
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(AuditingBehavior<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
            cfg.AddBehavior(typeof(IPipelineBehavior<,>), typeof(PerformanceBehavior<,>));
        });

        services.AddValidatorsFromAssembly(assembly);
        AddAuditStateReaders(services, assembly);

        // Task 35: the checks every tray snapshot upload shares.
        services.AddScoped<ONEVO.Application.Features.Monitoring.ActivityMonitoring.Helpers.TraySnapshotIngest>();

        services.AddScoped<
            ONEVO.Application.Features.Dashboard.Layout.Access.IDashboardWidgetAccess,
            ONEVO.Application.Features.Dashboard.Layout.Access.DashboardWidgetAccess>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Schedules.IEmployeeWorkScheduleProvider, ONEVO.Application.Features.TimeAttendance.Schedules.EmployeeWorkScheduleProvider>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Exemptions.IClockInExemptionService, ONEVO.Application.Features.TimeAttendance.Exemptions.ClockInExemptionService>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.IShiftAccess, ONEVO.Application.Features.TimeAttendance.Shifts.ShiftAccess>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.ShiftScheduleReader>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.ShiftCalendarReader>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.ShiftChangeWriter>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.ShiftAssignmentService>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.EmployeeWorkScheduleChangeLog>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Shifts.Commands.ShiftDayService>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Schedules.IEmployeeWorkScheduleAccess, ONEVO.Application.Features.TimeAttendance.Schedules.EmployeeWorkScheduleAccess>();
        services.AddScoped<ONEVO.Application.Features.Dashboard.Layout.Services.DashboardManifestBuilder>();
        services.AddScoped<ONEVO.Application.Features.Dashboard.Layout.Services.DashboardSeeder>();
        // Improvements task 47: admin API for rate limits.
        services.AddScoped<ONEVO.Application.Features.DevPlatform.SystemConfig.RateLimits.Services.RateLimitAdminService>();
        services.AddScoped<ONEVO.Application.Features.DevPlatform.SystemConfig.RateLimits.Services.RateLimitReloadSignal>();
        // Widget data providers themselves are registered by the API layer (they mirror its controller actions).
        services.AddScoped<
            ONEVO.Application.Features.Dashboard.Layout.Data.IWidgetDataOrchestrator,
            ONEVO.Application.Features.Dashboard.Layout.Data.WidgetDataOrchestrator>();

        services.AddScoped<
            ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces.ITrayPresenceRequirementEvaluator,
            ONEVO.Application.Features.Monitoring.TrayActivation.Services.TrayPresenceRequirementEvaluator>();
        services.AddScoped<
            ONEVO.Application.Features.Monitoring.Biometrics.ServiceInterfaces.IEnrolledFaceMatcher,
            ONEVO.Application.Features.Monitoring.Biometrics.Services.EnrolledFaceMatcher>();
        services.AddScoped<
            ONEVO.Application.Features.Monitoring.CheckIn.ServiceInterfaces.IFaceVerificationRetryPolicy,
            ONEVO.Application.Features.Monitoring.CheckIn.Services.FaceVerificationRetryPolicy>();
        services.AddScoped<
            ONEVO.Application.Features.TimeAttendance.Services.IClockInPolicyScopeMembershipValidator,
            ONEVO.Application.Features.TimeAttendance.Services.ClockInPolicyScopeMembershipValidator>();
        services.AddScoped<
            ONEVO.Application.Features.TimeAttendance.Services.IAttendanceTodayStateService,
            ONEVO.Application.Features.TimeAttendance.Services.AttendanceTodayStateService>();
        services.AddScoped<
            ONEVO.Application.Features.TimeAttendance.Services.IEmployeeAttendancePeriodReader,
            ONEVO.Application.Features.TimeAttendance.Services.EmployeeAttendancePeriodReader>();
        services.AddScoped<
            ONEVO.Application.Features.TimeAttendance.Team.Services.ITeamAttendancePeriodReader,
            ONEVO.Application.Features.TimeAttendance.Team.Services.TeamAttendancePeriodReader>();
        // Registered as concrete types too: TrayClockInCommandHandler/TrayClockOutCommandHandler/
        // TrayStartBreakCommandHandler/TrayEndBreakCommandHandler inject these directly to reuse
        // their mutation logic without duplicating it.
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.ClockIn.ClockInCommandHandler>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.ClockOut.ClockOutCommandHandler>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.StartBreak.StartBreakCommandHandler>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.EndBreak.EndBreakCommandHandler>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.AttendanceCorrections.AttendanceCorrectionWorkflow>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.WorkAreaChangeRequests.WorkAreaChangeRequestWorkflow>();
        services.AddScoped<ONEVO.Application.Features.TimeAttendance.Commands.LocationChangeRequests.LocationChangeRequestWorkflow>();

        // Outbox message consumers (dispatched by the Infrastructure outbox worker).
        services.AddScoped<IOutboxMessageHandler, TenantOwnerInviteEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, PasswordResetEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, AdminPasswordResetEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, AdminPasswordChangedEmailOutboxHandler>();

        // Position lifecycle events have no real consumer yet - registered as no-ops so
        // OutboxProcessor doesn't retry-and-fail every position create/update/archive/restore.
        services.AddScoped<IOutboxMessageHandler>(_ => new NoOpPositionOutboxHandler(OutboxMessageTypes.PositionCreated));
        services.AddScoped<IOutboxMessageHandler>(_ => new NoOpPositionOutboxHandler(OutboxMessageTypes.PositionUpdated));
        services.AddScoped<IOutboxMessageHandler>(_ => new NoOpPositionOutboxHandler(OutboxMessageTypes.PositionArchived));
        services.AddScoped<IOutboxMessageHandler>(_ => new NoOpPositionOutboxHandler(OutboxMessageTypes.PositionRestored));
        services.AddScoped<IOutboxMessageHandler>(_ => new NoOpEmployeeSecurityOutboxHandler(OutboxMessageTypes.EmployeeSecurityUpdated));

        services.AddScoped<IOutboxMessageHandler, PlatformManagerInviteEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, EmployeeOnboardingInviteEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, PositionChangeApprovalRequestEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, InvoiceEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler>(sp =>
            new LeaveApprovalEmailOutboxHandler(
                sp.GetRequiredService<IEmailService>(),
                sp.GetRequiredService<IEmployeeRepository>(),
                OutboxMessageTypes.LeaveRequestApproved));
        services.AddScoped<IOutboxMessageHandler>(sp =>
            new LeaveApprovalEmailOutboxHandler(
                sp.GetRequiredService<IEmailService>(),
                sp.GetRequiredService<IEmployeeRepository>(),
                OutboxMessageTypes.LeaveRequestRejected));
        services.AddScoped<IOutboxMessageHandler>(sp =>
            new LeaveApprovalEmailOutboxHandler(
                sp.GetRequiredService<IEmailService>(),
                sp.GetRequiredService<IEmployeeRepository>(),
                OutboxMessageTypes.LeaveRequestCancelled));
                services.AddScoped<GitHubUserIntegrationAvailability>();
        services.AddScoped<
            ONEVO.Application.Features.Monitoring.TrayActivation.Services.ITrayEnrollmentService,
            ONEVO.Application.Features.Monitoring.TrayActivation.Services.TrayEnrollmentService>();
        services.AddScoped<ONEVO.Application.Features.Monitoring.TrayActivation.Commands.DeviceChangeRequests.DeviceChangeRequestWorkflow>();

        services.AddScoped<IOutboxMessageHandler, WorkNotificationOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, ONEVO.Application.Features.Inbox.OutboxHandlers.InboxChangedOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, ONEVO.Application.Features.SharedPlatform.Notifications.Realtime.NotificationWebRealtimeOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, ONEVO.Application.Features.Calendar.OutboxHandlers.CalendarEventInviteEmailOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, ONEVO.Application.Features.Calendar.OutboxHandlers.CalendarMeetingCancelOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, ONEVO.Application.Features.WorkManagement.Meetings.OutboxHandlers.MeetingLinkProvisionOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, ONEVO.Application.Features.Calendar.OutboxHandlers.CalendarOutlookPushOutboxHandler>();
        services.AddScoped<GetBulkOnboardingTemplateQueryHandler>();

        services.AddScoped<
            ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces.IEmployeeAuthorityResolver,
            ONEVO.Application.Features.CoreHr.EmployeeAuthority.Services.EmployeeAuthorityResolver>();

        services.AddScoped<
            ONEVO.Application.Features.Monitoring.Exceptions.ServiceInterfaces.IExceptionScopeResolver,
            ONEVO.Application.Features.Monitoring.Exceptions.Services.ExceptionScopeResolver>();
        services.AddScoped<ONEVO.Application.Features.Monitoring.Exceptions.Services.ExceptionCaseRouting>();
        services.AddScoped<
            ONEVO.Application.Features.Monitoring.Exceptions.ServiceInterfaces.IExceptionAlertRouter,
            ONEVO.Application.Features.Monitoring.Exceptions.Services.ExceptionAlertRouter>();
        services.AddScoped<
            ONEVO.Application.Features.Monitoring.Exceptions.ServiceInterfaces.IExceptionAlertRouterFactory,
            ONEVO.Application.Features.Monitoring.Exceptions.Services.ExceptionAlertRouterFactory>();

        return services;
    }

    /// <summary>Registers every closed IAuditStateReader&lt;TCommand&gt; so AuditingBehavior can find it.</summary>
    private static void AddAuditStateReaders(IServiceCollection services, System.Reflection.Assembly assembly)
    {
        var readerInterface = typeof(ONEVO.Application.Common.Auditing.IAuditStateReader<>);
        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
        {
            foreach (var contract in type.GetInterfaces()
                         .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == readerInterface))
            {
                services.AddScoped(contract, type);
            }
        }
    }
}
