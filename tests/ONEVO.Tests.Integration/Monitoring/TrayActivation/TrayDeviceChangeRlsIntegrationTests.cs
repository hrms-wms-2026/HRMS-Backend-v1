using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.Monitoring.TrayActivation.Entities;
using ONEVO.Domain.Features.Monitoring.TrayActivation.Enums;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Tests.Integration.Auth;
using ONEVO.Tests.Integration.Support;

namespace ONEVO.Tests.Integration.Monitoring.TrayActivation;

/// <summary>
/// TRAY-01: connecting a second laptop saves a device change request. The host uses the production database
/// wiring (crownus_app with row-level security). TrayActivationIntegrationTests runs as an admin, where
/// row-level security hides nothing, so it could not catch the missing request. Requires Docker.
/// </summary>
[Collection(WebApplicationFactoryCollection.Name)]
public sealed class TrayDeviceChangeRlsIntegrationTests : IAsyncLifetime
{
    private const string FirstLaptop = "fp-first-laptop";
    private const string SecondLaptop = "fp-second-laptop";

    private readonly SystemDateTimeProvider _clock = new();
    private string _adminConnectionString = null!;
    private IntegrationTestEnvironmentScope _environmentScope = null!;
    private BaseForgotPasswordRestrictedRoleTestFactory _factory = null!;
    private HttpClient _client = null!;

    public enum ConnectPath
    {
        ActivationCode,
        Browser,
    }

