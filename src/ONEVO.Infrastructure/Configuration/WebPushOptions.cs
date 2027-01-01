using System.Buffers.Text;

namespace ONEVO.Infrastructure.Configuration;

/// <summary>This server's VAPID identity for Web Push (docs/deployment/web-push.md). Not set = no Web Push.</summary>
public sealed class WebPushOptions
{
    public const string SectionName = "WebPush";

    /// <summary>Uncompressed P-256 public key, base64url. Changing it invalidates every browser's subscription.</summary>
    public string? PublicKey { get; set; }
    /// <summary>Secret. From the host's secret store only.</summary>
    public string? PrivateKey { get; set; }
    /// <summary>Contact for the push services: a <c>mailto:</c> or <c>https:</c> address.</summary>
    public string? Subject { get; set; }

    public bool IsComplete => IsKey(PublicKey, 65) && IsKey(PrivateKey, 32)
        && Subject is not null && (Subject.StartsWith("mailto:", StringComparison.Ordinal) || Subject.StartsWith("https://", StringComparison.Ordinal));

    private static bool IsKey(string? value, int bytes)
        => !string.IsNullOrEmpty(value) && Base64Url.IsValid(value, out var length) && length == bytes;
}
