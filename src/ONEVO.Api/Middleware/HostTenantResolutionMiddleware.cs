using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Common.Tenancy;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;

namespace ONEVO.Api.Middleware;

public sealed class HostTenantResolutionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IMemoryCache _cache;
    private readonly string _rootDomain;
    private readonly TenancyMode _mode;

    /// <summary>
    /// Development only (Tenancy:LocalRootHostAliases, e.g. ["localhost"]): extra exact host names that act as
    /// the bare root host (System mode) and nothing else. No subdomains, no admin, no tenants. It exists because
    /// Google only accepts public domains or localhost as JavaScript origins, so root-host Google sign-in cannot
    /// run on a .test root. The deployment validator rejects a non-empty list outside Development.
    /// </summary>
    private readonly HashSet<string> _localRootHostAliases;

    private static readonly HashSet<string> AdminSubdomainSet =
        new(StringComparer.OrdinalIgnoreCase) { "admin", "console" };

    internal static IReadOnlySet<string> AdminSubdomains => AdminSubdomainSet;

    private static readonly HashSet<string> SystemSubdomains =
        new(StringComparer.OrdinalIgnoreCase) { "www", "assets" };

    private static readonly HashSet<string> RejectedSubdomains =
        new(StringComparer.OrdinalIgnoreCase) { "api" };

    private static readonly Regex SlugPattern =
        new(@"^[a-z0-9][a-z0-9\-]{1,61}[a-z0-9]$", RegexOptions.Compiled);

    public HostTenantResolutionMiddleware(
        RequestDelegate next,
        IMemoryCache cache,
        IConfiguration configuration)
    {
        _next = next;
        _cache = cache;
        _rootDomain = configuration["Tenancy:RootDomain"]
            ?? throw new InvalidOperationException("Tenancy:RootDomain is not configured.");
        _mode = TenancyModeReader.Read(configuration);
        _localRootHostAliases = new HashSet<string>(
            (configuration.GetSection("Tenancy:LocalRootHostAliases").Get<string[]>() ?? [])
                .Select(h => h.Trim().ToLowerInvariant())
                .Where(h => h.Length > 0),
            StringComparer.Ordinal);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var writableCtx = context.RequestServices
            .GetRequiredService<IWritableTenantContext>();
        var tenants = context.RequestServices
            .GetRequiredService<ITenantRepository>();

        // Health probes come from the container runtime (localhost) or the load balancer (often by IP),
        // never through a tenant host. They read no tenant data, so they run in System mode on any host.
        if (IsHealthProbe(context.Request.Path))
        {
            writableCtx.SetSystemMode();
            await _next(context);
            return;
        }

        var host = context.Request.Host.Host.ToLowerInvariant().Trim();

        if (_mode != TenancyMode.SingleHost && _localRootHostAliases.Contains(host))
        {
            writableCtx.SetSystemMode();
            await _next(context);
            return;
        }

        if (host != _rootDomain && !host.EndsWith("." + _rootDomain, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (_mode == TenancyMode.SingleHost)
        {
            await InvokeSingleHostAsync(context, writableCtx, tenants, host);
            return;
        }

        if (host == _rootDomain)
        {
            writableCtx.SetSystemMode();
            await _next(context);
            return;
        }

        var subdomain = host[..^(_rootDomain.Length + 1)];

        if (subdomain.Contains('.'))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (AdminSubdomains.Contains(subdomain))
        {
            writableCtx.SetAdminMode();
            await _next(context);
            return;
        }

        if (SystemSubdomains.Contains(subdomain))
        {
            writableCtx.SetSystemMode();
            await _next(context);
            return;
        }

        if (RejectedSubdomains.Contains(subdomain))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!SlugPattern.IsMatch(subdomain))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!await ResolveSlugAsync(context, writableCtx, tenants, subdomain))
            return;

        await _next(context);
    }

    /// <summary>Exactly the two health endpoints mapped in Program.cs; nothing below or beside them.</summary>
    internal static bool IsHealthProbe(PathString path)
        => path.Equals("/health", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/health/ready", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Requests that cannot carry the tenant header may name the tenant in <c>?tenant=</c> instead:
    /// SignalR hubs (WebSockets/EventSource) and file downloads loaded by the browser itself, such as
    /// <c>&lt;img src&gt;</c> for logos and avatars. The header still wins when both are present.
    /// </summary>
    internal static bool AllowsTenantQuery(HttpRequest request)
        => request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
            || ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                && request.Path.StartsWithSegments("/api/v1/files", StringComparison.OrdinalIgnoreCase));

    private async Task InvokeSingleHostAsync(
        HttpContext context,
        IWritableTenantContext writableCtx,
        ITenantRepository tenants,
        string host)
    {
        if (host != _rootDomain)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var path = context.Request.Path;

        if (path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase))
        {
            writableCtx.SetAdminMode();
            await _next(context);
            return;
        }

        string? slug = context.Request.Headers[TenancyHeaders.Tenant].ToString();
        if (string.IsNullOrEmpty(slug) && AllowsTenantQuery(context.Request))
        {
            slug = context.Request.Query[TenancyHeaders.HubQueryKey].ToString();
        }

        if (string.IsNullOrWhiteSpace(slug))
        {
            writableCtx.SetSystemMode();
            await _next(context);
            return;
        }

        if (AdminSubdomainSet.Contains(slug)
            || SystemSubdomains.Contains(slug)
            || RejectedSubdomains.Contains(slug)
            || !SlugPattern.IsMatch(slug))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!await ResolveSlugAsync(context, writableCtx, tenants, slug))
            return;

        await _next(context);
    }

    /// <summary>
    /// Looks the slug up (cache first) and resolves the tenant context. Returns false after
    /// writing a 404 when the slug is unknown.
    /// </summary>
    private async Task<bool> ResolveSlugAsync(
        HttpContext context,
        IWritableTenantContext writableCtx,
        ITenantRepository tenants,
        string slug)
    {
        var cacheKey = $"tenant:slug:{slug}";

        // Sentinel: null entry = known-missing slug
        if (_cache.TryGetValue(cacheKey, out TenantRegistryEntry? entry))
        {
            if (entry is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return false;
            }
        }
        else
        {
            var tenant = await tenants.GetBySlugAsync(slug, context.RequestAborted);
            if (tenant is null)
            {
                _cache.Set(cacheKey, (TenantRegistryEntry?)null, TimeSpan.FromSeconds(30));
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return false;
            }

            entry = new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, null);
            _cache.Set(cacheKey, entry, TimeSpan.FromMinutes(2));
        }

        writableCtx.Resolve(entry!);
        return true;
    }
}
