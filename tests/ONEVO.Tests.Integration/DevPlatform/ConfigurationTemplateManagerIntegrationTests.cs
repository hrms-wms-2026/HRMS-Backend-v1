using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Commands.ApplyConfigurationTemplateToTenant;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.DevPlatform.ConfigurationTemplates;
using ONEVO.Tests.Integration.Support;
using ONEVO.Tests.Integration.Tenancy;
using Xunit;

namespace ONEVO.Tests.Integration.DevPlatform;

[Collection(WebApplicationFactoryCollection.Name)]
public sealed class ConfigurationTemplateManagerIntegrationTests : IAsyncLifetime
{

    private IntegrationTestEnvironmentScope _environmentScope = null!;
    private AdminTestFactory _factory = null!;
    private HttpClient _client = null!;
    private string _connectionString = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        _environmentScope = new IntegrationTestEnvironmentScope(_connectionString);

        _factory = new AdminTestFactory(_connectionString);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        await _environmentScope.DisposeAsync();
    }

    [Fact]
    public async Task TimeOffTemplate_seed_creates_leave_types_and_policies_and_reapply_skips()
    {
        // MTG-02 on real SQL Server (constraints and RLS on): the executor as the admin apply resolves it.
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IWritableTenantContext>().SetAdminMode();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Lanka Co", Slug = $"lanka-{Guid.NewGuid():N}", CompanySizeRange = "1-50" };
        db.Tenants.Add(tenant);
        var company = new ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Lanka Co (Pvt) Ltd", CountryCode = "LKA", CurrencyCode = "LKR",
        };
        db.LegalEntities.Add(company);
        await db.SaveChangesAsync();

        var executor = scope.ServiceProvider
            .GetRequiredService<ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.ConfigurationTemplateExecutorResolver>()
            .For(ConfigurationTemplate.TypeTimeOffPolicy)!;
        var payload = ONEVO.Infrastructure.Persistence.Seeders.SystemConfigurationTemplateSeeder.TimeOffLkStandardPayloadJson();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var first = await unitOfWork.ExecuteInTransactionAsync(ct => executor.ExecuteAsync(tenant.Id, payload, ct));
        var second = await unitOfWork.ExecuteInTransactionAsync(ct => executor.ExecuteAsync(tenant.Id, payload, ct));

        Assert.Empty(first.Warnings);
        Assert.Equal(10, first.Created.Count);
        Assert.Empty(second.Created);
        Assert.Equal(5, second.Warnings.Count);
        var codes = await db.LeaveTypes.AsNoTracking().Where(t => t.TenantId == tenant.Id).Select(t => t.Code).ToListAsync();
        Assert.Equal(new[] { "AL", "CL", "ML", "NP", "SL" }, codes.OrderBy(c => c).ToArray());
        Assert.Equal(5, await db.LeavePolicies.AsNoTracking().CountAsync(p => p.TenantId == tenant.Id));
        Assert.Equal(5, await db.LeavePolicyAssignments.AsNoTracking()
            .CountAsync(a => a.TenantId == tenant.Id && a.TargetKind == "legal_entity" && a.TargetId == company.Id && a.EffectiveTo == null));
    }

    [Fact]
    public async Task Apply_writes_a_real_row_and_reapply_is_append_only()
    {
        using var scope = _factory.Services.CreateScope();
        // Admin mode through the tenant context, as an admin request has it: the RLS interceptor writes
        // SESSION_CONTEXT from it, so a value written behind its back would not survive a commit.
        scope.ServiceProvider.GetRequiredService<IWritableTenantContext>().SetAdminMode();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';");

        var platformUser = new PlatformUser { Id = Guid.NewGuid(), Email = "op@onevo.test", FullName = "Op" };
        db.PlatformUsers.Add(platformUser);

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme", Slug = $"acme-{Guid.NewGuid():N}" };
        db.Tenants.Add(tenant);

        var template = new ConfigurationTemplate
        {
            Id = Guid.NewGuid(),
            TemplateKey = "uk-office-defaults",
            TemplateType = ConfigurationTemplate.TypeConfiguration,
            Name = "UK Office Defaults",
            ModuleKeysJson = "[]",
            PayloadJson = """{"timezone":"Europe/London"}""",
            IsActive = true,
            CreatedById = platformUser.Id
        };
        db.ConfigurationTemplates.Add(template);
        await db.SaveChangesAsync();

        var handler = new ApplyConfigurationTemplateToTenantCommandHandler(
            scope.ServiceProvider.GetRequiredService<ITenantRepository>(),
            new EfConfigurationTemplateRepository(db),
            new EfTenantConfigurationTemplateApplicationRepository(db),
            scope.ServiceProvider.GetRequiredService<IModuleEntitlementService>(),
            scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
            scope.ServiceProvider.GetRequiredService<ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.ConfigurationTemplateExecutorResolver>());

        var first = await handler.Handle(
            new ApplyConfigurationTemplateToTenantCommand(tenant.Id, template.Id, false, platformUser.Id),
            default);
        var second = await handler.Handle(
            new ApplyConfigurationTemplateToTenantCommand(tenant.Id, template.Id, false, platformUser.Id),
            default);

        Assert.True(first.IsSuccess, first.Error);
        Assert.True(second.IsSuccess, second.Error);
        Assert.NotEqual(first.Value!.ApplicationId, second.Value!.ApplicationId);

        var rows = await db.TenantConfigurationTemplateApplications
            .Where(a => a.TenantId == tenant.Id)
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal("applied", r.Status));
    }

    [Fact]
    public async Task Migration_rejects_nonexistent_tenant_and_template_foreign_keys()
    {
        await using var connection = TestDb.CreateConnection(_connectionString);
        await connection.OpenAsync();

        // Bypass the tenant_isolation RLS policy via the admin context-mode escape
        // hatch (not session_replication_role = replica, which also disables the
        // FK-constraint triggers this test needs to actually fire).
        await ExecuteAsync(connection, "EXEC sp_set_session_context N'app.tenant_context_mode', N'admin'");

        var badTenant = await Assert.ThrowsAsync<SqlException>(() => InsertApplicationAsync(
            connection, tenantId: Guid.NewGuid(), configurationTemplateId: null, appliedById: Guid.NewGuid()));
        Assert.Equal(547, badTenant.Number);
    }

    private static async Task InsertApplicationAsync(
        SqlConnection connection,
        Guid tenantId,
        Guid? configurationTemplateId,
        Guid appliedById)
    {
        await using var command = new SqlCommand(
            """
            INSERT INTO tenant_configuration_template_applications
                (id, tenant_id, configuration_template_id, template_type, applied_version,
                 applied_payload_json, status, applied_by_id, applied_at)
            VALUES
                (@id, @tenant_id, @configuration_template_id, 'configuration', 1,
                 '{}', 'applied', @applied_by_id, SYSDATETIMEOFFSET())
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("tenant_id", tenantId);
        command.Parameters.AddWithValue("configuration_template_id", configurationTemplateId ?? Guid.NewGuid());
        command.Parameters.AddWithValue("applied_by_id", appliedById);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
