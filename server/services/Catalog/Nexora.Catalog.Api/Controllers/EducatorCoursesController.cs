using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nexora.Contracts;
using Microsoft.EntityFrameworkCore;
using Nexora.Catalog.Api.Auth;
using Nexora.Catalog.Api.Contracts;
using Nexora.Catalog.Domain;
using Nexora.Catalog.Infrastructure;

namespace Nexora.Catalog.Api.Controllers;

/// <summary>
/// Educator/Admin course authoring. Every route requires the Educator or Admin role
/// (Z4); every mutation is ownership-checked against the loaded course via the
/// CourseOwner handler (Z2). Not-owned resources return 404 (no existence oracle).
/// Publishing additionally requires an Approved educator (Z3).
/// </summary>
[ApiController]
[Route("api/catalog/educator")]
[Authorize(Roles = "Educator,Admin")]
public class EducatorCoursesController(
    CatalogDbContext db,
    IAuthorizationService authz,
    IPublishEndpoint publish,
    Nexora.Catalog.Api.Clients.MediaClient media,
    ILogger<EducatorCoursesController> logger) : ControllerBase
{
    // ── Courses ─────────────────────────────────────────────────────────────

    // GET /api/catalog/educator/courses — caller's own courses (all statuses)
    [HttpGet("courses")]
    public async Task<ActionResult<List<CourseCardResponse>>> MyCourses(CancellationToken ct)
    {
        var mine = User.IsAdmin()
            ? db.Courses.AsNoTracking()
            : db.Courses.AsNoTracking().Where(c => c.EducatorId == User.GetUserId());

        return await mine
            .OrderByDescending(c => c.UpdatedAt)
            .Include(c => c.Sections).ThenInclude(s => s.Lessons)
            .Select(c => c.ToCard()).ToListAsync(ct);
    }

    // GET /api/catalog/educator/courses/{id} — own course detail (incl. drafts)
    [HttpGet("courses/{id:guid}")]
    public async Task<ActionResult<CourseDetailResponse>> Get(Guid id, CancellationToken ct)
    {
        var (course, error) = await LoadOwnedAsync(id, includeCurriculum: true, ct);
        if (error is not null) return error;
        return course!.ToDetail(includeVideoSources: true); // own course — sources visible
    }

    // POST /api/catalog/educator/courses — create a draft
    [HttpPost("courses")]
    public async Task<ActionResult<CourseDetailResponse>> Create(CreateCourseRequest req, CancellationToken ct)
    {
        // EducatorId/DisplayName come from the signed JWT — never from the client (invariant #3).
        var educatorId = User.GetUserId();
        if (educatorId == Guid.Empty) return Forbid(); // token without a valid `sub`

        var course = new Course
        {
            Id = Guid.NewGuid(),
            Slug = Mapping.ToSlug(req.Title),
            Title = req.Title,
            Subtitle = req.Subtitle,
            Description = req.Description,
            ThumbnailUrl = req.ThumbnailUrl,
            TrailerUrl = req.TrailerUrl,
            EducatorId = educatorId,
            EducatorDisplayName = User.GetDisplayName(),
            Price = req.Price,
            Currency = string.IsNullOrWhiteSpace(req.Currency) ? "INR" : req.Currency!.ToUpperInvariant(),
            Level = req.Level,
            IsPublished = false, // drafts start unpublished; publish is a separate gated action
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Course {CourseId} created by educator {EducatorId}", course.Id, course.EducatorId);
        return CreatedAtAction(nameof(Get), new { id = course.Id }, course.ToDetail(includeVideoSources: true));
    }

    // PUT /api/catalog/educator/courses/{id}
    [HttpPut("courses/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateCourseRequest req, CancellationToken ct)
    {
        var (course, error) = await LoadOwnedAsync(id, includeCurriculum: false, ct);
        if (error is not null) return error;

        course!.Title = req.Title;
        course.Subtitle = req.Subtitle;
        course.Description = req.Description;
        course.ThumbnailUrl = req.ThumbnailUrl;
        course.TrailerUrl = req.TrailerUrl;
        course.Price = req.Price;
        course.Currency = string.IsNullOrWhiteSpace(req.Currency) ? course.Currency : req.Currency!.ToUpperInvariant();
        course.Level = req.Level;
        course.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // DELETE /api/catalog/educator/courses/{id}
    [HttpDelete("courses/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var (course, error) = await LoadOwnedAsync(id, includeCurriculum: true, ct);
        if (error is not null) return error;

        // Retire the projection rows in Media for a published course's lessons —
        // otherwise a stale row keeps authorizing a deleted preview (hardened §2.2).
        if (course!.IsPublished)
            foreach (var lesson in course.Sections.SelectMany(s => s.Lessons))
                await publish.Publish(new LessonRetired(lesson.Id, course.Id), ct);

        db.Courses.Remove(course);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // POST /api/catalog/educator/courses/{id}/publish — Z3: requires Approved educator
    [HttpPost("courses/{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
    {
        var (course, error) = await LoadOwnedAsync(id, includeCurriculum: true, ct);
        if (error is not null) return error;

        // Server-side approval gate. Admin may publish; an educator must be Approved.
        // NOTE: educator_status is a signed-JWT claim, stale ≤15 min after suspension
        // (bounded — suspend revokes refresh families; accepted per m2.md/decisions-log).
        if (!User.IsAdmin() && !User.IsApprovedEducator())
            return Problem(statusCode: 403, title: "Your educator account must be approved before publishing.");

        if (course!.LessonCount == 0)
            return Problem(statusCode: 422, title: "A course needs at least one lesson before publishing.");

        course.IsPublished = true;
        course.UpdatedAt = DateTimeOffset.UtcNow;

        // Feed Media's stream-authz projection (deferred at M3; consumer exists now).
        // Outbox: these commit WITH the publish flag in the same SaveChanges.
        foreach (var lesson in course.Sections.SelectMany(s => s.Lessons))
            await publish.Publish(new LessonPublished(
                lesson.Id, course.Id, course.EducatorId, lesson.IsPreview, lesson.YouTubeVideoId, lesson.MediaAssetId), ct);

        await db.SaveChangesAsync(ct);

        logger.LogInformation("Course {CourseId} published by {UserId}", id, User.GetUserId());
        return NoContent();
    }

    // POST /api/catalog/educator/courses/{id}/unpublish
    [HttpPost("courses/{id:guid}/unpublish")]
    public async Task<IActionResult> Unpublish(Guid id, CancellationToken ct)
    {
        var (course, error) = await LoadOwnedAsync(id, includeCurriculum: true, ct);
        if (error is not null) return error;

        course!.IsPublished = false;
        course.UpdatedAt = DateTimeOffset.UtcNow;

        foreach (var lesson in course.Sections.SelectMany(s => s.Lessons))
            await publish.Publish(new LessonRetired(lesson.Id, course.Id), ct);

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Sections ────────────────────────────────────────────────────────────

    [HttpPost("courses/{id:guid}/sections")]
    public async Task<IActionResult> AddSection(Guid id, CreateSectionRequest req, CancellationToken ct)
    {
        var (course, error) = await LoadOwnedAsync(id, includeCurriculum: false, ct);
        if (error is not null) return error;

        var section = new Section { Id = Guid.NewGuid(), CourseId = course!.Id, Title = req.Title, Order = req.Order };
        db.Sections.Add(section);
        course.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = course.Id }, new { section.Id });
    }

    [HttpDelete("sections/{sectionId:guid}")]
    public async Task<IActionResult> DeleteSection(Guid sectionId, CancellationToken ct)
    {
        var section = await db.Sections.SingleOrDefaultAsync(s => s.Id == sectionId, ct);
        if (section is null) return NotFound();
        var (course, error) = await LoadOwnedAsync(section.CourseId, includeCurriculum: false, ct);
        if (error is not null) return error;

        if (course!.IsPublished)
        {
            var lessonIds = await db.Lessons.Where(l => l.SectionId == sectionId).Select(l => l.Id).ToListAsync(ct);
            foreach (var lessonId in lessonIds)
                await publish.Publish(new LessonRetired(lessonId, course.Id), ct);
        }

        db.Sections.Remove(section);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Lessons ─────────────────────────────────────────────────────────────

    [HttpPost("sections/{sectionId:guid}/lessons")]
    public async Task<IActionResult> AddLesson(Guid sectionId, CreateLessonRequest req, CancellationToken ct)
    {
        var section = await db.Sections.SingleOrDefaultAsync(s => s.Id == sectionId, ct);
        if (section is null) return NotFound();
        var (course, error) = await LoadOwnedAsync(section.CourseId, includeCurriculum: false, ct);
        if (error is not null) return error;

        // Z2: an educator may only reference their OWN video asset — otherwise they
        // could republish (or publicly preview) another educator's paid video by id.
        // The asset must belong to the course's educator (Admin editing keeps the
        // course owner as the required asset owner, not the admin).
        if (req.MediaAssetId is { } assetId)
        {
            var asset = await media.GetAssetAsync(assetId, ct);
            if (asset is null || asset.EducatorId != course!.EducatorId)
                return Problem(statusCode: 403, title: "That video asset isn't yours to attach.");
        }

        var lesson = new Lesson
        {
            Id = Guid.NewGuid(),
            SectionId = sectionId,
            Title = req.Title,
            Order = req.Order,
            DurationSec = req.DurationSec,
            IsPreview = req.IsPreview,
            YouTubeVideoId = req.YouTubeVideoId,
            MediaAssetId = req.MediaAssetId,
        };
        db.Lessons.Add(lesson);
        if (course!.IsPublished)
            await publish.Publish(new LessonPublished(
                lesson.Id, course.Id, course.EducatorId, lesson.IsPreview, lesson.YouTubeVideoId, lesson.MediaAssetId), ct);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = section.CourseId }, new { lesson.Id });
    }

    [HttpDelete("lessons/{lessonId:guid}")]
    public async Task<IActionResult> DeleteLesson(Guid lessonId, CancellationToken ct)
    {
        var lesson = await db.Lessons.SingleOrDefaultAsync(l => l.Id == lessonId, ct);
        if (lesson is null) return NotFound();
        var section = await db.Sections.SingleAsync(s => s.Id == lesson.SectionId, ct);
        var (course, error) = await LoadOwnedAsync(section.CourseId, includeCurriculum: false, ct);
        if (error is not null) return error;

        if (course!.IsPublished)
            await publish.Publish(new LessonRetired(lesson.Id, course.Id), ct);

        db.Lessons.Remove(lesson);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Ownership gate (Z2) ─────────────────────────────────────────────────
    // Loads the course and runs the CourseOwner handler. Returns 404 for both
    // not-found AND not-owned so a non-owner can't probe which course IDs exist.
    private async Task<(Course? course, ActionResult? error)> LoadOwnedAsync(
        Guid courseId, bool includeCurriculum, CancellationToken ct)
    {
        var query = db.Courses.AsQueryable();
        if (includeCurriculum)
            query = query.Include(c => c.Sections).ThenInclude(s => s.Lessons);

        var course = await query.SingleOrDefaultAsync(c => c.Id == courseId, ct);
        if (course is null) return (null, NotFound());

        var result = await authz.AuthorizeAsync(User, course, new CourseOwnerRequirement());
        return result.Succeeded ? (course, null) : (null, NotFound());
    }
}
