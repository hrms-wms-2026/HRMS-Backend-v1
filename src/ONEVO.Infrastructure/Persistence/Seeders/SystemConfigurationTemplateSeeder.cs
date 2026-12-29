using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.Checklists;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.TimeOff;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Features.Leave.Common;

namespace ONEVO.Infrastructure.Persistence.Seeders;

/// <summary>
/// Boot-time seed for the system configuration templates a platform admin applies during tenant
/// setup (DEC-135): the Sri Lanka standard time-off set (MTG-02) and the standard offboarding
/// checklist (MTG-07). Values approved in review on 2026-11-30 (still to be confirmed by Dabi, per the task). Idempotent by
/// template_key, and like <see cref="PositionTemplatePackSeeder"/> it needs a platform user for the
/// NOT NULL created_by_id, so it skips (and seeds on a later start) when none exists yet.
/// </summary>
public sealed class SystemConfigurationTemplateSeeder : IHostedService
{
    public const string TimeOffLkStandardKey = "time_off.lk_standard.v1";
    public const string StandardOffboardingKey = "onboarding.standard_offboarding.v1";

    private readonly IServiceProvider _services;
    private readonly ILogger<SystemConfigurationTemplateSeeder> _logger;

    public SystemConfigurationTemplateSeeder(IServiceProvider services, ILogger<SystemConfigurationTemplateSeeder> logger)
    {
        _services = services;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await SeedAsync(db, _logger, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "System configuration template seeder could not run because the database or migrated schema " +
                "is unavailable. Startup will stop.");
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public static async Task SeedAsync(ApplicationDbContext db, ILogger logger, CancellationToken ct)
    {
        var creator = await db.PlatformUsers
            .OrderBy(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .FirstOrDefaultAsync(ct);
        if (creator is null)
        {
            logger.LogInformation(
                "System configuration template seeder skipped: no platform_users row exists yet (created_by_id is required).");
            return;
        }

        var added = 0;
        foreach (var template in BuildTemplates(creator.Id))
        {
            if (await db.ConfigurationTemplates.AnyAsync(t => t.TemplateKey == template.TemplateKey, ct))
                continue;
            db.ConfigurationTemplates.Add(template);
            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded {Count} system configuration template(s).", added);
        }
    }

    public static IReadOnlyList<ConfigurationTemplate> BuildTemplates(Guid createdById)
    {
        var seededAt = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        return
        [
            new ConfigurationTemplate
            {
                Id = new Guid("b2000000-0000-4000-8000-000000000001"),
                TemplateKey = TimeOffLkStandardKey,
                TemplateType = ConfigurationTemplate.TypeTimeOffPolicy,
                Name = "Sri Lanka standard time off",
                Description = "Annual, Casual, Sick, Maternity and No-pay leave with one policy each, for all employees. Amounts are hours at 8 hours a day.",
                Version = 1,
                ModuleKeysJson = """["leave"]""",
                PayloadJson = TimeOffLkStandardPayloadJson(),
                IsSystem = true,
                IsActive = true,
                CreatedById = createdById,
                CreatedAt = seededAt,
            },
            new ConfigurationTemplate
            {
                Id = new Guid("b2000000-0000-4000-8000-000000000002"),
                TemplateKey = StandardOffboardingKey,
                TemplateType = ConfigurationTemplate.TypeOnboarding,
                Name = "Standard offboarding checklist",
                Description = "Handover, equipment and ID return, access removal, exit interview, final settlement and service letter.",
                Version = 1,
                ModuleKeysJson = """["core_hr"]""",
                PayloadJson = StandardOffboardingPayloadJson(),
                IsSystem = true,
                IsActive = true,
                CreatedById = createdById,
                CreatedAt = seededAt,
            },
        ];
    }

    private const decimal HoursPerDay = 8m;

    public static string TimeOffLkStandardPayloadJson()
    {
        static TimeOffTemplatePolicy Policy(
            string name, decimal days, string eligibleFrom, int noticeDays, decimal minHours,
            decimal? carryDays = null, int? carryExpiryMonths = null) => new(
            Name: name,
            Description: null,
            AmountHours: days * HoursPerDay,
            AmountPeriod: LeaveAmountPeriods.Year,
            CarryForwardCapHours: carryDays * HoursPerDay,
            CarryForwardExpiryMonths: carryExpiryMonths,
            EligibleFrom: eligibleFrom,
            EligibleAfterMonths: null,
            MinimumNoticeDays: noticeDays,
            MinRequestHours: minHours,
            MaxRequestHours: null,
            MaxTeamAbsencePercent: null,
            ApprovalMode: LeaveApprovalModes.AnyOne);

        var payload = new TimeOffPolicyTemplatePayloadV1(TimeOffPolicyTemplatePayloadV1.CurrentSchemaVersion,
        [
            new("AL", "Annual Leave", null, "#2563EB", null, IsPaid: true, LeaveGenderRestrictions.All,
                RequiresDocument: false, DocumentRequiredAfterHours: null, AcceptedDocumentTypes: [],
                [Policy("Annual Leave - standard", 14, LeaveEligibility.AfterProbation, 3, 4, carryDays: 7, carryExpiryMonths: 3)]),
            new("CL", "Casual Leave", null, "#0D9488", null, IsPaid: true, LeaveGenderRestrictions.All,
                RequiresDocument: false, DocumentRequiredAfterHours: null, AcceptedDocumentTypes: [],
                [Policy("Casual Leave - standard", 7, LeaveEligibility.Immediately, 0, 4)]),
            new("SL", "Sick Leave", null, "#DC2626", null, IsPaid: true, LeaveGenderRestrictions.All,
                RequiresDocument: true, DocumentRequiredAfterHours: 2 * HoursPerDay, AcceptedDocumentTypes: ["pdf", "image"],
                [Policy("Sick Leave - standard", 7, LeaveEligibility.Immediately, 0, 4)]),
            new("ML", "Maternity Leave", null, "#DB2777", null, IsPaid: true, LeaveGenderRestrictions.Female,
                RequiresDocument: true, DocumentRequiredAfterHours: null, AcceptedDocumentTypes: ["pdf", "image"],
                [Policy("Maternity Leave - standard", 84, LeaveEligibility.Immediately, 14, 8)]),
            new("NP", "No-pay Leave", null, "#6B7280", null, IsPaid: false, LeaveGenderRestrictions.All,
                RequiresDocument: false, DocumentRequiredAfterHours: null, AcceptedDocumentTypes: [],
                [Policy("No-pay Leave - standard", 30, LeaveEligibility.Immediately, 0, 4)]),
        ]);
        return JsonSerializer.Serialize(payload, TimeOffPolicyTemplatePayloadV1.JsonOptions);
    }

    public static string StandardOffboardingPayloadJson()
    {
        static ChecklistTemplatePackTask Task(int sequence, string title, string ownerType, int dueOffsetDays, bool isRequired = true) =>
            new(title, ownerType, dueOffsetDays, sequence, isRequired, Category: null, Description: null, Priority: null);

        var payload = new ChecklistTemplatePackPayloadV1(ChecklistTemplatePackPayloadV1.CurrentSchemaVersion,
        [
            new("offboarding", "Standard offboarding",
            [
                Task(1, "Hand over work and documents", "employee", 0),
                Task(2, "Manager confirms handover", "manager", 0),
                Task(3, "Return laptop and equipment", "employee", 0),
                Task(4, "Return ID / access card", "employee", 0),
                Task(5, "Revoke system access and email", "it", 0),
                Task(6, "Exit interview", "hr", 0, isRequired: false),
                Task(7, "Final settlement (salary, time off, EPF/ETF)", "hr", 7),
                Task(8, "Issue experience / service letter", "hr", 7),
            ]),
        ]);
        return JsonSerializer.Serialize(payload, ChecklistTemplatePackPayloadV1.JsonOptions);
    }
}
