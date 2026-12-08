using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ONEVO.Application.Features.Dashboard.Layout.Services;

public static class DashboardManifestVersion
{
    public static string Create(
        Guid dashboardId,
        Guid tenantId,
        Guid userId,
        string breakpoint,
        long layoutVersion,
        IEnumerable<string> allowedKeys,
        bool capabilitiesUnavailable)
    {
        var canonical = string.Join('\n', new[]
        {
            dashboardId.ToString("D"),
            tenantId.ToString("D"),
            userId.ToString("D"),
            breakpoint,
            layoutVersion.ToString(CultureInfo.InvariantCulture),
            capabilitiesUnavailable ? "1" : "0",
        }.Concat(allowedKeys.Order(StringComparer.Ordinal)));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}
