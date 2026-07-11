using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Nexora.Tests.Catalog;

/// <summary>Milestone 3 tests (plan.md §12 + SECURITY.md Z2/Z3/Z4).</summary>
public class CatalogTests(CatalogApiFactory factory) : IClassFixture<CatalogApiFactory>
{
    private static StringContent Json(object o) =>
        new(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json");

    private static readonly JsonSerializerOptions Camel = new(JsonSerializerDefaults.Web);

    // ── Public browse (anonymous) ───────────────────────────────────────────

    [Fact]
    public async Task PublicList_Anonymous_ShowsPublished_HidesDrafts()
    {
        var edu = Guid.NewGuid();
        var published = await factory.SeedCourseAsync(edu, "Published Course", published: true);
        var draft = await factory.SeedCourseAsync(edu, "Draft Course", published: false);

        var client = factory.CreateClient(); // no auth headers
        var res = await client.GetAsync("/api/catalog/courses");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        var titles = body.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("title").GetString()).ToList();
        Assert.Contains("Published Course", titles);
        Assert.DoesNotContain("Draft Course", titles);
    }

    [Fact]
    public async Task PublicDetail_DraftBySlug_Returns404()
    {
        var draft = await factory.SeedCourseAsync(Guid.NewGuid(), "Hidden", published: false);
        var res = await factory.CreateClient().GetAsync($"/api/catalog/courses/{draft.Slug}");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    // ── Role gate (Z4) ──────────────────────────────────────────────────────

    [Fact]
    public async Task EducatorRoutes_AsStudent_Returns403()
    {
        var client = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var res = await client.GetAsync("/api/catalog/educator/courses");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task EducatorRoutes_Anonymous_Returns401()
    {
        var res = await factory.CreateClient().GetAsync("/api/catalog/educator/courses");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // ── Create + ownership (Z2) ─────────────────────────────────────────────

    [Fact]
    public async Task Educator_CanCreate_AndSeeOwnCourse()
    {
        var edu = Guid.NewGuid();
        var client = factory.CreateClient().AsUser(edu, role: "Educator", educatorStatus: "Approved");

        var create = await client.PostAsync("/api/catalog/educator/courses",
            Json(new { title = "My New Course", price = 999, level = 1 }));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var list = await (await client.GetAsync("/api/catalog/educator/courses"))
            .Content.ReadFromJsonAsync<List<JsonElement>>(Camel);
        Assert.Contains(list!, c => c.GetProperty("title").GetString() == "My New Course");
    }

    [Fact]
    public async Task Educator_CannotAccessAnotherEducatorsCourse_Returns404()
    {
        var ownerId = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(ownerId, "Owner's Course", published: false);

        var attacker = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Educator", educatorStatus: "Approved");

        // read
        Assert.Equal(HttpStatusCode.NotFound,
            (await attacker.GetAsync($"/api/catalog/educator/courses/{course.Id}")).StatusCode);
        // edit
        var put = await attacker.PutAsync($"/api/catalog/educator/courses/{course.Id}",
            Json(new { title = "Hijacked", price = 0, level = 0 }));
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        // delete
        Assert.Equal(HttpStatusCode.NotFound,
            (await attacker.DeleteAsync($"/api/catalog/educator/courses/{course.Id}")).StatusCode);
    }

    [Fact]
    public async Task Admin_CanModify_AnotherEducatorsCourse()
    {
        var course = await factory.SeedCourseAsync(Guid.NewGuid(), "Some Course", published: false);
        var admin = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Admin");

        var put = await admin.PutAsync($"/api/catalog/educator/courses/{course.Id}",
            Json(new { title = "Moderated Title", price = 100, level = 0 }));
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
    }

    // ── Publish gate (Z3) ───────────────────────────────────────────────────

    [Fact]
    public async Task UnapprovedEducator_CannotPublish_Returns403()
    {
        var edu = Guid.NewGuid();
        var pending = factory.CreateClient().AsUser(edu, role: "Educator", educatorStatus: "Pending");

        // pending educator may draft
        var created = await pending.PostAsync("/api/catalog/educator/courses",
            Json(new { title = "Pending Draft", price = 0, level = 0 }));
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Camel)).GetProperty("id").GetGuid();

        var publish = await pending.PostAsync($"/api/catalog/educator/courses/{id}/publish", null);
        Assert.Equal(HttpStatusCode.Forbidden, publish.StatusCode);
    }

    [Fact]
    public async Task ApprovedEducator_WithLesson_CanPublish_ThenAppearsPublicly()
    {
        var edu = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(edu, "Ready To Publish", published: false, withLesson: true);
        var client = factory.CreateClient().AsUser(edu, role: "Educator", educatorStatus: "Approved");

        var publish = await client.PostAsync($"/api/catalog/educator/courses/{course.Id}/publish", null);
        Assert.Equal(HttpStatusCode.NoContent, publish.StatusCode);

        // now visible on the public detail endpoint
        var detail = await factory.CreateClient().GetAsync($"/api/catalog/courses/{course.Slug}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
    }

    [Fact]
    public async Task Publish_WithNoLessons_Returns422()
    {
        var edu = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(edu, "Empty Course", published: false, withLesson: false);
        var client = factory.CreateClient().AsUser(edu, role: "Educator", educatorStatus: "Approved");

        var publish = await client.PostAsync($"/api/catalog/educator/courses/{course.Id}/publish", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, publish.StatusCode);
    }
}
