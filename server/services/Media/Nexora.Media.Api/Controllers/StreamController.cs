using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Media.Api.Streaming;
using Nexora.Media.Domain;
using Nexora.Media.Infrastructure;

namespace Nexora.Media.Api.Controllers;

/// <summary>What the player needs to play one lesson. Exactly one of the source
/// fields is set; "processing"/"none" mean not watchable yet.</summary>
public sealed record StreamGrantResponse(
    string Type,                 // "youtube" | "hls" | "processing" | "none"
    string? YouTubeVideoId,
    string? PlaylistUrl,
    int? ExpiresInSeconds);

/// <summary>Grant endpoint (hardened §2.2). Anonymous BY DESIGN: preview lessons
/// are public; everything else re-verifies enrollment server-side on every call —
/// including every ≤60s cookie renewal (that's what cuts off an unenrolled viewer).</summary>
[ApiController]
[Route("api/media/stream")]
[AllowAnonymous]
public class StreamController(
    MediaDbContext db,
    StreamAuthzService authz,
    StreamCookieService cookies) : ControllerBase
{
    // GET /api/media/stream/lesson/{lessonId}
    [HttpGet("lesson/{lessonId:guid}")]
    public async Task<ActionResult<StreamGrantResponse>> Grant(Guid lessonId, CancellationToken ct)
    {
        var facts = await authz.ResolveLessonAsync(lessonId, ct);
        if (facts is null) return NotFound();

        if (!facts.IsPreview)
        {
            // Z5/Z6: enrollment from Learning (cached ≤60s), never a client claim.
            var userId = GetUserId();
            if (userId == Guid.Empty)
                return Unauthorized(new ProblemDetails { Title = "Log in to watch this lesson." });
            if (!await authz.IsEnrolledAsync(userId, facts.CourseId, lessonId, ct))
                return Problem(statusCode: 403, title: "Enroll in this course to watch this lesson.");
        }
        // Preview → public short-circuit: no user, no Learning call (§2.3.4).

        if (facts.YouTubeVideoId is not null)
            return new StreamGrantResponse("youtube", facts.YouTubeVideoId, null, null);

        if (facts.MediaAssetId is not { } assetId)
            return new StreamGrantResponse("none", null, null, null);

        var asset = await db.Assets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assetId, ct);
        if (asset is null || asset.Status != AssetStatus.Ready || asset.HlsPlaylistKey is null)
            return new StreamGrantResponse("processing", null, null, null);

        // Z2 defense-in-depth: the referenced asset MUST belong to the course's
        // educator. Catalog blocks a cross-educator reference at attach time; this
        // refuses to serve one even if a bad projection row somehow existed.
        if (asset.EducatorId != facts.CourseEducatorId)
            return new StreamGrantResponse("none", null, null, null);

        // Path-scoped signed cookie (C2): browser Path-scoping AND an HMAC that
        // binds course+lesson+asset — one cookie can never fetch another lesson.
        Response.Cookies.Append(StreamCookieService.CookieName,
            cookies.Issue(facts.CourseId, lessonId, assetId, DateTimeOffset.UtcNow),
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict, // SPA+API are same-site by decision
                Path = cookies.CookiePath(facts.CourseId, lessonId),
                MaxAge = StreamCookieService.Ttl,
            });

        return new StreamGrantResponse(
            "hls", null,
            $"{cookies.CookiePath(facts.CourseId, lessonId)}/{assetId}/master.m3u8",
            (int)StreamCookieService.Ttl.TotalSeconds);
    }

    private Guid GetUserId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
