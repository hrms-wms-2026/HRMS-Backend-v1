using System.Text.RegularExpressions;

namespace ONEVO.Application.Common.Tenancy;

/// <summary>
/// The one list of host names under the tenant root domain that are not tenants. Host routing and
/// tenant create/update both read it, so a tenant can never get a slug that routing sends elsewhere.
/// </summary>
public static partial class TenantSlugRules
{
    public const string ReservedMessage = "This slug is reserved for the platform. Choose another one.";
    public const string FormatMessage =
        "Slug must be 3 to 63 characters, start and end with a lowercase letter or digit, and may only contain lowercase letters, digits, and hyphens.";

    private static readonly HashSet<string> AdminSet = new(StringComparer.OrdinalIgnoreCase) { "admin", "console" };
    private static readonly HashSet<string> SystemSet = new(StringComparer.OrdinalIgnoreCase) { "www", "assets" };
    private static readonly HashSet<string> RejectedSet = new(StringComparer.OrdinalIgnoreCase) { "api" };

    /// <summary>Hosts that serve the platform admin app.</summary>
    public static IReadOnlySet<string> AdminSubdomains => AdminSet;

    /// <summary>Hosts that run in system mode, without a tenant.</summary>
    public static IReadOnlySet<string> SystemSubdomains => SystemSet;

    /// <summary>Hosts that are refused.</summary>
    public static IReadOnlySet<string> RejectedSubdomains => RejectedSet;

    public static bool IsReserved(string slug)
        => AdminSet.Contains(slug) || SystemSet.Contains(slug) || RejectedSet.Contains(slug);

    public static bool IsValidFormat(string slug) => SlugPattern().IsMatch(slug);

    [GeneratedRegex(@"^[a-z0-9][a-z0-9\-]{1,61}[a-z0-9]\z")]
    private static partial Regex SlugPattern();
}
