using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using ONEVO.Api.Auth;
using ONEVO.Api.Extensions;
using ONEVO.Application.Common.Models.Auth;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.ServiceInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using ONEVO.Infrastructure.Identity.Sessions;
using ONEVO.Tests.Unit.Fakes;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Auth;

/// <summary>
/// PA-12 / DEC-060 option A: a request marked with <see cref="BackgroundRequest.HeaderName"/> (the admin support bell
/// poll) is authenticated but never extends the admin session. Runs the real AdminScheme registration from
/// AddApiAuthentication and the real AdminDatabaseTicketStore on a TestServer; only the repositories are fakes.
/// </summary>
public sealed class AdminSessionBackgroundRequestTests : IAsyncLifetime
{
    private static readonly DateTimeOffset SignInAt = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private readonly TestTimeProvider _time = new(SignInAt);
    private readonly IPlatformUserSessionRepository _sessions = Substitute.For<IPlatformUserSessionRepository>();
    private readonly IPlatformPermissionResolver _resolver = Substitute.For<IPlatformPermissionResolver>();
    private readonly IUnitOfWork _uow = Substitute.For<IUnitOfWork>();
    private readonly Guid _adminId = Guid.NewGuid();

    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private PlatformUserSession? _session;
    private string _cookie = string.Empty;

    public async Task InitializeAsync()
    {
        _sessions.AddAsync(Arg.Do<PlatformUserSession>(s => _session = s), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _sessions.GetByTokenHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => _session is not null && _session.TokenHash == call.Arg<string>() ? _session : null);
        _resolver.ResolveActiveUserAsync(_adminId, Arg.Any<CancellationToken>())
            .Returns(new PlatformAccessProfile
            {
                UserId = _adminId,
                Email = "admin@example.test",
                Status = PlatformUser.StatusActive,
                MfaEnrolled = true,
                RoleNames = { "Platform Super Admin" },
            });

        var clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(_ => _time.GetUtcNow());

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.AddSingleton(clock);
        builder.Services.AddSingleton<ISessionTicketStoreCache>(DisabledTicketCache.Create(clock));
        builder.Services.AddScoped(_ => _sessions);
        builder.Services.AddScoped(_ => _resolver);
        builder.Services.AddScoped(_ => _uow);
        builder.Services.AddScoped(_ => Substitute.For<IPlatformAuthEventRepository>());
        builder.Services.AddApiAuthentication(builder.Environment, new ConfigurationBuilder().Build());
        builder.Services.PostConfigure<CookieAuthenticationOptions>("AdminScheme", options => options.TimeProvider = _time);
        builder.Services.AddAuthorization();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapPost("/signin", async context =>
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, _adminId.ToString())], "AdminScheme"));
            var properties = new AuthenticationProperties();
            properties.Items[AdminDatabaseTicketStore.CsrfTokenHashItemKey] = "csrf-hash";
            await context.SignInAsync("AdminScheme", principal, properties);
        });
        _app.MapGet("/admin/v1/ping", () => "ok")
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = "AdminScheme" });

        await _app.StartAsync();
        _client = _app.GetTestClient();

        var signIn = await _client.PostAsync("/signin", null);
        signIn.EnsureSuccessStatusCode();
        _cookie = signIn.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("admin_session=")).Split(';')[0];
        _uow.ClearReceivedCalls();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> PingAsync(bool background)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/admin/v1/ping");
        request.Headers.Add("Cookie", _cookie);
        if (background)
            request.Headers.Add(BackgroundRequest.HeaderName, "1");
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task BackgroundRequest_PastTheRefreshPoint_IsAuthenticated_ButDoesNotRenewTheSession()
    {
        // Past half the idle window, so the cookie handler would normally slide the session.
        _time.Advance(TimeSpan.FromMinutes(20));

        var response = await PingAsync(background: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SignInAt, _session!.LastActivityAt);
        Assert.Equal(SignInAt.Add(AdminSessionPolicy.IdleTimeout), _session.ExpiresAt);
        await _uow.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task NormalRequest_PastTheRefreshPoint_RenewsTheSession()
    {
        _time.Advance(TimeSpan.FromMinutes(20));

        var response = await PingAsync(background: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SignInAt.AddMinutes(20), _session!.LastActivityAt);
        Assert.Equal(SignInAt.AddMinutes(20).Add(AdminSessionPolicy.IdleTimeout), _session.ExpiresAt);
        await _uow.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OpenTabWithOnlyTheBellPolling_GetsUnauthorized_AfterThirtyMinutesIdle()
    {
        // The bell polls every 60 seconds and nobody touches the tab.
        for (var minute = 1; minute < 30; minute++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(HttpStatusCode.OK, (await PingAsync(background: true)).StatusCode);
        }

        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await PingAsync(background: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PingAsync(background: false)).StatusCode);
    }

    [Fact]
    public async Task TwelveHourCap_StillEndsAnActiveSession()
    {
        // Used every 20 minutes all day: each use renews, but never past 12 hours from sign-in.
        var elapsed = TimeSpan.Zero;
        while (elapsed + TimeSpan.FromMinutes(20) < AdminSessionPolicy.AbsoluteLifetime)
        {
            _time.Advance(TimeSpan.FromMinutes(20));
            elapsed += TimeSpan.FromMinutes(20);
            Assert.Equal(HttpStatusCode.OK, (await PingAsync(background: false)).StatusCode);
        }

        _time.Advance(AdminSessionPolicy.AbsoluteLifetime - elapsed);

        Assert.Equal(HttpStatusCode.Unauthorized, (await PingAsync(background: false)).StatusCode);
    }
}
