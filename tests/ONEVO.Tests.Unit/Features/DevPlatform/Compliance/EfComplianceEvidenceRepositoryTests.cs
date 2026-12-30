using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.Monitoring.PermissionConsent.Entities;
using ONEVO.Domain.Features.Monitoring.TrayActivation.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.DevPlatform.Compliance;
using ONEVO.Tests.Unit.Features.Auth;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Compliance;

/// <summary>Names, filters, order and paging of the evidence lists, on SQLite in memory.</summary>
public sealed class EfComplianceEvidenceRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection = new("Data Source=:memory:;Foreign Keys=False");
    private readonly ApplicationDbContext _db;
    private readonly EfComplianceEvidenceRepository _sut;

    private readonly Tenant _acme = new() { Id = Guid.NewGuid(), Name = "Acme Ltd", Slug = "acme" };
    private readonly Tenant _globex = new() { Id = Guid.NewGuid(), Name = "Globex", Slug = "globex" };
    private readonly User _jane;
    private readonly User _deleted;
    private readonly LegalAcceptanceRecord _janeTerms;
    private readonly LegalAcceptanceRecord _janePrivacy;
    private readonly LegalAcceptanceRecord _deletedTerms;
    private readonly LegalAcceptanceRecord _strayTerms;
    private readonly Employee _ravi;
    private readonly MonitoringPermissionConsent _raviFirst;
    private readonly MonitoringPermissionConsent _raviSecond;
    private readonly MonitoringPermissionConsent _unknownEmployee;

    public EfComplianceEvidenceRepositoryTests()
    {
        _connection.Open();
        var clock = new FixedClock();
        _db = new SqliteTestApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).UseSnakeCaseNamingConvention().Options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), clock),
            new SoftDeleteInterceptor(clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            new TenantContextAccessor());
        _db.Database.EnsureCreated();
        _sut = new EfComplianceEvidenceRepository(_db);

        _jane = new User { Id = Guid.NewGuid(), TenantId = _acme.Id, Email = "jane@acme.test", FirstName = "Jane", LastName = "Doe" };
        _deleted = new User
        {
            Id = Guid.NewGuid(), TenantId = _acme.Id, Email = "gone@acme.test", FirstName = "Gone", LastName = "Person", IsDeleted = true,
        };
        _janeTerms = Acceptance(_acme.Id, _jane.Id, "terms", "2.0", Noon.AddHours(-1));
        _janePrivacy = Acceptance(_acme.Id, _jane.Id, "privacy_notice", "1.0", Noon.AddDays(-2));
        _deletedTerms = Acceptance(_acme.Id, _deleted.Id, "terms", "1.0", Noon.AddDays(-3));
        // Same user id under another tenant: her name must not appear on it.
        _strayTerms = Acceptance(_globex.Id, _jane.Id, "terms", "2.0", Noon.AddDays(-4));

        _ravi = new Employee
        {
            Id = Guid.NewGuid(), TenantId = _globex.Id, EmployeeNumber = "GX-007",
            FirstName = "Ravi", LastName = "Kumar", Email = "ravi@globex.test",
        };
        var laptop = new TrayDeviceRegistration
        {
            Id = Guid.NewGuid(), TenantId = _globex.Id, DeviceName = "RAVI-LAPTOP", DeviceOs = "Windows 11", DeviceFingerprint = "f",
        };
        _raviFirst = Consent(_globex.Id, _ravi.Id, laptop.Id, Noon.AddDays(-5), camera: false);
        _raviSecond = Consent(_globex.Id, _ravi.Id, laptop.Id, Noon.AddDays(-1), camera: true);
        _unknownEmployee = Consent(_acme.Id, Guid.NewGuid(), Guid.NewGuid(), Noon.AddDays(-6), camera: false);

        _db.AddRange(_acme, _globex, _jane, _deleted, _janeTerms, _janePrivacy, _deletedTerms, _strayTerms);
        _db.AddRange(_ravi, laptop, _raviFirst, _raviSecond, _unknownEmployee);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Acceptances_AreNewestFirst_InPages_WithNames()
    {
        var first = await _sut.ListLegalAcceptancesAsync(new LegalAcceptanceFilter(), 1, 2);
        var second = await _sut.ListLegalAcceptancesAsync(new LegalAcceptanceFilter(), 2, 2);

        first.Total.Should().Be(4);
        first.Items.Select(r => r.Id).Should().Equal(_janeTerms.Id, _janePrivacy.Id);
        second.Items.Select(r => r.Id).Should().Equal(_deletedTerms.Id, _strayTerms.Id);
        first.Items[0].Should().BeEquivalentTo(new
        {
            TenantName = "Acme Ltd", UserName = "Jane Doe", UserEmail = "jane@acme.test", DocumentType = "terms",
            DocumentVersion = "2.0", Decision = "accepted", Required = true, IpAddress = "10.0.0.1", Source = "web",
        });
    }

    [Fact]
    public async Task Acceptances_KeepTheRowAndTheId_WhenTheUserWasDeleted_OrBelongsToAnotherTenant()
    {
        var (items, _) = await _sut.ListLegalAcceptancesAsync(new LegalAcceptanceFilter(), 1, 25);

        items.Single(r => r.Id == _deletedTerms.Id).Should().BeEquivalentTo(
            new { UserId = _deleted.Id, UserName = (string?)null, UserEmail = (string?)null, TenantName = "Acme Ltd" });
        items.Single(r => r.Id == _strayTerms.Id).Should().BeEquivalentTo(
            new { UserId = _jane.Id, UserName = (string?)null, UserEmail = (string?)null, TenantName = "Globex" });
    }

    [Theory]
    [InlineData("JANE d", 2)]
    [InlineData("jane@acme", 2)]
    [InlineData("acme ltd", 3)]
    [InlineData("nothing like this", 0)]
    public async Task Acceptances_Search_MatchesCompanyNameAndEmail_InAnyCase(string search, int expected)
    {
        var (items, total) = await _sut.ListLegalAcceptancesAsync(new LegalAcceptanceFilter(Search: search), 1, 25);

        total.Should().Be(expected);
        items.Should().HaveCount(expected);
    }

    [Fact]
    public async Task Acceptances_FilterByTenantDocumentVersionDateAndUserId()
    {
        var byTenant = await _sut.ListLegalAcceptancesAsync(new LegalAcceptanceFilter(TenantId: _globex.Id), 1, 25);
        var byDocument = await _sut.ListLegalAcceptancesAsync(
            new LegalAcceptanceFilter(DocumentType: "terms", DocumentVersion: "2.0", From: Noon.AddDays(-1), To: Noon), 1, 25);
        var byDeletedUser = await _sut.ListLegalAcceptancesAsync(new LegalAcceptanceFilter(Search: _deleted.Id.ToString()), 1, 25);

        byTenant.Items.Select(r => r.Id).Should().Equal(_strayTerms.Id);
        byDocument.Items.Select(r => r.Id).Should().Equal(_janeTerms.Id);
        byDeletedUser.Items.Select(r => r.Id).Should().Equal(_deletedTerms.Id);
    }

    [Fact]
    public async Task Consents_KeepEveryAcceptance_WithEmployeeDeviceAndPermissions()
    {
        var (items, total) = await _sut.ListMonitoringConsentsAsync(new MonitoringConsentFilter(), 1, 25);

        total.Should().Be(3);
        items.Select(r => r.Id).Should().Equal(_raviSecond.Id, _raviFirst.Id, _unknownEmployee.Id);
        items[0].Should().BeEquivalentTo(new
        {
            TenantName = "Globex", EmployeeNumber = "GX-007", EmployeeName = "Ravi Kumar", EmployeeEmail = "ravi@globex.test",
            DeviceName = "RAVI-LAPTOP", DeviceOs = "Windows 11", ScreenMonitoring = true, CameraAccess = true, LocationAccess = false,
        });
        items[1].CameraAccess.Should().BeFalse();
        items[2].Should().BeEquivalentTo(
            new { _unknownEmployee.EmployeeId, EmployeeName = (string?)null, DeviceName = (string?)null, TenantName = "Acme Ltd" });
    }

    [Theory]
    [InlineData("gx-007", 2)]
    [InlineData("ravi kumar", 2)]
    [InlineData("RAVI@", 2)]
    [InlineData("ACME", 1)]
    [InlineData("nothing like this", 0)]
    public async Task Consents_Search_MatchesCompanyNameNumberAndEmail_InAnyCase(string search, int expected)
        => (await _sut.ListMonitoringConsentsAsync(new MonitoringConsentFilter(Search: search), 1, 25)).Total.Should().Be(expected);

    [Fact]
    public async Task Consents_FilterByTenantDateAndEmployeeId()
    {
        var byTenant = await _sut.ListMonitoringConsentsAsync(new MonitoringConsentFilter(TenantId: _acme.Id), 1, 25);
        var byDate = await _sut.ListMonitoringConsentsAsync(
            new MonitoringConsentFilter(Search: _ravi.Id.ToString(), From: Noon.AddDays(-2), To: Noon), 1, 25);

        byTenant.Items.Select(r => r.Id).Should().Equal(_unknownEmployee.Id);
        byDate.Items.Select(r => r.Id).Should().Equal(_raviSecond.Id);
    }

    private static LegalAcceptanceRecord Acceptance(Guid tenantId, Guid userId, string type, string version, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, DocumentType = type, DocumentVersion = version,
        Decision = "accepted", Required = true, DecidedAt = at, IpAddress = "10.0.0.1", UserAgent = "test",
    };

    private static MonitoringPermissionConsent Consent(Guid tenantId, Guid employeeId, Guid deviceId, DateTimeOffset at, bool camera) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenantId, EmployeeId = employeeId, DeviceRegistrationId = deviceId,
        AcceptedAt = at, CreatedAt = at, ScreenMonitoring = true, AppTracking = true, CameraAccess = camera,
    };

    private sealed class FixedClock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow => Noon;
        public DateOnly Today => DateOnly.FromDateTime(Noon.UtcDateTime);
    }
}
