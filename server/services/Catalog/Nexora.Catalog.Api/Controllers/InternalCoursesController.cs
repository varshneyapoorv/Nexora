using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Catalog.Infrastructure;
using Nexora.Contracts;

namespace Nexora.Catalog.Api.Controllers;

/// <summary>Service-to-service reads. /internal/* is NOT routed by the gateway
/// (it only proxies /api/*), so this is reachable only on internal ingress —
/// per-service identity (mTLS/service JWT) hardens it further at M10.</summary>
[ApiController]
[Route("internal/courses")]
public class InternalCoursesController(CatalogDbContext db) : ControllerBase
{
    // GET /internal/courses/{id} — Payments reads this ONCE at order creation
    // and snapshots it; includes EducatorId, which the public API deliberately hides.
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CoursePurchaseInfo>> Get(Guid id, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CoursePurchaseInfo(
                c.Id, c.EducatorId, c.EducatorDisplayName, c.Title,
                c.Price, c.Currency, c.IsPublished))
            .SingleOrDefaultAsync(ct);

        return course is null ? NotFound() : course;
    }

    // GET /internal/courses/lessons/{lessonId}/stream-facts — Media's fallback
    // when its LessonPublished projection misses (hardened §2.2: sync call only
    // on miss; the projection is the primary source so playback survives Catalog downtime).
    [HttpGet("lessons/{lessonId:guid}/stream-facts")]
    public async Task<ActionResult<LessonStreamFacts>> StreamFacts(Guid lessonId, CancellationToken ct)
    {
        var facts = await (
            from l in db.Lessons.AsNoTracking()
            join s in db.Sections.AsNoTracking() on l.SectionId equals s.Id
            join c in db.Courses.AsNoTracking() on s.CourseId equals c.Id
            where l.Id == lessonId
            select new LessonStreamFacts(
                l.Id, s.CourseId, c.EducatorId, l.IsPreview, l.YouTubeVideoId, l.MediaAssetId, c.IsPublished)
        ).SingleOrDefaultAsync(ct);

        return facts is null ? NotFound() : facts;
    }
}
