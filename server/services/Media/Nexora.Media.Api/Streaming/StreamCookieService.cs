using System.Security.Cryptography;
using System.Text;

namespace Nexora.Media.Api.Streaming;

/// <summary>Path-scoped signed stream cookies (hardened §2.3 / C2).
///
/// The cookie authorizes EXACTLY ONE lesson's HLS path — never a blanket URL:
///  - Cookie `Path` = /api/media/hls/{courseId}/{lessonId} (browser scoping), AND
///  - the HMAC signature covers courseId|lessonId|assetId|exp (server-side scoping —
///    the Path attribute alone is client behavior, never trusted).
/// TTL ≤60s; the player renews by re-requesting the grant, which re-runs the FULL
/// authz chain — an unenrolled-mid-session viewer is cut off at the next renewal.
/// Dev: Media validates the cookie itself. Deploy: the CDN evaluates the same
/// policy at the edge (same format), per §2.2.</summary>
public sealed class StreamCookieService(IConfiguration config)
{
    public const string CookieName = "nexora_stream";
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private readonly byte[] _secret = Encoding.UTF8.GetBytes(
        config["Stream:CookieSecret"]
        ?? throw new InvalidOperationException("Stream:CookieSecret is required (AppHost injects it in dev; secret store in deploy)."));

    public string CookiePath(Guid courseId, Guid lessonId) => $"/api/media/hls/{courseId}/{lessonId}";

    public string Issue(Guid courseId, Guid lessonId, Guid assetId, DateTimeOffset now)
    {
        var exp = now.Add(Ttl).ToUnixTimeSeconds();
        var payload = $"{courseId}|{lessonId}|{assetId}|{exp}";
        return $"{exp}.{Sign(payload)}";
    }

    /// <summary>True only if the cookie's signature binds THIS course+lesson+asset and hasn't expired.</summary>
    public bool Validate(string? cookieValue, Guid courseId, Guid lessonId, Guid assetId, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(cookieValue)) return false;
        var parts = cookieValue.Split('.', 2);
        if (parts.Length != 2 || !long.TryParse(parts[0], out var exp)) return false;
        if (DateTimeOffset.FromUnixTimeSeconds(exp) < now) return false;

        var expected = Sign($"{courseId}|{lessonId}|{assetId}|{exp}");
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(parts[1]));
    }

    private string Sign(string payload) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(payload)));
}
