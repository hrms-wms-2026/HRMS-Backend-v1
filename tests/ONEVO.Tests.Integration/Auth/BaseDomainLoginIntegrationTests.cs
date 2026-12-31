using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Tests.Integration.Support;

namespace ONEVO.Tests.Integration.Auth;

/// <summary>
/// Shared, one-time-per-class setup for BaseDomainLoginIntegrationTests: clones the database and
/// boots the WebApplicationFactory once. xUnit's IClassFixture constructs this ONCE and disposes it
/// once after every fact in the class has run, instead of IAsyncLifetime's default of once PER
/// fact - previously this class's own InitializeAsync (real WebApplicationFactory host boot) ran
/// 26 times, once per [Fact]. Unlike the OrgStructure classes, this file has no shared fixture
/// tenants at all - every fact seeds its own tenant/user directly via SeedActiveUserAsync with a
/// verified-unique slug (checked: no two facts reuse the same slug), so there is no cross-fact
/// state-sharing risk from converting this class; every exact-count assertion here is already
/// scoped to a fact's own freshly-seeded tenant/user (e.g. LegalAcceptanceRace's LegalAcceptanceRecords
/// query filters by that fact's own TenantId+UserId), and Cleanup_DeletesOldExpiredAndConsumedRows_
/// ButKeepsRecentOnes's exact deletedCount==2 only counts rows deliberately backdated 25-41 hours,
/// so other facts' naturally-fresh challenge rows are never old enough to be swept by the same run.
/// </summary>
public sealed class BaseDomainLoginIntegrationTestsFixture : IAsyncLifetime
{
    private IntegrationTestEnvironmentScope _environmentScope = null!;
    private BaseDomainLoginTestFactory _factory = null!;
    private HttpClient _client = null!;

    public HttpClient Client => _client;
    public BaseDomainLoginTestFactory Factory => _factory;

    /// <summary>
    /// Empties AuthRateLimitingMiddleware's per-IP counters (every request here comes from the same
    /// test client) and the host's in-memory cache. Before this class moved to a shared fixture,
    /// each fact booted its own host and so started with fresh counters. Calling this per fact keeps
    /// that isolation, so the ~25 legal complete-login calls across all facts don't trip the
    /// 20-per-5-minutes per-IP limit that a single real login flow never reaches. Since task 21 the
    /// counters live in IAttemptCounter, not IMemoryCache, so compacting the cache alone no longer
    /// resets them.
    /// </summary>
    public void ResetInMemoryRateLimits()
    {
        _factory.Services.GetRequiredService<BaseDomainLoginTestFactory.ResettableAttemptCounter>().Reset();
        if (_factory.Services.GetRequiredService<IMemoryCache>() is MemoryCache cache)
            cache.Compact(1.0);
    }

