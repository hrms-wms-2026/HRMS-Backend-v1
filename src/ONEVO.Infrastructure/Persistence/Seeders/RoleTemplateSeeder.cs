using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Authorization;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Infrastructure.Persistence;

namespace ONEVO.Infrastructure.Persistence.Seeders;

/// <summary>Boot-time seed for built-in (system) role templates. Idempotent by template name.</summary>
public sealed class RoleTemplateSeeder : IHostedService
{
    /// <summary>Permission codes of the built-in HR Manager template, in the stored JSON order.</summary>
    public static readonly IReadOnlyList<string> HrManagerPermissionCodes =
    [
        PermissionCatalog.Attendance.Read, PermissionCatalog.Leave.Approve, PermissionCatalog.Leave.Manage, PermissionCatalog.Leave.Read
    ];

    /// <summary>Stored as <c>["attendance:read","leave:approve","leave:manage","leave:read"]</c>, the same text as before.</summary>
    public static readonly string HrManagerPermissionCodesJson = JsonSerializer.Serialize(HrManagerPermissionCodes);

    public static string[] HrManagerPermissionCodesForTest() =>
        JsonSerializer.Deserialize<string[]>(HrManagerPermissionCodesJson)!;

    private readonly IServiceProvider _services;
    private readonly ILogger<RoleTemplateSeeder> _logger;

    public RoleTemplateSeeder(IServiceProvider services, ILogger<RoleTemplateSeeder> logger)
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
                "Role template seeder could not run because the database or migrated schema is unavailable. " +
                "Apply migrations explicitly with setup-local-db.ps1 -RunMigrations. Startup will stop.");
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SeedAsync(ApplicationDbContext db, ILogger<RoleTemplateSeeder> logger, CancellationToken ct)
    {
        var templates = new[]
        {
            new RoleTemplate
            {
                Id = new Guid("f0000000-0000-4000-8000-000000000001"),
                Name = "HR Manager",
                Description = "Core HR operations: employees, time off, and attendance (read-focused).",
                ModuleKeysJson = """["core_hr","leave"]""",
                PermissionCodesJson = HrManagerPermissionCodesJson,
                IsSystem = true,
                Version = 1,
                IsActive = true,
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
            },
            new RoleTemplate
            {
                Id = new Guid("f0000000-0000-4000-8000-000000000002"),
                Name = "Workspace Member",
                Description = "Work management member; access is resolved from project relationships.",
                ModuleKeysJson = """["projects","objectives_milestones","tasks"]""",
                PermissionCodesJson = "[]",
                IsSystem = true,
                Version = 1,
                IsActive = true,
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
            }
        };

        var added = 0;
        var updated = 0;
        foreach (var t in templates)
        {
            var existing = await db.RoleTemplates.FirstOrDefaultAsync(x => x.Id == t.Id || x.Name == t.Name, ct);
            if (existing is not null)
            {
                if (existing.Description != t.Description
                    || existing.ModuleKeysJson != t.ModuleKeysJson
                    || existing.PermissionCodesJson != t.PermissionCodesJson
                    || existing.Version != t.Version
                    || existing.IsActive != t.IsActive)
                {
                    existing.Description = t.Description;
                    existing.ModuleKeysJson = t.ModuleKeysJson;
                    existing.PermissionCodesJson = t.PermissionCodesJson;
                    existing.Version = t.Version;
                    existing.IsActive = t.IsActive;
                    updated++;
                }
                continue;
            }

            await db.RoleTemplates.AddAsync(t, ct);
            added++;
        }

        if (added > 0 || updated > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded {AddedCount} and updated {UpdatedCount} role template(s).", added, updated);
        }
        else
            logger.LogInformation("Role templates already present — skipping seed.");
    }
}
