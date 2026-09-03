using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.SharedPlatform.Entities;
using ONEVO.Domain.Features.WorkManagement.Projects.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Tests.Integration.E2E;
using ONEVO.Tests.Integration.Support;
using ONEVO.Tests.Integration.Tenancy;
using Testcontainers.PostgreSql;
using Xunit;

namespace ONEVO.Tests.Integration.Features.WorkManagement;

/// <summary>
/// HTTP integration tests for POST/DELETE /api/v1/work/objectives/{id}/assets, mirroring the
/// fixture pattern in CreateProjectEndpointTests.cs (two fully-provisioned tenants via the
/// admin API + owner invite acceptance + session exchange).
/// </summary>
[Collection(WebApplicationFactoryCollection.Name)]
public class ObjectiveAssetEndpointTests : IAsyncLifetime
{
    private const string AdminHost = "admin.localhost";
    private static readonly Guid SeededPlanId = new("a1b2c3d4-0001-0001-0001-000000000001");

    private readonly CapturingEmailService _email = new();

    private PostgreSqlContainer? _postgres;
    private IntegrationTestEnvironmentScope _environmentScope = null!;
    private E2ETestFactory _factory = null!;
    private HttpClient _client = null!;
    private string _adminCookie = null!;
    private string _adminCsrfToken = null!;

    private TenantSession _tenantA = null!;
    private Guid _tenantACategoryId;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("ONEVO_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            _postgres = new PostgreSqlBuilder()
                .WithImage("postgres:16-alpine")
                .WithDatabase("onevo_objective_assets_test")
                .WithUsername("test")
                .WithPassword("test")
                .Build();
            await _postgres.StartAsync();
            connectionString = _postgres.GetConnectionString();
        }

        await AdminTestFactory.MigrateDatabaseAsync(connectionString);
        _environmentScope = new IntegrationTestEnvironmentScope(connectionString);