    public async Task InitializeAsync()
    {
        // Cloned from the shared, already-migrated template (see SharedSqlServerTemplate) - roles
        // and migrations already exist before the environment scope's crownus_app connection string
        // is opened by Program.cs's pre-Build() DatabaseConnectionStartupValidator, and the
        // environment scope must be in place before BaseDomainLoginTestFactory is constructed -
        // accessing _factory.Services/CreateClient() is what first triggers Program.cs's top-level
        // startup code, including hosted services like PermissionSeeder that assume migrations have
        // already applied.
        var connectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        _environmentScope = new IntegrationTestEnvironmentScope(connectionString);

        _factory = new BaseDomainLoginTestFactory(connectionString);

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

    public async Task<(Guid TenantId, Guid UserId, string Email)> SeedActiveUserAsync(
        string tenantSlug, string email, string password)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = tenantSlug,
            Slug = tenantSlug,
            CompanySizeRange = "1-10",
            Status = TenantStatus.Active
        };
        var user = new User
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, 12),
            FirstName = "Test",
            LastName = "User",
            IsActive = true
        };

        db.Tenants.Add(tenant);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        return (tenant.Id, user.Id, user.Email);
    }

    public async Task SeedVerifiedMfaAsync(Guid tenantId, Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var encryption = scope.ServiceProvider.GetRequiredService<IEncryptionService>();

        db.UserMfas.Add(new UserMfa
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserId = userId,
            MethodType = "totp",
            Secret = encryption.Encrypt("JBSWY3DPEHPK3PXP"),
            IsVerified = true
        });
        await db.SaveChangesAsync();
    }

    public async Task<HttpResponseMessage> PostLoginAsync(string email, string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
        request.Headers.Host = "localhost";
        request.Content = JsonContent.Create(new { email, password });
        return await _client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PostSelectWorkspaceAsync(string loginChallenge, string workspace)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login/select-workspace");
        request.Headers.Host = "localhost";
        request.Content = JsonContent.Create(new { login_challenge = loginChallenge, workspace });
        return await _client.SendAsync(request);
    }

    public async Task<string> ExtractLoginChallengeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("login_challenge").GetString()!;
    }

    public string ExtractCookieValue(HttpResponseMessage response, string cookieName)
    {
        var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values
            : Enumerable.Empty<string>();

        foreach (var cookie in setCookies)
        {
            var pair = cookie.Split(';')[0];
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && parts[0] == cookieName)
                return parts[1];
        }

        throw new InvalidOperationException($"Cookie '{cookieName}' not found in response.");
    }

    /// <summary>
    /// Confirms crownus_session/crownus_csrf are absent, without over-asserting "no Set-Cookie header
    /// at all" - a legal-acceptance response legitimately deletes crownus_legal_pending/
    /// crownus_legal_csrf via Set-Cookie even on the exchange-required path.
    /// </summary>
    public void AssertNoTenantSessionCookies(HttpResponseMessage response)
    {
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.ToList()
            : new List<string>();
        cookies.Should().NotContain(
            c => c.StartsWith("crownus_session=", StringComparison.Ordinal),
            "the base host must never set crownus_session");
        cookies.Should().NotContain(
            c => c.StartsWith("crownus_csrf=", StringComparison.Ordinal),
            "the base host must never set crownus_csrf");
        cookies.Should().NotContain(
            c => c.StartsWith("crownus_last_tenant=", StringComparison.Ordinal),
            "the last-tenant hint must only be set on a completed sign-in, never a pending gate");
    }

    /// <summary>
    /// Completes the pre-session Legal &amp; Privacy flow using the crownus_legal_pending/
    /// crownus_legal_csrf cookies from a legal_acceptance_required response, accepting the bootstrap
    /// dev terms/privacy_notice versions.
    /// </summary>
    public async Task<HttpResponseMessage> CompleteLegalAcceptanceAsync(HttpResponseMessage priorResponse)
    {
        var legalPending = ExtractCookieValue(priorResponse, "crownus_legal_pending");
        var legalCsrf = ExtractCookieValue(priorResponse, "crownus_legal_csrf");
        var priorBody = await priorResponse.Content.ReadAsStringAsync();
        using var priorDocument = JsonDocument.Parse(priorBody);
        var continueUrl = new Uri(
            priorDocument.RootElement.GetProperty("continue_url").GetString()!,
            UriKind.Absolute);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            continueUrl.PathAndQuery);
        request.Headers.Host = continueUrl.Host;
        request.Headers.Add("Cookie", $"crownus_legal_pending={legalPending}; crownus_legal_csrf={legalCsrf}");
        request.Headers.Add("X-CSRF-Token", legalCsrf);
        request.Content = JsonContent.Create(new
        {
            acceptances = new[]
            {
                new { document_type = "terms", version = "1.0", decision = "accepted" },
                new { document_type = "privacy_notice", version = "1.0", decision = "acknowledged" }
            }
        });

        return await _client.SendAsync(request);
    }

    /// <summary>
    /// Extracts continue_url + opaque code from a fully-authenticated base-host response and
    /// completes the handoff by POSTing to the tenant host's session-exchange endpoint.
    /// </summary>
    public async Task<HttpResponseMessage> CompleteTenantSessionExchangeAsync(HttpResponseMessage priorResponse)
    {
        var priorBody = await priorResponse.Content.ReadAsStringAsync();
        using var priorDocument = JsonDocument.Parse(priorBody);
        var continueUrl = new Uri(
            priorDocument.RootElement.GetProperty("continue_url").GetString()!,
            UriKind.Absolute);
        var code = Microsoft.AspNetCore.WebUtilities.QueryHelpers
            .ParseQuery(continueUrl.Query)["code"].ToString();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/session-exchange");
        request.Headers.Host = continueUrl.Host;
        request.Content = JsonContent.Create(new { code });
        return await _client.SendAsync(request);
    }

}

/// <summary>
/// Full-stack proof of the credential-first base-domain login flow through real HTTP requests,
/// real middleware (HostTenantResolutionMiddleware, AuthRateLimitingMiddleware), and a real
/// PostgreSQL database (including the auth_lookup_base_login_candidates function and RLS).
/// Requires Docker.
/// </summary>
[Collection(WebApplicationFactoryCollection.Name)]
public sealed class BaseDomainLoginIntegrationTests : IClassFixture<BaseDomainLoginIntegrationTestsFixture>
{
    private readonly BaseDomainLoginIntegrationTestsFixture _fixture;

    public BaseDomainLoginIntegrationTests(BaseDomainLoginIntegrationTestsFixture fixture)
    {
        _fixture = fixture;
        _fixture.ResetInMemoryRateLimits();
    }

    [Fact]
    public async Task Migrations_ApplyCleanly_AndLeaveNoPendingMigrations()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var pending = await db.Database.GetPendingMigrationsAsync();

