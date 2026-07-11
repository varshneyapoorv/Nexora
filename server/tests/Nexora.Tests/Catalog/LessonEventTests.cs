using System.Net;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;

namespace Nexora.Tests.Catalog;

/// <summary>M6: Catalog feeds Media's projection — publish emits LessonPublished
/// per lesson, unpublish emits LessonRetired (else a stale row keeps a retired
/// preview publicly streamable).</summary>
public class LessonEventTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    [Fact]
    public async Task Publish_emits_LessonPublished_per_lesson_and_unpublish_retires_them()
    {
        var educatorId = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(educatorId, "Event Emission Course", published: false);
        var client = factory.CreateClient().AsUser(educatorId, role: "Educator", educatorStatus: "Approved");

        (await client.PostAsync($"/api/catalog/educator/courses/{course.Id}/publish", null))
            .EnsureSuccessStatusCode();

        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var published = await harness.Published.SelectAsync<LessonPublished>(
            x => x.Context.Message.CourseId == course.Id).ToListAsync();
        Assert.Single(published); // the seeded course has exactly 1 lesson
        Assert.False(published[0].Context.Message.IsPreview);

        (await client.PostAsync($"/api/catalog/educator/courses/{course.Id}/unpublish", null))
            .EnsureSuccessStatusCode();

        var retired = await harness.Published.SelectAsync<LessonRetired>(
            x => x.Context.Message.CourseId == course.Id).ToListAsync();
        Assert.Single(retired);
    }

    private record SectionCreated(Guid Id);

    [Fact]
    public async Task Cannot_attach_another_educators_video_asset_to_a_lesson()
    {
        // MED #1 (qa review): an educator harvests another's assetId (exposed in
        // preview details / HLS URLs) and tries to attach it to their own course.
        var educatorId = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(educatorId, "Asset Ownership Course", published: false, withLesson: false);
        var client = factory.CreateClient().AsUser(educatorId, role: "Educator", educatorStatus: "Approved");

        var section = await (await client.PostAsJsonAsync(
            $"/api/catalog/educator/courses/{course.Id}/sections", new { title = "S1", order = 0 }))
            .Content.ReadFromJsonAsync<SectionCreated>();

        var foreignAsset = Guid.NewGuid();
        factory.Media.Assets[foreignAsset] = new MediaAssetInfo(foreignAsset, Guid.NewGuid(), "Ready"); // owned by SOMEONE ELSE
        var stolen = await client.PostAsJsonAsync($"/api/catalog/educator/sections/{section!.Id}/lessons",
            new { title = "Stolen", order = 0, durationSec = 60, isPreview = true, mediaAssetId = foreignAsset });
        Assert.Equal(HttpStatusCode.Forbidden, stolen.StatusCode);

        // A missing/unknown asset is likewise refused.
        var unknown = await client.PostAsJsonAsync($"/api/catalog/educator/sections/{section.Id}/lessons",
            new { title = "Ghost", order = 1, durationSec = 60, isPreview = false, mediaAssetId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);

        // The educator's OWN asset attaches fine.
        var ownAsset = Guid.NewGuid();
        factory.Media.Assets[ownAsset] = new MediaAssetInfo(ownAsset, educatorId, "Ready");
        var ok = await client.PostAsJsonAsync($"/api/catalog/educator/sections/{section.Id}/lessons",
            new { title = "Mine", order = 2, durationSec = 60, isPreview = false, mediaAssetId = ownAsset });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task Public_detail_hides_video_sources_for_non_preview_lessons()
    {
        var educatorId = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(educatorId, "Leak Fix Course", published: true);
        // Seeded lesson has YouTubeVideoId "abc" and IsPreview=false.

        var body = await factory.CreateClient().GetStringAsync($"/api/catalog/courses/{course.Slug}");

        // The M6 leak fix: a paid lesson's video id must NOT appear anonymously…
        Assert.DoesNotContain("\"abc\"", body);
        // …while the educator still sees their own sources.
        var own = await factory.CreateClient()
            .AsUser(educatorId, role: "Educator", educatorStatus: "Approved")
            .GetStringAsync($"/api/catalog/educator/courses/{course.Id}");
        Assert.Contains("\"abc\"", own);
    }
}
