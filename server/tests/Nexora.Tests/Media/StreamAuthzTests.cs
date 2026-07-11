using System.Net;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Media.Domain;
using Nexora.Media.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Media;

/// <summary>Hardened §3 stream rows: preview short-circuit, enrollment gate,
/// projection resilience, cookie path-scoping, unenroll-mid-session revocation.</summary>
public class StreamAuthzTests(MediaApiFactory factory) : IClassFixture<MediaApiFactory>
{
    private record Grant(string Type, string? YouTubeVideoId, string? PlaylistUrl, int? ExpiresInSeconds);

    private async Task SeedProjectionAsync(Guid lessonId, Guid courseId, bool isPreview,
        string? youTube = null, Guid? assetId = null, Guid? courseEducatorId = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        db.LessonProjections.Add(new LessonStreamProjection
        {
            LessonId = lessonId, CourseId = courseId, IsPreview = isPreview,
            CourseEducatorId = courseEducatorId ?? Guid.NewGuid(),
            YouTubeVideoId = youTube, MediaAssetId = assetId, UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedReadyAssetAsync(Guid educatorId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        var asset = new VideoAsset
        {
            Id = Guid.NewGuid(), EducatorId = educatorId, Status = AssetStatus.Ready,
            HlsPlaylistKey = "master.m3u8", Qualities = "360p,720p",
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Assets.Add(asset);
        await db.SaveChangesAsync();
        factory.Storage.Objects[("nexora-media", $"hls/{asset.Id}/master.m3u8")] =
            ("#EXTM3U\n"u8.ToArray(), "application/vnd.apple.mpegurl");
        return asset.Id;
    }

    [Fact]
    public async Task Preview_lesson_streams_anonymously_with_NO_learning_call()
    {
        var (lessonId, courseId) = (Guid.NewGuid(), Guid.NewGuid());
        await SeedProjectionAsync(lessonId, courseId, isPreview: true, youTube: "dQw4w9WgXcQ");
        var callsBefore = factory.Learning.Calls;

        var grant = await factory.CreateClient() // NO auth header
            .GetFromJsonAsync<Grant>($"/api/media/stream/lesson/{lessonId}");

        Assert.Equal("youtube", grant!.Type);
        Assert.Equal("dQw4w9WgXcQ", grant.YouTubeVideoId);
        Assert.Equal(callsBefore, factory.Learning.Calls); // §2.3.4 short-circuit
    }

    [Fact]
    public async Task Non_preview_is_401_anonymous_and_403_when_not_enrolled()
    {
        var (lessonId, courseId) = (Guid.NewGuid(), Guid.NewGuid());
        await SeedProjectionAsync(lessonId, courseId, isPreview: false, youTube: "abc123");

        var anon = await factory.CreateClient().GetAsync($"/api/media/stream/lesson/{lessonId}");
        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);

        var stranger = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var denied = await stranger.GetAsync($"/api/media/stream/lesson/{lessonId}");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Enrolled_user_gets_hls_grant_and_the_cookie_is_lesson_scoped()
    {
        var (lessonId, courseId, userId, educatorId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var assetId = await SeedReadyAssetAsync(educatorId);
        await SeedProjectionAsync(lessonId, courseId, isPreview: false, assetId: assetId, courseEducatorId: educatorId);
        factory.Learning.Enrollments[(userId, courseId)] = true;

        var client = factory.CreateClient(new() { HandleCookies = false }).AsUser(userId, role: "Student");
        var res = await client.GetAsync($"/api/media/stream/lesson/{lessonId}");
        res.EnsureSuccessStatusCode();
        var grant = await res.Content.ReadFromJsonAsync<Grant>();

        Assert.Equal("hls", grant!.Type);
        Assert.Equal($"/api/media/hls/{courseId}/{lessonId}/{assetId}/master.m3u8", grant.PlaylistUrl);

        // Cookie: path-scoped to exactly this lesson's HLS prefix.
        var setCookie = Assert.Single(res.Headers.GetValues("Set-Cookie"));
        Assert.Contains($"path=/api/media/hls/{courseId}/{lessonId}", setCookie, StringComparison.OrdinalIgnoreCase);
        var cookieValue = setCookie.Split(';')[0].Split('=', 2)[1];

        // With the cookie → segment served.
        var hlsReq = new HttpRequestMessage(HttpMethod.Get, grant.PlaylistUrl);
        hlsReq.Headers.Add("Cookie", $"nexora_stream={cookieValue}");
        var served = await client.SendAsync(hlsReq);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);

        // Without the cookie → 401 (C1: nothing public in the media bucket).
        var bare = await client.GetAsync(grant.PlaylistUrl);
        Assert.Equal(HttpStatusCode.Unauthorized, bare.StatusCode);

        // The SAME cookie against a DIFFERENT lesson's path → 401 (C2 path scoping:
        // the HMAC binds course+lesson+asset — replay on another path fails).
        var otherReq = new HttpRequestMessage(HttpMethod.Get,
            $"/api/media/hls/{Guid.NewGuid()}/{Guid.NewGuid()}/{assetId}/master.m3u8");
        otherReq.Headers.Add("Cookie", $"nexora_stream={cookieValue}");
        var replay = await client.SendAsync(otherReq);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }

    [Fact]
    public async Task Grant_refuses_an_asset_owned_by_a_different_educator()
    {
        // Defense-in-depth (qa review MED #1): even if a projection somehow points a
        // lesson at another educator's asset, Media refuses to serve it.
        var (lessonId, courseId, userId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var assetOwner = Guid.NewGuid();
        var courseOwner = Guid.NewGuid(); // different educator
        var assetId = await SeedReadyAssetAsync(assetOwner);
        await SeedProjectionAsync(lessonId, courseId, isPreview: false, assetId: assetId, courseEducatorId: courseOwner);
        factory.Learning.Enrollments[(userId, courseId)] = true;

        var grant = await factory.CreateClient().AsUser(userId, role: "Student")
            .GetFromJsonAsync<Grant>($"/api/media/stream/lesson/{lessonId}");

        Assert.Equal("none", grant!.Type); // not served — no cookie, no playlist
        Assert.Null(grant.PlaylistUrl);
    }

    [Fact]
    public async Task Catalog_down_playback_still_authorized_via_projection()
    {
        var (lessonId, courseId, userId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await SeedProjectionAsync(lessonId, courseId, isPreview: false, youTube: "resilient1");
        factory.Learning.Enrollments[(userId, courseId)] = true;

        factory.Catalog.Down = true;
        try
        {
            var grant = await factory.CreateClient().AsUser(userId, role: "Student")
                .GetFromJsonAsync<Grant>($"/api/media/stream/lesson/{lessonId}");
            Assert.Equal("youtube", grant!.Type); // projection was enough
        }
        finally
        {
            factory.Catalog.Down = false;
        }
    }

    [Fact]
    public async Task Projection_miss_falls_back_to_catalog_once_and_backfills()
    {
        var (lessonId, courseId) = (Guid.NewGuid(), Guid.NewGuid());
        factory.Catalog.Facts[lessonId] = new LessonStreamFacts(
            lessonId, courseId, Guid.NewGuid(), IsPreview: true, "fallback1", null, CoursePublished: true);

        var grant = await factory.CreateClient()
            .GetFromJsonAsync<Grant>($"/api/media/stream/lesson/{lessonId}");
        Assert.Equal("youtube", grant!.Type);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        Assert.True(await db.LessonProjections.AnyAsync(p => p.LessonId == lessonId)); // backfilled
    }

    [Fact]
    public async Task Unenrolled_event_revokes_access_immediately_not_after_60s()
    {
        var (lessonId, courseId, userId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await SeedProjectionAsync(lessonId, courseId, isPreview: false, youTube: "revoke1");
        factory.Learning.Enrollments[(userId, courseId)] = true;

        var client = factory.CreateClient().AsUser(userId, role: "Student");
        (await client.GetAsync($"/api/media/stream/lesson/{lessonId}")).EnsureSuccessStatusCode(); // cache warmed

        // Refund: Learning flips AND the event invalidates Media's grant cache.
        factory.Learning.Enrollments[(userId, courseId)] = false;
        var harness = factory.Services.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new Unenrolled(userId, courseId, Guid.NewGuid()));
        await harness.Consumed.SelectAsync<Unenrolled>(
            x => x.Context.Message.UserId == userId).Any();

        // The Consumed signal can land a beat before the consumer's cache bump —
        // poll briefly for the OUTCOME (the point is: well under the 60s TTL).
        var denied = HttpStatusCode.OK;
        for (var i = 0; i < 50 && denied != HttpStatusCode.Forbidden; i++)
        {
            denied = (await client.GetAsync($"/api/media/stream/lesson/{lessonId}")).StatusCode;
            if (denied != HttpStatusCode.Forbidden) await Task.Delay(50);
        }
        Assert.Equal(HttpStatusCode.Forbidden, denied); // ≤2.5s ≪ the 60s zombie window
    }

    [Fact]
    public async Task VideoTranscodeFailed_marks_a_validated_asset_TranscodeFailed_with_reason()
    {
        Guid assetId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
            var asset = new VideoAsset
            {
                Id = Guid.NewGuid(), EducatorId = Guid.NewGuid(), Status = AssetStatus.Validated,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Assets.Add(asset);
            await db.SaveChangesAsync();
            assetId = asset.Id;
        }

        var harness = factory.Services.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new VideoTranscodeFailed(assetId, "ffmpeg exited 1: bad input"));
        await harness.Consumed.SelectAsync<VideoTranscodeFailed>(
            x => x.Context.Message.AssetId == assetId).Any();

        using var verify = factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<MediaDbContext>();
        for (var i = 0; i < 50; i++)
        {
            var a = await db2.Assets.AsNoTracking().SingleAsync(x => x.Id == assetId);
            if (a.Status == AssetStatus.TranscodeFailed)
            {
                Assert.Contains("ffmpeg", a.RejectReason);
                return;
            }
            await Task.Delay(50);
        }
        Assert.Fail("asset never marked TranscodeFailed");
    }

    [Fact]
    public async Task VideoReady_flips_a_validated_asset_to_Ready()
    {
        Guid assetId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
            var asset = new VideoAsset
            {
                Id = Guid.NewGuid(), EducatorId = Guid.NewGuid(), Status = AssetStatus.Validated,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Assets.Add(asset);
            await db.SaveChangesAsync();
            assetId = asset.Id;
        }

        var harness = factory.Services.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new VideoReady(assetId, $"hls/{assetId}/master.m3u8", ["360p", "720p"]));
        await harness.Consumed.SelectAsync<VideoReady>(
            x => x.Context.Message.AssetId == assetId).Any();

        using var verify = factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<MediaDbContext>();
        for (var i = 0; i < 50; i++)
        {
            var a = await db2.Assets.AsNoTracking().SingleAsync(x => x.Id == assetId);
            if (a.Status == AssetStatus.Ready)
            {
                Assert.Equal("360p,720p", a.Qualities);
                return;
            }
            await Task.Delay(50);
        }
        Assert.Fail("asset never became Ready");
    }
}