    public async Task InitializeAsync()
    {
        _adminConnectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        _environmentScope = new IntegrationTestEnvironmentScope(_adminConnectionString);
        _factory = new BaseForgotPasswordRestrictedRoleTestFactory(_environmentScope.DefaultConnectionString);
        _client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false
        });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _environmentScope.DisposeAsync();
    }

    [Theory]
    [InlineData(ConnectPath.ActivationCode)]
    [InlineData(ConnectPath.Browser)]
    public async Task SecondLaptop_SavesOneRequest_AndConnectsAfterApproval(ConnectPath path)
    {
        var seed = await SeedUserAsync(withEmployee: true);
        (await ConnectAsync(path, seed, FirstLaptop)).StatusCode.Should().Be(HttpStatusCode.OK);

        await ShouldFailWithAsync(await ConnectAsync(path, seed, SecondLaptop), "device_change_pending");
        await ShouldFailWithAsync(await ConnectAsync(path, seed, SecondLaptop), "device_change_pending");

        await using (var db = AdminContext())
        {
            var request = await db.DeviceChangeRequests.IgnoreQueryFilters()
                .SingleAsync(r => r.TenantId == seed.TenantId);
            request.EmployeeId.Should().Be(seed.EmployeeId!.Value);
            request.LegalEntityId.Should().Be(seed.LegalEntityId, "the approver's inbox lists requests per legal entity");
            request.Status.Should().Be(DeviceChangeRequest.StatusPending);
            request.NewDeviceFingerprint.Should().Be(SecondLaptop);

            // What DeviceChangeRequestWorkflow does when the approver accepts.
            var firstDevice = await db.TrayDeviceRegistrations.IgnoreQueryFilters()
                .SingleAsync(d => d.Id == request.CurrentDeviceRegistrationId);
            firstDevice.DeviceFingerprint.Should().Be(FirstLaptop);
            firstDevice.IsActive = false;
            request.Status = DeviceChangeRequest.StatusApproved;
            await db.SaveChangesAsync();
        }

        (await ConnectAsync(path, seed, SecondLaptop)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(ConnectPath.ActivationCode)]
    [InlineData(ConnectPath.Browser)]
    public async Task SecondLaptop_OfAUserWithoutAnEmployeeRecord_IsNotToldThatARequestWasSent(ConnectPath path)
    {
        var seed = await SeedUserAsync(withEmployee: false);
        (await ConnectAsync(path, seed, FirstLaptop)).StatusCode.Should().Be(HttpStatusCode.OK);

        await ShouldFailWithAsync(await ConnectAsync(path, seed, SecondLaptop), "employee_record_missing");

        await using var db = AdminContext();
        (await db.DeviceChangeRequests.IgnoreQueryFilters().AnyAsync(r => r.TenantId == seed.TenantId)).Should().BeFalse();
    }

    private sealed record Seed(Guid TenantId, Guid UserId, Guid LegalEntityId, Guid? EmployeeId);

    private async Task<Seed> SeedUserAsync(bool withEmployee)
    {
        var slug = $"tray01-{Guid.NewGuid():N}"[..20];
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(), Name = slug, Slug = slug, CompanySizeRange = "1-10", Status = TenantStatus.Active
        };
        var user = TestUsers.For(tenant.Id, Guid.NewGuid());
        var legalEntity = new LegalEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, Name = $"{slug} Company",
            CountryCode = "US", CurrencyCode = "USD", IsActive = true, IsPrimary = true
        };
        var employee = new Employee
        {
            Id = Guid.NewGuid(), TenantId = tenant.Id, UserId = user.Id, LegalEntityId = legalEntity.Id,
            EmployeeNumber = "EMP-1", FirstName = "Test", LastName = "User", Email = user.Email,
            EmploymentTypeId = 1, EmploymentStatusId = 1, HireDate = new DateOnly(2025, 1, 1),
            CreatedAt = _clock.UtcNow, CreatedById = user.Id
        };

        await using var db = AdminContext();
        db.Tenants.Add(tenant);
        db.Users.Add(user);
        db.LegalEntities.Add(legalEntity);
        if (withEmployee)
            db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return new Seed(tenant.Id, user.Id, legalEntity.Id, withEmployee ? employee.Id : null);
    }

    private Task<HttpResponseMessage> ConnectAsync(ConnectPath path, Seed seed, string fingerprint) =>
        path == ConnectPath.Browser
            ? ConnectViaBrowserAsync(seed, fingerprint)
            : ConnectWithActivationCodeAsync(seed, fingerprint);

    private async Task<HttpResponseMessage> ConnectWithActivationCodeAsync(Seed seed, string fingerprint)
    {
        // Real codes never contain 0 or 1.
        var code = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant().Replace('0', 'Y').Replace('1', 'Z');
        await using (var db = AdminContext())
        {
            db.TrayActivationCodes.Add(new TrayActivationCode
            {
                Id = Guid.NewGuid(), TenantId = seed.TenantId, UserId = seed.UserId, LegalEntityId = seed.LegalEntityId,
                CodeHash = Hash(code), ExpiresAt = _clock.UtcNow.AddMinutes(5), CreatedAt = _clock.UtcNow
            });
            await db.SaveChangesAsync();
        }

        return await PostAsync("/api/v1/monitoring/activation/exchange",
            new { code, deviceName = "Laptop", deviceOs = "Windows 11", deviceFingerprint = fingerprint });
    }

    private async Task<HttpResponseMessage> ConnectViaBrowserAsync(Seed seed, string fingerprint)
    {
        var deviceCode = Guid.NewGuid().ToString("N");
        await using (var db = AdminContext())
        {
            db.TrayDeviceAuthorizations.Add(new TrayDeviceAuthorization
            {
                Id = Guid.NewGuid(), DeviceCodeHash = Hash(deviceCode), UserCodeHash = Hash(Guid.NewGuid().ToString("N")),
                DeviceFingerprintHash = Hash(fingerprint), DeviceName = "Laptop", DeviceOs = "Windows 11",
                ClientVersion = "1.0.0", Status = DeviceAuthorizationStatus.Approved,
                ApprovedTenantId = seed.TenantId, ApprovedUserId = seed.UserId, ApprovedLegalEntityId = seed.LegalEntityId,
                CreatedAt = _clock.UtcNow, ApprovedAt = _clock.UtcNow, ExpiresAt = _clock.UtcNow.AddMinutes(5)
            });
            await db.SaveChangesAsync();
        }

        return await PostAsync("/api/v1/monitoring/device-authorization/token",
            new { device_code = deviceCode, device_fingerprint = fingerprint });
    }

    private async Task<HttpResponseMessage> PostAsync(string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Host = "localhost";
        return await _client.SendAsync(request);
    }

    private static async Task ShouldFailWithAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeFalse();
        using var problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("code").GetString().Should().Be(code, body);
    }

    private string Hash(string value)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ITrayTokenService>().HashToken(value);
    }

    private ApplicationDbContext AdminContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseTestSqlServer(_adminConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options,
        new AuditableEntityInterceptor(new AnonymousCurrentUser(), _clock),
        new SoftDeleteInterceptor(_clock),
        new DomainEventDispatchInterceptor(new NoOpPublisher()),
        new TenantContextAccessor());
}
