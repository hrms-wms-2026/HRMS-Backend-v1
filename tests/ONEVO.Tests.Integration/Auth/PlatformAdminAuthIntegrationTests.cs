using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Helpers;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Tests.Integration.Support;
using ONEVO.Tests.Integration.Tenancy;
using Xunit;

namespace ONEVO.Tests.Integration.Auth;

/// <summary>
/// End-to-end proof of the canonical Developer Platform admin auth flow:
/// database-backed platform user, cookie session in platform_user_sessions,
/// session-bound CSRF, database-resolved permissions on /admin/v1/tenants,
/// and platform_auth_events on success/failure/logout.
/// </summary>
[Collection(WebApplicationFactoryCollection.Name)]
public class PlatformAdminAuthIntegrationTests : IAsyncLifetime
{
    private const string AdminEmail = "test_admin@onevo.dev";
    private const string AdminPassword = "test_password_123";


    private IntegrationTestEnvironmentScope _environmentScope = null!;
    private AdminTestFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var connectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        _environmentScope = new IntegrationTestEnvironmentScope(connectionString);
        _factory = new AdminTestFactory(connectionString);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false
        });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        await _environmentScope.DisposeAsync();
    }

    private ApplicationDbContext GetDb(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

    /// <summary>Full sign-in including mandatory MFA enrollment (F-02), as the admin console does it.</summary>
    private async Task<(string SessionCookie, string CsrfToken)> LoginAsync()
    {
        var session = await PlatformAdminTestSignIn.SignInAsync(_client, AdminEmail, AdminPassword);
        return (session.SessionCookie, session.CsrfToken);
    }

    /// <summary>Password step only: for a not-yet-enrolled admin this is an enrollment-only session.</summary>
    private async Task<(string SessionCookie, string CsrfToken, HttpResponseMessage Response)> PasswordOnlyLoginAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/admin/v1/auth/login", new { email = AdminEmail, password = AdminPassword });
        response.EnsureSuccessStatusCode();

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        var session = cookies.First(c => c.StartsWith("admin_session=")).Split(';')[0];
        var csrf = cookies.First(c => c.StartsWith("admin_csrf=")).Split(';')[0].Split('=', 2)[1];
        return (session, csrf, response);
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string path, string sessionCookie, string? csrf = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", sessionCookie);
        if (csrf is not null)
            request.Headers.Add("X-CSRF-Token", csrf);
        return request;
    }

    [Fact]
    public async Task Login_Succeeds_CreatesPlatformUserSession_NoTokensInBody_WritesAuthEvent()
    {
        var response = await _client.PostAsJsonAsync(
            "/admin/v1/auth/login", new { email = AdminEmail, password = AdminPassword });

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        // Cookie session, not tokens: response body must not contain JWT/token fields.
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContainEquivalentOf("accessToken");
        body.Should().NotContainEquivalentOf("access_token");
        body.Should().NotContainEquivalentOf("refresh_token");
        body.Should().NotContainEquivalentOf("refreshToken");
        body.Should().NotContainEquivalentOf("bearer");
        body.Should().NotContainEquivalentOf("jwt");

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        var sessionCookie = cookies.First(c => c.StartsWith("admin_session=")).Split(';')[0];
        var rawCookieValue = sessionCookie.Split('=', 2)[1];

        using var scope = _factory.Services.CreateScope();
        var db = GetDb(scope);

        var session = await db.PlatformUserSessions.SingleAsync();
        session.RevokedAt.Should().BeNull();
        session.TokenHash.Should().MatchRegex("^[0-9a-f]{64}$");
        // The stored value must be a hash, never the browser cookie payload.
        rawCookieValue.Should().NotContain(session.TokenHash);
        session.CsrfTokenHash.Should().NotBeNullOrEmpty();

        var user = await db.PlatformUsers.SingleAsync(u => u.Email == AdminEmail);
        session.AccountId.Should().Be(user.Id);
        user.LastLoginAt.Should().NotBeNull();

        var successEvent = await db.PlatformAuthEvents
            .SingleAsync(e => e.EventType == "login_succeeded");
        successEvent.UserId.Should().Be(user.Id);
        (successEvent.MetadataJson ?? "").Should().NotContain(AdminPassword);
    }

    // ---- F-02: mandatory MFA for platform admins -------------------------------------------

    [Fact]
    public async Task NotEnrolledAdmin_PasswordLogin_ReportsEnrollmentRequired_OnLoginAndMe()
    {
        var (sessionCookie, _, response) = await PasswordOnlyLoginAsync();

        var loginBody = await response.Content.ReadFromJsonAsync<JsonElement>();
        loginBody.GetProperty("mfa_enrollment_required").GetBoolean().Should().BeTrue();
        loginBody.GetProperty("mfa_required").GetBoolean().Should().BeFalse();

        var me = await _client.SendAsync(BuildRequest(HttpMethod.Get, "/admin/v1/auth/me", sessionCookie));
        me.StatusCode.Should().Be(HttpStatusCode.OK);
        var meBody = await me.Content.ReadFromJsonAsync<JsonElement>();
        meBody.GetProperty("mfa_enrollment_required").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("GET", "/admin/v1/tenants")]
    [InlineData("GET", "/admin/v1/platform-access/users")]
    [InlineData("GET", "/admin/v1/platform-access/auth-events")]
    [InlineData("GET", "/admin/v1/audit-logs/sign-in-events")]
    [InlineData("POST", "/admin/v1/audit-logs/export")]
    [InlineData("GET", "/admin/v1/compliance/acceptances")]
    [InlineData("POST", "/admin/v1/compliance/monitoring-consents/export")]
    [InlineData("POST", "/admin/v1/tenants")]
    public async Task NotEnrolledAdmin_IsForbiddenFromAdminRoutes_WithEnrollmentReason(string method, string path)
    {
        var (sessionCookie, csrf, _) = await PasswordOnlyLoginAsync();

        var response = await _client.SendAsync(BuildRequest(new HttpMethod(method), path, sessionCookie, csrf));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("mfa_enrollment_required");
    }

    [Fact]
    public async Task NotEnrolledAdmin_CanReachOnlyEnrollmentMeAndLogout()
    {
        var (sessionCookie, csrf, _) = await PasswordOnlyLoginAsync();

        var enable = await _client.SendAsync(BuildRequest(HttpMethod.Post, "/admin/v1/auth/mfa/enable", sessionCookie, csrf));
        enable.StatusCode.Should().Be(HttpStatusCode.OK);

        var me = await _client.SendAsync(BuildRequest(HttpMethod.Get, "/admin/v1/auth/me", sessionCookie));
        me.StatusCode.Should().Be(HttpStatusCode.OK);

        var logout = await _client.SendAsync(BuildRequest(HttpMethod.Post, "/admin/v1/auth/logout", sessionCookie, csrf));
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterLogout = await _client.SendAsync(BuildRequest(HttpMethod.Get, "/admin/v1/auth/me", sessionCookie));
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ConfirmSetup_LiftsTheGate_OnTheSameSession_WithoutSigningInAgain()
    {
        var (sessionCookie, csrf, _) = await PasswordOnlyLoginAsync();
        var session = new AdminTestSession(sessionCookie, csrf);

        var blocked = await _client.SendAsync(BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie));
        blocked.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await PlatformAdminTestSignIn.CompleteEnrollmentAsync(_client, session, AdminEmail);

        var allowed = await _client.SendAsync(BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie));
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);

        var me = await _client.SendAsync(BuildRequest(HttpMethod.Get, "/admin/v1/auth/me", sessionCookie));
        var meBody = await me.Content.ReadFromJsonAsync<JsonElement>();
        meBody.GetProperty("mfa_enrollment_required").GetBoolean().Should().BeFalse();

        using var scope = _factory.Services.CreateScope();
        var user = await GetDb(scope).PlatformUsers.SingleAsync(u => u.Email == AdminEmail);
        user.MfaStatus.Should().Be(PlatformUser.MfaEnrolled);
    }

    [Fact]
    public async Task EnrolledAdmin_PasswordLogin_StillReturnsChallenge_NotASession()
    {
        await LoginAsync(); // enrolls the admin

        var response = await _client.PostAsJsonAsync(
            "/admin/v1/auth/login", new { email = AdminEmail, password = AdminPassword });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Headers.GetValues("Set-Cookie").Should().NotContain(c => c.StartsWith("admin_session="));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("mfa_required").GetBoolean().Should().BeTrue();
        body.GetProperty("mfa_enrollment_required").GetBoolean().Should().BeFalse();

        // The one login_succeeded is the enrollment sign-in above; this step is not a sign-in yet.
        using var scope = _factory.Services.CreateScope();
        var events = await GetDb(scope).PlatformAuthEvents.Select(e => e.EventType).ToListAsync();
        events.Count(e => e == "login_succeeded").Should().Be(1);
        events.Should().ContainSingle(e => e == "login_mfa_pending");
    }

    [Fact]
    public async Task EnrolledAdmin_WrongMfaCode_IsRejected_AndWritesMfaFailed()
    {
        await LoginAsync(); // enrolls the admin

        var login = await _client.PostAsJsonAsync(
            "/admin/v1/auth/login", new { email = AdminEmail, password = AdminPassword });
        var challenge = login.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("admin_mfa=")).Split(';')[0];

        var request = new HttpRequestMessage(HttpMethod.Post, "/admin/v1/auth/mfa/verify")
        {
            Content = JsonContent.Create(new { code = "000000" })
        };
        request.Headers.Add("Cookie", challenge);
        var verify = await _client.SendAsync(request);

        verify.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var scope = _factory.Services.CreateScope();
        var db = GetDb(scope);
        var user = await db.PlatformUsers.SingleAsync(u => u.Email == AdminEmail);
        (await db.PlatformAuthEvents.SingleAsync(e => e.EventType == "mfa_failed")).UserId.Should().Be(user.Id);
    }

    [Fact]
    public async Task ResetMfa_ByAnotherAdmin_ClearsEnrollment_RevokesTargetSessions_AndAudits()
    {
        var (adminCookie, adminCsrf) = await LoginAsync();

        // A second, enrolled admin who lost their authenticator, with a live session.
        var targetId = Guid.NewGuid();
        var targetSessionId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            db.PlatformUsers.Add(new PlatformUser
            {
                Id = targetId,
                Email = "lost-device@onevo.dev",
                FullName = "Lost Device",
                Status = PlatformUser.StatusActive,
                InviteStatus = PlatformUser.InviteAccepted,
                MfaStatus = PlatformUser.MfaEnrolled,
                MfaSecret = "encrypted-secret-placeholder"
            });
            db.PlatformUserSessions.Add(new PlatformUserSession
            {
                Id = targetSessionId,
                AccountId = targetId,
                TokenHash = new string('a', 64),
                CreatedAt = DateTimeOffset.UtcNow,
                LastActivityAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                CsrfTokenHash = "x"
            });
            await db.SaveChangesAsync();
        }

        var reset = await _client.SendAsync(BuildRequest(
            HttpMethod.Post, "/admin/v1/platform-access/users/" + targetId + "/mfa/reset", adminCookie, adminCsrf));
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            var target = await db.PlatformUsers.SingleAsync(u => u.Id == targetId);
            target.MfaStatus.Should().Be(PlatformUser.MfaNotEnrolled);
            target.MfaSecret.Should().BeNull();
            (await db.PlatformUserSessions.SingleAsync(s => s.Id == targetSessionId)).RevokedAt.Should().NotBeNull();
            var resetEvent = await db.PlatformAuthEvents.SingleAsync(e => e.EventType == PlatformAuthEvent.MfaReset);
            resetEvent.UserId.Should().Be(targetId);
            (resetEvent.MetadataJson ?? "").Should().NotContain("encrypted-secret-placeholder");
        }
    }

    [Fact]
    public async Task ResetMfa_OnOwnAccount_IsRefused()
    {
        var (adminCookie, adminCsrf) = await LoginAsync();
        Guid selfId;
        using (var scope = _factory.Services.CreateScope())
            selfId = (await GetDb(scope).PlatformUsers.SingleAsync(u => u.Email == AdminEmail)).Id;

        var reset = await _client.SendAsync(BuildRequest(
            HttpMethod.Post, "/admin/v1/platform-access/users/" + selfId + "/mfa/reset", adminCookie, adminCsrf));

        reset.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var check = _factory.Services.CreateScope();
        (await GetDb(check).PlatformUsers.SingleAsync(u => u.Id == selfId)).MfaStatus.Should().Be(PlatformUser.MfaEnrolled);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401_AndWritesFailureEventWithoutSecrets()
    {
        var response = await _client.PostAsJsonAsync(
            "/admin/v1/auth/login", new { email = AdminEmail, password = "wrong_password" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var db = GetDb(scope);
        var failureEvent = await db.PlatformAuthEvents
            .SingleAsync(e => e.EventType == "login_failed");
        (failureEvent.MetadataJson ?? "").Should().NotContain("wrong_password");
        (failureEvent.MetadataJson ?? "").Should().NotContain(AdminPassword);
    }

    [Fact]
    public async Task Login_InactivePlatformUser_IsRejected()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            var user = await db.PlatformUsers.SingleAsync(u => u.Email == AdminEmail);
            user.Status = PlatformUser.StatusInactive;
            await db.SaveChangesAsync();
        }

        var response = await _client.PostAsJsonAsync(
            "/admin/v1/auth/login", new { email = AdminEmail, password = AdminPassword });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TenantsEndpoint_RequiresDocumentedPermission_403WithoutRole_200WithRole()
    {
        var (sessionCookie, _) = await LoginAsync();

        // With the Super Admin role (all permissions) the endpoint succeeds.
        var allowed = await _client.SendAsync(
            BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie));
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);

        // Remove the user's role: permissions are resolved from the database on
        // every request, so the same session must now be denied with the 403 contract.
        Guid roleId, userId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            var assignment = await db.PlatformUserRoles.SingleAsync();
            (userId, roleId) = (assignment.UserId, assignment.RoleId);
            db.PlatformUserRoles.Remove(assignment);
            await db.SaveChangesAsync();
        }

        var denied = await _client.SendAsync(
            BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie));
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var deniedBody = await denied.Content.ReadAsStringAsync();
        deniedBody.Should().Contain("permission_denied");
        deniedBody.Should().Contain(PlatformPermissionCatalog.TenantsRead);

        // Restore the role: access returns without a new login.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            db.PlatformUserRoles.Add(new PlatformUserRole { UserId = userId, RoleId = roleId });
            await db.SaveChangesAsync();
        }

        var restored = await _client.SendAsync(
            BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie));
        restored.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MutatingAdminRequest_WithoutCsrfToken_IsRejected()
    {
        var (sessionCookie, csrf) = await LoginAsync();

        var withoutCsrf = await _client.SendAsync(BuildRequest(
            HttpMethod.Post, "/admin/v1/tenants", sessionCookie, csrf: null));
        withoutCsrf.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var wrongCsrf = await _client.SendAsync(BuildRequest(
            HttpMethod.Post, "/admin/v1/tenants", sessionCookie, csrf: "forged-token"));
        wrongCsrf.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Logout_RevokesSessionInPlatformUserSessions_AndWritesAuthEvent()
    {
        var (sessionCookie, csrf) = await LoginAsync();

        var logout = await _client.SendAsync(BuildRequest(
            HttpMethod.Post, "/admin/v1/auth/logout", sessionCookie, csrf));
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            var session = await db.PlatformUserSessions.SingleAsync();
            session.RevokedAt.Should().NotBeNull();

            var logoutEvent = await db.PlatformAuthEvents
                .SingleAsync(e => e.EventType == "logout_succeeded");
            logoutEvent.UserId.Should().Be(session.AccountId);
        }

        // The revoked session must no longer authenticate.
        var afterLogout = await _client.SendAsync(
            BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie));
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UnauthenticatedRequest_401Body_IncludesCorrelationId()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/admin/v1/tenants");
        request.Headers.Add("X-Correlation-Id", "test-correlation-401");

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("correlationId");
        body.Should().Contain("test-correlation-401");
    }

    [Fact]
    public async Task ForbiddenRequest_403Body_IncludesCorrelationId()
    {
        var (sessionCookie, _) = await LoginAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = GetDb(scope);
            var assignment = await db.PlatformUserRoles.SingleAsync();
            db.PlatformUserRoles.Remove(assignment);
            await db.SaveChangesAsync();
        }

        var request = BuildRequest(HttpMethod.Get, "/admin/v1/tenants", sessionCookie);
        request.Headers.Add("X-Correlation-Id", "test-correlation-403");

        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("correlationId");
        body.Should().Contain("test-correlation-403");
    }
}
