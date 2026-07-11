using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexora.Media.Api.Storage;
using Nexora.Media.Api.Streaming;
using Nexora.Media.Domain;
using Nexora.Media.Infrastructure;

namespace Nexora.Media.Api.Controllers;

/// <summary>Serves HLS playlists/segments from the PRIVATE media bucket, gated by
/// the path-scoped signed cookie (C1/C2). In dev Media validates the cookie; at
/// deploy the CDN evaluates the same policy at the edge and this becomes origin.
/// Anonymous by design: the cookie IS the authorization (issued ≤60s ago by the
/// grant endpoint after the full authz chain).</summary>
[ApiController]
[Route("api/media/hls")]
[AllowAnonymous]
public class HlsController(
    MediaDbContext db,
    StreamCookieService cookies,
    IObjectStorage storage,
    IOptions<StorageOptions> storageOptions) : ControllerBase
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".m3u8"] = "application/vnd.apple.mpegurl",
        [".ts"] = "video/mp2t",
        [".m4s"] = "video/iso.segment",
        [".mp4"] = "video/mp4",
        [".vtt"] = "text/vtt",
    };

    // GET /api/media/hls/{courseId}/{lessonId}/{assetId}/{**file}
    [HttpGet("{courseId:guid}/{lessonId:guid}/{assetId:guid}/{**file}")]
    public async Task<IActionResult> Serve(Guid courseId, Guid lessonId, Guid assetId, string file, CancellationToken ct)
    {
        // Signature must bind THIS course+lesson+asset (server-side path scoping —
        // the cookie's Path attribute is browser behavior, never trusted alone).
        var cookie = Request.Cookies[StreamCookieService.CookieName];
        if (!cookies.Validate(cookie, courseId, lessonId, assetId, DateTimeOffset.UtcNow))
            return Unauthorized();

        // Object key hardening: no traversal, whitelisted extensions only.
        if (file.Contains("..") || file.Contains('\\'))
            return BadRequest();
        var ext = Path.GetExtension(file);
        if (!ContentTypes.TryGetValue(ext, out var contentType))
            return BadRequest();

        var asset = await db.Assets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assetId, ct);
        if (asset is null || asset.Status != AssetStatus.Ready)
            return NotFound();

        var stream = await storage.GetAsync(storageOptions.Value.MediaBucket, $"hls/{assetId}/{file}", ct);
        if (stream is null) return NotFound();

        return File(stream, contentType);
    }
}