        _factory = new E2ETestFactory(connectionString, _email);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false
        });

        await WaitForSeedersAsync();
        await GrantCoreHrStorageAllowanceAsync();

        var loginResponse = await SendJsonAsync(HttpMethod.Post, AdminHost, "/admin/v1/auth/login",
            new { email = "test_admin@onevo.dev", password = "test_password_123" });
        var adminCookies = ParseSetCookies(loginResponse);
        _adminCsrfToken = adminCookies["admin_csrf"];
        _adminCookie = $"admin_session={adminCookies["admin_session"]}";

        _tenantA = await ProvisionAndLoginOwnerAsync("wm-asset-a", "Work Mgmt Asset Co", "owner-a@wm-asset.test");
        _tenantACategoryId = await SeedProjectCategoryAsync(_tenantA.TenantId, "General");
        await SeedEmployeeForOwnerAsync(_tenantA.TenantId, "owner-a@wm-asset.test");
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        if (_postgres is not null)
            await _postgres.DisposeAsync();
        await _environmentScope.DisposeAsync();
    }

    [Fact]
    public async Task UploadListDelete_FullRoundTrip_Succeeds()
    {
        var projectCreated = await SendCreateProjectAsync(_tenantA, _tenantACategoryId, "Asset Round Trip", "ART1");
        var defaultObjectiveId = (await ReadJsonAsync(projectCreated)).GetProperty("defaultObjective").GetProperty("id").GetGuid();
        var objectiveCreated = await SendCreateObjectiveAsync(_tenantA, defaultObjectiveId, "Design Phase", new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1), 20m);
        var objectiveId = (await ReadJsonAsync(objectiveCreated)).GetProperty("id").GetGuid();

        var uploadResponse = await SendUploadAssetAsync(_tenantA, objectiveId, "plan.pdf", "application/pdf", Encoding.UTF8.GetBytes("%PDF-1.4 test content"));
        uploadResponse.StatusCode.Should().Be(HttpStatusCode.OK, await uploadResponse.Content.ReadAsStringAsync());
        var uploadJson = await ReadJsonAsync(uploadResponse);
        var assetId = uploadJson.GetProperty("id").GetGuid();
        uploadJson.GetProperty("fileName").GetString().Should().Be("plan.pdf");
        uploadJson.GetProperty("downloadUrl").GetString().Should().NotBeNullOrEmpty();

        var detailAfterUpload = await SendGetObjectiveAsync(_tenantA, objectiveId);
        detailAfterUpload.StatusCode.Should().Be(HttpStatusCode.OK, await detailAfterUpload.Content.ReadAsStringAsync());
        var assetsAfterUpload = (await ReadJsonAsync(detailAfterUpload)).GetProperty("assets");
        assetsAfterUpload.GetArrayLength().Should().Be(1);
        assetsAfterUpload[0].GetProperty("id").GetGuid().Should().Be(assetId);

        var deleteResponse = await SendDeleteAssetAsync(_tenantA, objectiveId, assetId);
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var detailAfterDelete = await SendGetObjectiveAsync(_tenantA, objectiveId);
        (await ReadJsonAsync(detailAfterDelete)).GetProperty("assets").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task UploadAsset_DisallowedExtension_Returns400()
    {
        var projectCreated = await SendCreateProjectAsync(_tenantA, _tenantACategoryId, "Asset Reject Target", "ARJ1");
        var defaultObjectiveId = (await ReadJsonAsync(projectCreated)).GetProperty("defaultObjective").GetProperty("id").GetGuid();
        var objectiveCreated = await SendCreateObjectiveAsync(_tenantA, defaultObjectiveId, "Design Phase", new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1), 20m);
        var objectiveId = (await ReadJsonAsync(objectiveCreated)).GetProperty("id").GetGuid();

        var uploadResponse = await SendUploadAssetAsync(_tenantA, objectiveId, "virus.exe", "application/x-msdownload", new byte[] { 1, 2, 3 });

        uploadResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DeleteAsset_NotBelongingToObjective_Returns404()
    {
        var projectCreated = await SendCreateProjectAsync(_tenantA, _tenantACategoryId, "Asset Isolation Target", "AIT1");
        var defaultObjectiveId = (await ReadJsonAsync(projectCreated)).GetProperty("defaultObjective").GetProperty("id").GetGuid();
        var firstObjective = (await ReadJsonAsync(await SendCreateObjectiveAsync(_tenantA, defaultObjectiveId, "Phase A", new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1), 10m))).GetProperty("id").GetGuid();
        var secondObjective = (await ReadJsonAsync(await SendCreateObjectiveAsync(_tenantA, defaultObjectiveId, "Phase B", new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1), 10m))).GetProperty("id").GetGuid();
        var uploadJson = await ReadJsonAsync(await SendUploadAssetAsync(_tenantA, firstObjective, "plan.pdf", "application/pdf", Encoding.UTF8.GetBytes("content")));
        var assetId = uploadJson.GetProperty("id").GetGuid();

        var deleteResponse = await SendDeleteAssetAsync(_tenantA, secondObjective, assetId);

        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private async Task<HttpResponseMessage> SendUploadAssetAsync(TenantSession session, Guid objectiveId, string fileName, string contentType, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "File", fileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/work/objectives/{objectiveId}/assets") { Content = form };
        request.Headers.Host = session.Host;
        request.Headers.Add("Cookie", session.SessionCookie);
        request.Headers.Add("X-CSRF-Token", session.CsrfHeader);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendDeleteAssetAsync(TenantSession session, Guid objectiveId, Guid assetId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/work/objectives/{objectiveId}/assets/{assetId}");
        request.Headers.Host = session.Host;
        request.Headers.Add("Cookie", session.SessionCookie);
        request.Headers.Add("X-CSRF-Token", session.CsrfHeader);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendGetObjectiveAsync(TenantSession session, Guid objectiveId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/work/objectives/{objectiveId}");
        request.Headers.Host = session.Host;
        request.Headers.Add("Cookie", session.SessionCookie);
        request.Headers.Add("X-CSRF-Token", session.CsrfHeader);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendCreateProjectAsync(TenantSession session, Guid categoryId, string name, string identifier)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(categoryId.ToString()), "CategoryId" },
            { new StringContent(name), "Name" },
            { new StringContent(identifier), "Identifier" },
            { new StringContent("2026-01-01"), "StartDate" },
            { new StringContent("2026-06-01"), "TargetDate" },
            { new StringContent("2026-06-15"), "ReleaseDate" },
            { new StringContent("40"), "DefaultObjectiveAllocatedHours" }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/work/projects") { Content = form };
        request.Headers.Host = session.Host;
        request.Headers.Add("Cookie", session.SessionCookie);
        request.Headers.Add("X-CSRF-Token", session.CsrfHeader);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendCreateObjectiveAsync(
        TenantSession session, Guid parentObjectiveId, string title, DateOnly startDate, DateOnly endDate, decimal allocatedHours)
    {
        var body = new { parentObjectiveId, title, description = "test description", startDate, endDate, allocatedHours, headUserId = (Guid?)null };
        return await SendJsonAsync(HttpMethod.Post, session.Host, "/api/v1/work/objectives", body,
            cookie: session.SessionCookie, csrfToken: session.CsrfHeader);
    }

    private sealed record TenantSession(Guid TenantId, string Host, string SessionCookie, string CsrfHeader);

    private async Task<TenantSession> ProvisionAndLoginOwnerAsync(string slug, string companyName, string ownerEmail)
    {
        const string ownerPassword = "OwnerPass@2026!";
        var host = $"{slug}.localhost";

        var createBody = new
        {
            company_name = companyName,
            slug,
            industry_profile = "technology",
            company_size_range = "11-50",
            legal_entity_name = companyName,
            registration_number = $"PV-{slug}",
            country = "LK",
            timezone = "Asia/Colombo",
            currency = "LKR",
            subscription = new { plan_id = SeededPlanId, billing_cycle = "monthly", commercial_model = "standard" },
            owner_invite = new
            {
                email = ownerEmail,
                first_name = "Test",
                last_name = "Owner",
                completion_methods = new[] { "password" }
            }
        };

        var createResponse = await SendJsonAsync(HttpMethod.Post, AdminHost, "/admin/v1/tenants", createBody,
            cookie: _adminCookie, csrfToken: _adminCsrfToken, idempotencyKey: Guid.NewGuid().ToString());
        var createJson = await ReadJsonAsync(createResponse);
        createResponse.StatusCode.Should().Be(HttpStatusCode.Created, createJson.ToString());
        var tenantId = createJson.GetProperty("tenantId").GetGuid();

        await GrantWorkManagementAccessToOwnerRoleAsync(tenantId);

        var inviteToken = await WaitForInviteTokenForAsync(ownerEmail);
        inviteToken.Should().NotBeNullOrEmpty();

        var acceptResponse = await SendJsonAsync(HttpMethod.Post, host,
            $"/api/v1/auth/invitations/{inviteToken}/accept-password",
            new
            {
                password = ownerPassword,
                confirm_password = ownerPassword,
                acceptances = new[]
                {
                    new { document_type = "terms", version = "1.0", decision = "accepted" },
                    new { document_type = "privacy_notice", version = "1.0", decision = "acknowledged" }
                }
            });
        acceptResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var confirmResponse = await SendJsonAsync(HttpMethod.Patch, AdminHost,
            $"/admin/v1/tenants/{tenantId}/provision/confirm", new { confirm = true },
            cookie: _adminCookie, csrfToken: _adminCsrfToken);
        confirmResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        const string baseHost = "localhost";
        var loginResponse = await SendJsonAsync(HttpMethod.Post, baseHost, "/api/v1/auth/login",
            new { email = ownerEmail, password = ownerPassword });
        loginResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var loginJson = await ReadJsonAsync(loginResponse);
        var continueUrl = new Uri(loginJson.GetProperty("continue_url").GetString()!, UriKind.Absolute);
        var exchangeCode = QueryHelpers.ParseQuery(continueUrl.Query)["code"].ToString();

        var exchangeResponse = await SendJsonAsync(HttpMethod.Post, host, "/api/v1/auth/session-exchange", new { code = exchangeCode });
        exchangeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookies = ParseSetCookies(exchangeResponse);

        var sessionCookie = $"onevo_session={cookies["onevo_session"]}; onevo_csrf={cookies["onevo_csrf"]}";
        var csrfHeader = Uri.UnescapeDataString(cookies["onevo_csrf"]);

        return new TenantSession(tenantId, host, sessionCookie, csrfHeader);
    }

    private async Task<string?> WaitForInviteTokenForAsync(string email)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var template in _email.Templates)
            {
                if (template.TemplateId != "tenant_owner_invite") continue;
                if (!string.Equals(template.To, email, StringComparison.OrdinalIgnoreCase)) continue;
                if (template.Data.TryGetProperty("invite_token", out var token)) return token.GetString();
            }
            await Task.Delay(250);
        }
        return null;
    }

    private async Task WaitForSeedersAsync()
    {
        await using (var migrateScope = _factory.Services.CreateAsyncScope())
        {
            var migrateDb = migrateScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await migrateDb.Database.MigrateAsync();
        }

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            try
            {
                var permissionsReady = await db.Set<ONEVO.Domain.Features.Auth.Entities.Permission>().AnyAsync();
                var planReady = await db.Set<ONEVO.Domain.Features.SharedPlatform.Entities.SubscriptionPlan>().AnyAsync(p => p.Id == SeededPlanId);
                if (permissionsReady && planReady) return;
            }
            catch { /* Schema not created yet; keep polling. */ }
            await Task.Delay(250);
        }

        throw new TimeoutException("Seeders did not finish within 30s (permissions / subscription plan missing).");
    }

    /// <summary>
    /// No module_catalog row carries a real storage_reference in the production seed data yet
    /// (ModuleCatalogSeeder leaves every module at "[]"), and no platform default is configured
    /// for the Test environment - so any tenant is "storage_not_entitled" (403) by default. This
    /// mirrors LegalEntitiesIntegrationTests.GrantCoreHrStorageAllowanceAsync's own workaround:
    /// grant the "core_hr" module (present on every tenant's subscription) a real allowance for
    /// the "11-50" company size range used when provisioning tenants in this test file, purely so
    /// the asset upload tests below can exercise the real quota path. Test-only; no production
    /// code or seed data is touched.
    /// </summary>
    private async Task GrantCoreHrStorageAllowanceAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var coreHr = await db.Set<ModuleCatalogItem>().SingleAsync(m => m.ModuleKey == "core_hr");
        coreHr.IsStorageConsuming = true;
        coreHr.StorageReference = """[{"min_employees":1,"max_employees":100,"storage_gb":50}]""";
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedProjectCategoryAsync(Guid tenantId, string name)
    {
        using var scope = _factory.Services.CreateScope();
        var switcher = scope.ServiceProvider.GetRequiredService<ITenantContextSwitcher>();
        await switcher.SwitchToTenantAsync(new TenantRegistryEntry(tenantId, tenantId.ToString(), TenantStatus.Active, null));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = new ProjectCategory
        {
            Id = Guid.NewGuid(), TenantId = tenantId, Name = name, IsActive = true,
            CreatedById = Guid.NewGuid(), CreatedAt = DateTimeOffset.UtcNow
        };
        db.ProjectCategories.Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task SeedEmployeeForOwnerAsync(Guid tenantId, string ownerEmail)
    {
        using var scope = _factory.Services.CreateScope();
        var switcher = scope.ServiceProvider.GetRequiredService<ITenantContextSwitcher>();
        await switcher.SwitchToTenantAsync(new TenantRegistryEntry(tenantId, tenantId.ToString(), TenantStatus.Active, null));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(u => u.TenantId == tenantId && u.Email == ownerEmail);

        db.Employees.Add(new ONEVO.Domain.Features.CoreHr.Entities.Employee
        {
            Id = Guid.NewGuid(), TenantId = tenantId, UserId = user.Id, EmployeeNumber = "OWNER-1",
            FirstName = "Test", LastName = "Owner", Email = ownerEmail,
            HireDate = DateOnly.FromDateTime(DateTime.UtcNow), EmploymentStatusId = EmploymentStatusIds.Active,
            CreatedById = user.Id, CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task GrantWorkManagementAccessToOwnerRoleAsync(Guid tenantId)
    {
        using var scope = _factory.Services.CreateScope();
        var switcher = scope.ServiceProvider.GetRequiredService<ITenantContextSwitcher>();
        await switcher.SwitchToTenantAsync(new TenantRegistryEntry(tenantId, tenantId.ToString(), TenantStatus.Active, null));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var ownerRole = await db.Roles.SingleAsync(r => r.TenantId == tenantId && r.Name == "Owner");

        var workManagementPermissions = await db.Permissions.Where(p => p.Module == "work_management").ToListAsync();
        var alreadyGrantedIds = (await db.RolePermissions.Where(rp => rp.RoleId == ownerRole.Id).Select(rp => rp.PermissionId).ToListAsync()).ToHashSet();

        foreach (var permission in workManagementPermissions)
        {
            if (!alreadyGrantedIds.Contains(permission.Id))
                db.RolePermissions.Add(new ONEVO.Domain.Features.Auth.Entities.RolePermission { TenantId = tenantId, RoleId = ownerRole.Id, PermissionId = permission.Id });
        }

        var subscription = await db.TenantSubscriptions.Where(s => s.TenantId == tenantId).OrderByDescending(s => s.CreatedAt).FirstAsync();
        var modules = JsonSerializer.Deserialize<List<string>>(subscription.SelectedModulesJson) ?? [];
        if (!modules.Contains("work_management"))
        {
            modules.Add("work_management");
            subscription.SelectedModulesJson = JsonSerializer.Serialize(modules);
        }

        await db.SaveChangesAsync();
    }

    private async Task<HttpResponseMessage> SendJsonAsync(
        HttpMethod method, string host, string path, object? body,
        string? cookie = null, string? csrfToken = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Host = host;
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (csrfToken is not null) request.Headers.Add("X-CSRF-Token", csrfToken);
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Dictionary<string, string> ParseSetCookies(HttpResponseMessage response)
    {
        var cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!response.Headers.TryGetValues("Set-Cookie", out var values)) return cookies;
        foreach (var raw in values)
        {
            var pair = raw.Split(';', 2)[0];
            var idx = pair.IndexOf('=');
            if (idx > 0) cookies[pair[..idx].Trim()] = pair[(idx + 1)..].Trim();
        }
        return cookies;
    }
}