        pending.Should().BeEmpty();
    }

    [Fact]
    public async Task WrongPassword_ReturnsGeneric401()
    {
        var user = await _fixture.SeedActiveUserAsync("wrong-pw-tenant", "wrongpw@test.onevo.dev", "CorrectPass1!");

        var response = await _fixture.PostLoginAsync(user.Email, "IncorrectPass1!");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ExactOneMatch_LogsIn_ReturnsLegalAcceptanceRequired_ThenAcceptingReturnsTenantSessionExchange_ThenExchangeIssuesSessionAndCsrfCookies()
    {
        var user = await _fixture.SeedActiveUserAsync("one-match-tenant", "onematch@test.onevo.dev", "CorrectPass1!");

        var response = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");

        // Bootstrap dev tenants seed a required, published terms/privacy_notice version, so a
        // brand-new user without acceptance records must see legal_acceptance_required, not an
        // immediate session - proving legal blocking is now wired into the base-domain path.
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("\"legal_acceptance_required\":true");
        body.Should().Contain("\"continue_url\":\"https://localhost/api/v1/legal/acceptances/complete-login\"");
        body.Should().NotContain("\"tenant_id\"");
        body.Should().NotContain("\"user_id\"");

        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(response);

        // Every gate cleared, but this response is still on the base host: it must hand off to the
        // tenant host via a one-time exchange code instead of setting crownus_session/crownus_csrf here.
        legalCompleted.StatusCode.Should().Be(
            HttpStatusCode.Accepted,
            await legalCompleted.Content.ReadAsStringAsync());
        var legalCompletedBody = await legalCompleted.Content.ReadAsStringAsync();
        legalCompletedBody.Should().Contain("\"redirect_required\":true");
        legalCompletedBody.Should().Contain("\"authenticated\":false");
        _fixture.AssertNoTenantSessionCookies(legalCompleted);

        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync());
        var setCookies = exchanged.Headers.TryGetValues("Set-Cookie", out var cookieValues)
            ? cookieValues.ToList()
            : new List<string>();
        setCookies.Should().Contain(c => c.StartsWith("crownus_session=", StringComparison.Ordinal));
        setCookies.Should().Contain(c => c.StartsWith("crownus_csrf=", StringComparison.Ordinal));
        setCookies.Should().Contain(c =>
            c.StartsWith("crownus_last_tenant=one-match-tenant", StringComparison.Ordinal) &&
            c.Contains("domain=.localhost", StringComparison.OrdinalIgnoreCase));
        var exchangedBody = await exchanged.Content.ReadAsStringAsync();
        exchangedBody.Should().Contain("\"authenticated\":true");
        exchangedBody.Should().NotContain("\"tenant_id\"");
        exchangedBody.Should().NotContain("\"user_id\"");
    }

    [Fact]
    public async Task ExactOneMatch_LogsIn_ThenLogout_ClearsLastTenantHintCookie()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "logout-hint-tenant", "logouthint@test.onevo.dev", "CorrectPass1!");

        var response = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(response);
        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync());
        var exchangeCookies = exchanged.Headers.TryGetValues("Set-Cookie", out var exchangeCookieValues)
            ? exchangeCookieValues.ToList()
            : new List<string>();
        exchangeCookies.Should().Contain(c =>
            c.StartsWith("crownus_last_tenant=logout-hint-tenant", StringComparison.Ordinal) &&
            c.Contains("domain=.localhost", StringComparison.OrdinalIgnoreCase));

        var sessionCookie = _fixture.ExtractCookieValue(exchanged, "crownus_session");
        var csrfCookie = _fixture.ExtractCookieValue(exchanged, "crownus_csrf");

        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        logoutRequest.Headers.Host = "logout-hint-tenant.localhost";
        logoutRequest.Headers.Add("Cookie", $"crownus_session={sessionCookie}; crownus_csrf={csrfCookie}");
        logoutRequest.Headers.Add("X-CSRF-Token", csrfCookie);
        var logout = await _fixture.Client.SendAsync(logoutRequest);

        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var logoutCookies = logout.Headers.TryGetValues("Set-Cookie", out var logoutCookieValues)
            ? logoutCookieValues.ToList()
            : new List<string>();
        logoutCookies.Should().Contain(c =>
            c.StartsWith("crownus_last_tenant=", StringComparison.Ordinal) &&
            c.Contains("domain=.localhost", StringComparison.OrdinalIgnoreCase));
        _fixture.ExtractCookieValue(logout, "crownus_last_tenant").Should().BeEmpty();
    }

    [Fact]
    public async Task LegalAcceptanceRace_AllowsOneWinner_AndInsertsOneRecordPerDocument()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "legal-race-tenant",
            "legal-race@test.onevo.dev",
            "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");

        var race = Enumerable.Range(0, 8)
            .Select(_ => _fixture.CompleteLegalAcceptanceAsync(login))
            .ToArray();
        var responses = await Task.WhenAll(race);

        // The winner now receives 202 + redirect_required (tenant session exchange), not an
        // immediate 200 session - the base host never signs in directly.
        responses.Count(r => r.StatusCode == HttpStatusCode.Accepted).Should().Be(
            1,
            string.Join(
                Environment.NewLine,
                await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()))));
        responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized).Should().Be(7);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var records = await db.LegalAcceptanceRecords
            .Where(r => r.TenantId == user.TenantId && r.UserId == user.UserId)
            .ToListAsync();
        records.Should().HaveCount(2);
        records.Select(r => r.DocumentType).Should().BeEquivalentTo("terms", "privacy_notice");
    }

    [Fact]
    public async Task BasePasswordLogin_MfaThenLegal_ThenTenantSessionExchangeCompletes()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "mfa-continue-tenant",
            "mfa-continue@test.onevo.dev",
            "CorrectPass1!");
        await _fixture.SeedVerifiedMfaAsync(user.TenantId, user.UserId);

        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        login.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var loginBody = await login.Content.ReadAsStringAsync();
        using var loginDocument = JsonDocument.Parse(loginBody);
        var mfaContinue = new Uri(
            loginDocument.RootElement.GetProperty("continue_url").GetString()!,
            UriKind.Absolute);
        // MFA/legal challenges stay on the base host throughout - only the final, fully-authenticated
        // outcome hands off to a different (tenant) host.
        mfaContinue.Host.Should().Be("localhost");
        loginBody.Should().NotContain("\"tenant_id\"");
        loginBody.Should().NotContain("\"user_id\"");

        var mfaCookie = _fixture.ExtractCookieValue(login, "crownus_mfa");
        using var verifyRequest = new HttpRequestMessage(HttpMethod.Post, mfaContinue.PathAndQuery);
        verifyRequest.Headers.Host = mfaContinue.Host;
        verifyRequest.Headers.Add("Cookie", $"crownus_mfa={mfaCookie}");
        verifyRequest.Content = JsonContent.Create(new { code = "123456" });
        var verified = await _fixture.Client.SendAsync(verifyRequest);

        verified.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await verified.Content.ReadAsStringAsync())
            .Should()
            .Contain("\"legal_acceptance_required\":true");

        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(verified);
        legalCompleted.StatusCode.Should().Be(
            HttpStatusCode.Accepted,
            await legalCompleted.Content.ReadAsStringAsync());
        var legalCompletedBody = await legalCompleted.Content.ReadAsStringAsync();
        legalCompletedBody.Should().Contain("\"redirect_required\":true");
        legalCompletedBody.Should().NotContain("\"tenant_id\"");
        legalCompletedBody.Should().NotContain("\"user_id\"");
        _fixture.AssertNoTenantSessionCookies(legalCompleted);

        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync());
        var setCookies = exchanged.Headers.TryGetValues("Set-Cookie", out var cookieValues)
            ? cookieValues.ToList()
            : new List<string>();
        setCookies.Should().Contain(c => c.StartsWith("crownus_session=", StringComparison.Ordinal));
        setCookies.Should().Contain(c => c.StartsWith("crownus_csrf=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BaseGoogleLogin_MfaThenLegal_ThenTenantSessionExchangeCompletes()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "google-mfa-tenant",
            "google-mfa@test.onevo.dev",
            "UnusedPassword1!");
        await _fixture.SeedVerifiedMfaAsync(user.TenantId, user.UserId);

        using var googleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login/google");
        googleRequest.Headers.Host = "localhost";
        googleRequest.Content = JsonContent.Create(new { google_id_token = user.Email });
        var login = await _fixture.Client.SendAsync(googleRequest);

        login.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var loginBody = await login.Content.ReadAsStringAsync();
        using var loginDocument = JsonDocument.Parse(loginBody);
        var mfaContinue = new Uri(
            loginDocument.RootElement.GetProperty("continue_url").GetString()!,
            UriKind.Absolute);
        mfaContinue.Host.Should().Be("localhost");
        loginBody.Should().NotContain("\"tenant_id\"");
        loginBody.Should().NotContain("\"user_id\"");

        var mfaCookie = _fixture.ExtractCookieValue(login, "crownus_mfa");
        using var verifyRequest = new HttpRequestMessage(HttpMethod.Post, mfaContinue.PathAndQuery);
        verifyRequest.Headers.Host = mfaContinue.Host;
        verifyRequest.Headers.Add("Cookie", $"crownus_mfa={mfaCookie}");
        verifyRequest.Content = JsonContent.Create(new { code = "123456" });
        var verified = await _fixture.Client.SendAsync(verifyRequest);

        verified.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(verified);
        legalCompleted.StatusCode.Should().Be(
            HttpStatusCode.Accepted,
            await legalCompleted.Content.ReadAsStringAsync());
        _fixture.AssertNoTenantSessionCookies(legalCompleted);

        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);
        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync());
        var setCookies = exchanged.Headers.TryGetValues("Set-Cookie", out var cookieValues)
            ? cookieValues.ToList()
            : new List<string>();
        setCookies.Should().Contain(c => c.StartsWith("crownus_session=", StringComparison.Ordinal));

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.LegalLoginChallenges
            .Where(c => c.TenantId == user.TenantId && c.UserId == user.UserId)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => c.Origin)
            .FirstAsync())
            .Should()
            .Be("google_sso");
    }

    [Fact]
    public async Task TenantHostPasswordLogin_IsRejected_AndCreatesNoSession()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "tenant-reject-host",
            "tenant-reject-host@test.onevo.dev",
            "CorrectPass1!");

        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login");
        loginRequest.Headers.Host = "tenant-reject-host.localhost";
        loginRequest.Content = JsonContent.Create(new
        {
            email = user.Email,
            password = "CorrectPass1!"
        });
        var response = await _fixture.Client.SendAsync(loginRequest);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("Tenant-host password login is not supported.");
        body.Should().NotContain("main login page");

        response.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse(
            "a rejected tenant-host password login must not set crownus_session, crownus_csrf, or crownus_mfa");

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var hasSession = await db.Sessions.AnyAsync(s => s.UserId == user.UserId);
        hasSession.Should().BeFalse("no session row may be created by a rejected tenant-host password login");
    }

    [Fact]
    public async Task MultipleMatches_Returns202_WithSafeWorkspaceListOnly()
    {
        const string sharedEmail = "multimatch@test.onevo.dev";
        const string sharedPassword = "SharedPass1!";
        var tenantA = await _fixture.SeedActiveUserAsync("multi-a", sharedEmail, sharedPassword);
        var tenantB = await _fixture.SeedActiveUserAsync("multi-b", sharedEmail, sharedPassword);

        var response = await _fixture.PostLoginAsync(sharedEmail, sharedPassword);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("\"requires_workspace_selection\":true");
        body.Should().Contain("multi-a");
        body.Should().Contain("multi-b");
        body.Should().NotContain(tenantA.TenantId.ToString());
        body.Should().NotContain(tenantB.TenantId.ToString());
        body.Should().NotContain(tenantA.UserId.ToString());
        body.Should().NotContain("password_hash");
    }

    [Fact]
    public async Task WorkspaceSelection_CompletesLogin_ThenTenantSessionExchangeSetsSessionCookie()
    {
        const string sharedEmail = "selectcompletes@test.onevo.dev";
        const string sharedPassword = "SharedPass1!";
        var tenantA = await _fixture.SeedActiveUserAsync("select-a", sharedEmail, sharedPassword);
        await _fixture.SeedActiveUserAsync("select-b", sharedEmail, sharedPassword);

        var loginResponse = await _fixture.PostLoginAsync(sharedEmail, sharedPassword);
        var loginChallenge = await _fixture.ExtractLoginChallengeAsync(loginResponse);

        var selectionResponse = await _fixture.PostSelectWorkspaceAsync(loginChallenge, "select-a");

        selectionResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var selectionBody = await selectionResponse.Content.ReadAsStringAsync();
        selectionBody.Should().Contain("\"legal_acceptance_required\":true");

        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(selectionResponse);

        legalCompleted.StatusCode.Should().Be(
            HttpStatusCode.Accepted,
            await legalCompleted.Content.ReadAsStringAsync());
        _fixture.AssertNoTenantSessionCookies(legalCompleted);

        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync());
        var setCookies = exchanged.Headers.TryGetValues("Set-Cookie", out var cookieValues)
            ? cookieValues.ToList()
            : new List<string>();
        setCookies.Should().Contain(c => c.StartsWith("crownus_session=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WorkspaceSelectionRace_AllowsExactlyOneSessionWinner()
    {
        const string sharedEmail = "racewinner@test.onevo.dev";
        const string sharedPassword = "SharedPass1!";
        await _fixture.SeedActiveUserAsync("race-a", sharedEmail, sharedPassword);
        await _fixture.SeedActiveUserAsync("race-b", sharedEmail, sharedPassword);

        var loginResponse = await _fixture.PostLoginAsync(sharedEmail, sharedPassword);
        var loginChallenge = await _fixture.ExtractLoginChallengeAsync(loginResponse);

        var raceTasks = Enumerable.Range(0, 8)
            .Select(_ => _fixture.PostSelectWorkspaceAsync(loginChallenge, "race-a"))
            .ToArray();
        var responses = await Task.WhenAll(raceTasks);

        // A brand-new user hits legal_acceptance_required (202), not an immediate session (200),
        // so "won the race to consume the challenge" is now Accepted, not OK.
        var winners = responses.Count(r => r.StatusCode == HttpStatusCode.Accepted);
        winners.Should().Be(1, "concurrent valid selections against the same challenge must allow exactly one winner");
    }

    [Fact]
    public async Task NineEligibleCandidates_ReturnsGeneric401_NotWorkspaceSelection()
    {
        const string sharedEmail = "overflow@test.onevo.dev";
        const string sharedPassword = "SharedPass1!";
        for (var i = 0; i < 9; i++)
        {
            await _fixture.SeedActiveUserAsync($"overflow-{i}", sharedEmail, sharedPassword);
        }

        var response = await _fixture.PostLoginAsync(sharedEmail, sharedPassword);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain("requires_workspace_selection");
    }

    [Fact]
    public async Task MixedCaseEmail_LogsInWithLowercaseCredential()
    {
        await _fixture.SeedActiveUserAsync("mixed-case-tenant", "Owner@Acme.Test", "CorrectPass1!");

        var response = await _fixture.PostLoginAsync("owner@acme.test", "CorrectPass1!");

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task MixedCaseEmail_LogsInWithUppercaseCredential()
    {
        await _fixture.SeedActiveUserAsync("mixed-case-tenant-2", "Owner@Acme.Test", "CorrectPass1!");

        var response = await _fixture.PostLoginAsync("OWNER@ACME.TEST", "CorrectPass1!");

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DuplicateNormalizedEmail_SameTenant_IsRejectedByUniqueIndex()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "dup-email-tenant",
            Slug = "dup-email-tenant",
            CompanySizeRange = "1-10",
            Status = TenantStatus.Active
        };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        db.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Email = "Owner@Acme.Test",
            PasswordHash = "irrelevant-hash",
            FirstName = "First",
            LastName = "Owner",
            IsActive = true
        });
        await db.SaveChangesAsync();

        db.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Email = "owner@acme.test",
            PasswordHash = "irrelevant-hash-2",
            FirstName = "Second",
            LastName = "Owner",
            IsActive = true
        });

        var act = async () => await db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>(
            "ix_users_tenant_id_normalized_email must reject a second user whose normalized email collides within the same tenant")
            .Where(e => ((SqlException)e.InnerException!).Number == 2601 || ((SqlException)e.InnerException!).Number == 2627);
    }

    [Fact]
    public async Task SameNormalizedEmail_DifferentTenants_IsAllowed()
    {
        var tenantA = await _fixture.SeedActiveUserAsync("cross-tenant-a", "Shared@Acme.Test", "CorrectPass1!");
        var tenantB = await _fixture.SeedActiveUserAsync("cross-tenant-b", "shared@acme.test", "CorrectPass1!");

        tenantA.TenantId.Should().NotBe(tenantB.TenantId);
    }

    [Fact]
    public async Task Cleanup_DeletesOldExpiredAndConsumedRows_ButKeepsRecentOnes()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        var oldExpired = new LoginWorkspaceSelectionChallenge
        {
            Id = Guid.NewGuid(),
            ChallengeHash = new string('a', 64),
            NormalizedEmail = "old-expired@test.onevo.dev",
            CandidateWorkspacesJson = "[]",
            Purpose = "workspace_selection",
            ExpiresAt = clock.UtcNow.AddHours(-30),
            CreatedAt = clock.UtcNow.AddHours(-31)
        };
        var oldConsumed = new LoginWorkspaceSelectionChallenge
        {
            Id = Guid.NewGuid(),
            ChallengeHash = new string('b', 64),
            NormalizedEmail = "old-consumed@test.onevo.dev",
            CandidateWorkspacesJson = "[]",
            Purpose = "workspace_selection",
            ExpiresAt = clock.UtcNow.AddHours(-40),
            ConsumedAt = clock.UtcNow.AddHours(-25),
            CreatedAt = clock.UtcNow.AddHours(-41)
        };
        var recentExpired = new LoginWorkspaceSelectionChallenge
        {
            Id = Guid.NewGuid(),
            ChallengeHash = new string('c', 64),
            NormalizedEmail = "recent-expired@test.onevo.dev",
            CandidateWorkspacesJson = "[]",
            Purpose = "workspace_selection",
            ExpiresAt = clock.UtcNow.AddMinutes(-10),
            CreatedAt = clock.UtcNow.AddMinutes(-20)
        };
        db.LoginWorkspaceSelectionChallenges.AddRange(oldExpired, oldConsumed, recentExpired);
        await db.SaveChangesAsync();

        var runner = scope.ServiceProvider.GetRequiredService<ILoginWorkspaceSelectionChallengeCleanupRunner>();
        var deletedCount = await runner.RunOnceAsync();

        deletedCount.Should().Be(2);

        using var verifyScope = _fixture.Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var remainingIds = await verifyDb.LoginWorkspaceSelectionChallenges.Select(c => c.Id).ToListAsync();
        remainingIds.Should().NotContain(oldExpired.Id);
        remainingIds.Should().NotContain(oldConsumed.Id);
        remainingIds.Should().Contain(recentExpired.Id);
    }


    [Fact]
    public async Task LegalAcceptance_CsrfTokenInBody_IsIgnored_HeaderIsTheOnlySource()
    {
        // Proves there is no fallback to a body-supplied csrf_token: the correct token is placed
        // only in the JSON body (never in X-CSRF-Token), so this must be rejected exactly like a
        // request with no CSRF token at all.
        var user = await _fixture.SeedActiveUserAsync(
            "legal-body-fallback-tenant", "legalbodyfallback@test.onevo.dev", "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalPending = _fixture.ExtractCookieValue(login, "crownus_legal_pending");
        var legalCsrf = _fixture.ExtractCookieValue(login, "crownus_legal_csrf");
        var priorBody = await login.Content.ReadAsStringAsync();
        using var priorDocument = JsonDocument.Parse(priorBody);
        var continueUrl = new Uri(
            priorDocument.RootElement.GetProperty("continue_url").GetString()!,
            UriKind.Absolute);

        using var request = new HttpRequestMessage(HttpMethod.Post, continueUrl.PathAndQuery);
        request.Headers.Host = continueUrl.Host;
        request.Headers.Add("Cookie", $"crownus_legal_pending={legalPending}; crownus_legal_csrf={legalCsrf}");
        // Deliberately no X-CSRF-Token header - the (correct) token is only in the body, where the
        // deserializer for AcceptPendingLegalDocumentsRequest has no property to bind it to.
        request.Content = JsonContent.Create(new
        {
            csrf_token = legalCsrf,
            acceptances = new[]
            {
                new { document_type = "terms", version = "1.0", decision = "accepted" },
                new { document_type = "privacy_notice", version = "1.0", decision = "acknowledged" }
            }
        });

        var response = await _fixture.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task LegalAcceptance_SuccessResponse_NeverLeaksPendingChallengeOrCsrfValue()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "legal-no-leak-tenant", "legalnoleak@test.onevo.dev", "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalPending = _fixture.ExtractCookieValue(login, "crownus_legal_pending");
        var legalCsrf = _fixture.ExtractCookieValue(login, "crownus_legal_csrf");

        var completed = await _fixture.CompleteLegalAcceptanceAsync(login);

        completed.StatusCode.Should().Be(
            HttpStatusCode.Accepted, await completed.Content.ReadAsStringAsync());
        var completedBody = await completed.Content.ReadAsStringAsync();
        completedBody.Should().NotContain(legalPending);
        completedBody.Should().NotContain(legalCsrf);
        completedBody.Should().NotContain("crownus_legal_pending");
    }

    [Fact]
    public async Task LegalAcceptance_MissingCsrfHeader_IsRejected()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "legal-missing-csrf-tenant", "legalmissingcsrf@test.onevo.dev", "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalPending = _fixture.ExtractCookieValue(login, "crownus_legal_pending");
        var legalCsrf = _fixture.ExtractCookieValue(login, "crownus_legal_csrf");
        var priorBody = await login.Content.ReadAsStringAsync();
        using var priorDocument = JsonDocument.Parse(priorBody);
        var continueUrl = new Uri(
            priorDocument.RootElement.GetProperty("continue_url").GetString()!,
            UriKind.Absolute);

        using var request = new HttpRequestMessage(HttpMethod.Post, continueUrl.PathAndQuery);
        request.Headers.Host = continueUrl.Host;
        request.Headers.Add("Cookie", $"crownus_legal_pending={legalPending}; crownus_legal_csrf={legalCsrf}");
        request.Content = JsonContent.Create(new
        {
            acceptances = new[]
            {
                new { document_type = "terms", version = "1.0", decision = "accepted" },
                new { document_type = "privacy_notice", version = "1.0", decision = "acknowledged" }
            }
        });

        var response = await _fixture.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task LegalAcceptance_ValidCsrfHeader_Succeeds()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "legal-valid-csrf-tenant", "legalvalidcsrf@test.onevo.dev", "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");

        var completed = await _fixture.CompleteLegalAcceptanceAsync(login);

        completed.StatusCode.Should().Be(
            HttpStatusCode.Accepted, await completed.Content.ReadAsStringAsync());
    }


    [Fact]
    public async Task TenantSessionExchange_BaseLoginSingleTenant_FullFlow()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "exchange-single-tenant", "exchange-single@test.onevo.dev", "CorrectPass1!");

        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(login);

        legalCompleted.StatusCode.Should().Be(HttpStatusCode.Accepted);
        _fixture.AssertNoTenantSessionCookies(legalCompleted);
        var legalCompletedBody = await legalCompleted.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(legalCompletedBody);
        var continueUrl = new Uri(document.RootElement.GetProperty("continue_url").GetString()!, UriKind.Absolute);
        continueUrl.Host.Should().Be("exchange-single-tenant.localhost");

        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        exchanged.StatusCode.Should().Be(HttpStatusCode.OK, await exchanged.Content.ReadAsStringAsync());
        var setCookies = exchanged.Headers.TryGetValues("Set-Cookie", out var cookieValues)
            ? cookieValues.ToList()
            : new List<string>();
        setCookies.Should().Contain(c => c.StartsWith("crownus_session=", StringComparison.Ordinal));
        setCookies.Should().Contain(c => c.StartsWith("crownus_csrf=", StringComparison.Ordinal));
        var sessionCookie = _fixture.ExtractCookieValue(exchanged, "crownus_session");

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        meRequest.Headers.Host = continueUrl.Host;
        meRequest.Headers.Add("Cookie", $"crownus_session={sessionCookie}");
        var me = await _fixture.Client.SendAsync(meRequest);

        me.StatusCode.Should().Be(HttpStatusCode.OK, await me.Content.ReadAsStringAsync());
        var meBody = await me.Content.ReadAsStringAsync();
        meBody.Should().Contain("\"slug\":\"exchange-single-tenant\"");
    }

    [Fact]
    public async Task TenantSessionExchange_MultiWorkspace_ExchangeOnWrongTenantFails_CorrectTenantSucceeds()
    {
        const string sharedEmail = "exchange-multi@test.onevo.dev";
        const string sharedPassword = "SharedPass1!";
        await _fixture.SeedActiveUserAsync("exchange-multi-a", sharedEmail, sharedPassword);
        await _fixture.SeedActiveUserAsync("exchange-multi-b", sharedEmail, sharedPassword);

        var loginResponse = await _fixture.PostLoginAsync(sharedEmail, sharedPassword);
        var loginChallenge = await _fixture.ExtractLoginChallengeAsync(loginResponse);
        var selectionResponse = await _fixture.PostSelectWorkspaceAsync(loginChallenge, "exchange-multi-a");
        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(selectionResponse);
        legalCompleted.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var legalCompletedBody = await legalCompleted.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(legalCompletedBody);
        var continueUrl = new Uri(document.RootElement.GetProperty("continue_url").GetString()!, UriKind.Absolute);
        var code = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(continueUrl.Query)["code"].ToString();

        using var wrongTenantRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/session-exchange");
        wrongTenantRequest.Headers.Host = "exchange-multi-b.localhost";
        wrongTenantRequest.Content = JsonContent.Create(new { code });
        var wrongTenantResponse = await _fixture.Client.SendAsync(wrongTenantRequest);

        wrongTenantResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        wrongTenantResponse.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();

        var correctTenantResponse = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        correctTenantResponse.StatusCode.Should().Be(
            HttpStatusCode.OK, await correctTenantResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TenantSessionExchange_CalledOnBaseHost_Returns400()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/session-exchange");
        request.Headers.Host = "localhost";
        request.Content = JsonContent.Create(new { code = "irrelevant" });

        var response = await _fixture.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TenantSessionExchange_CodeIsSingleUse()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "exchange-reuse-tenant", "exchange-reuse@test.onevo.dev", "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(login);

        var first = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);
        var second = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);

        first.StatusCode.Should().Be(HttpStatusCode.OK, await first.Content.ReadAsStringAsync());
        second.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        second.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();
    }

    [Fact]
    public async Task TenantSessionExchange_RawCodeIsNeverPersisted_AndResponseLeaksNoIdsOrSecrets()
    {
        var user = await _fixture.SeedActiveUserAsync(
            "exchange-security-tenant", "exchange-security@test.onevo.dev", "CorrectPass1!");
        var login = await _fixture.PostLoginAsync(user.Email, "CorrectPass1!");
        var legalCompleted = await _fixture.CompleteLegalAcceptanceAsync(login);

        var legalCompletedBody = await legalCompleted.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(legalCompletedBody);
        var continueUrl = new Uri(document.RootElement.GetProperty("continue_url").GetString()!, UriKind.Absolute);
        var rawCode = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(continueUrl.Query)["code"].ToString();

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var storedHashes = await db.TenantSessionExchangeChallenges
            .Where(c => c.TenantId == user.TenantId && c.UserId == user.UserId)
            .Select(c => c.CodeHash)
            .ToListAsync();
        storedHashes.Should().NotContain(rawCode, "only the SHA-256 hash of the code may ever be persisted");
        storedHashes.Should().NotBeEmpty();

        var exchanged = await _fixture.CompleteTenantSessionExchangeAsync(legalCompleted);
        var exchangedBody = await exchanged.Content.ReadAsStringAsync();

        exchangedBody.Should().NotContain(user.TenantId.ToString());
        exchangedBody.Should().NotContain(user.UserId.ToString());
        exchangedBody.Should().NotContain("password_hash");
        exchangedBody.Should().NotContain("access_token");
        exchangedBody.Should().NotContain("refresh_token");
        exchangedBody.Should().NotContain("\"jwt\"");
    }

    /// <summary>SEC-06. The rate limit counters are cleared between attempts, as after a restart.</summary>
    [Fact]
    public async Task FiveWrongPasswords_LockTheAccount_UntilTheLockExpires()
    {
        const string password = "CorrectPassword1!";
        var (_, userId, email) = await _fixture.SeedActiveUserAsync("sec06-lockout", "sec06-lockout@test.onevo.dev", password);

        for (var i = 0; i < 5; i++)
        {
            _fixture.ResetInMemoryRateLimits();
            (await _fixture.PostLoginAsync(email, "WrongPassword1!")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        _fixture.ResetInMemoryRateLimits();
        (await _fixture.PostLoginAsync(email, password)).StatusCode.Should().Be(
            HttpStatusCode.Unauthorized, "a locked account must not confirm the right password");

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Users.IgnoreQueryFilters().Where(u => u.Id == userId).ExecuteUpdateAsync(
                setters => setters.SetProperty(u => u.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        _fixture.ResetInMemoryRateLimits();
        (await _fixture.PostLoginAsync(email, password)).StatusCode.Should().Be(
            HttpStatusCode.Accepted, "the password is accepted again and the legal step follows");
    }
}
