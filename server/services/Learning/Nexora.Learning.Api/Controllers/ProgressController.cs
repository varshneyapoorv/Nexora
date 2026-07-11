using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Learning.Api.Progress;
using Nexora.Learning.Infrastructure;

namespace Nexora.Learning.Api.Controllers;

public sealed record SaveProgressRequest(Guid CourseId, Guid LessonId, int PositionSec, bool Completed);

public sealed class SaveProgressRequestValidator : AbstractValidator<SaveProgressRequest>
{
    public SaveProgressRequestValidator()
    {
        RuleFor(x => x.CourseId).NotEmpty();
        RuleFor(x => x.LessonId).NotEmpty();
        RuleFor(x => x.PositionSec).InclusiveBetween(0, 24 * 60 * 60);
    }
}

public sealed record LessonProgressResponse(Guid LessonId, int PositionSec, bool Completed, DateTimeOffset UpdatedAt);

[ApiController]
[Route("api/learning/progress")]
[Authorize]
public class ProgressController(LearningDbContext db, IProgressBuffer buffer) : ControllerBase
{
    // PUT /api/learning/progress — the ~5s player heartbeat. Never hits Postgres
    // directly: enrollment gate + Redis buffer only (plan §9).
    [HttpPut]
    public async Task<IActionResult> Save(SaveProgressRequest request, CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty) return Forbid();

        // Only enrolled students accumulate progress (Z6 — server-checked).
        var enrolled = await db.Enrollments.AsNoTracking()
            .AnyAsync(e => e.UserId == userId && e.CourseId == request.CourseId, ct);
        if (!enrolled)
            return NotFound(new ProblemDetails { Title = "Not enrolled in this course." });

        // DECISION (review #14): LessonId membership is NOT validated here. This is the
        // platform's HIGHEST-VOLUME write (~every 5s per active viewer); a Catalog call
        // to verify lesson↔course on that path would defeat the whole plan-§9 buffering.
        // Abuse is bounded — enrolled-gated, self-scoped, upsert-deduped on (user, lesson) —
        // an attacker can only grow their OWN rows with junk GUIDs. Accepted trade-off.

        await buffer.WriteAsync(new ProgressEntry(
            userId, request.CourseId, request.LessonId,
            request.PositionSec, request.Completed, DateTimeOffset.UtcNow), ct);
        return NoContent();
    }

    // GET /api/learning/progress/{courseId} — resume markers: DB + buffered overlay.
    [HttpGet("{courseId:guid}")]
    public async Task<ActionResult<List<LessonProgressResponse>>> ForCourse(Guid courseId, CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty) return Forbid();

        var fromDb = await db.LessonProgress.AsNoTracking()
            .Where(p => p.UserId == userId && p.CourseId == courseId)
            .ToDictionaryAsync(p => p.LessonId, ct);

        // Not-yet-flushed writes win over stale DB rows.
        foreach (var pending in await buffer.PendingForCourseAsync(userId, courseId, ct))
        {
            if (!fromDb.TryGetValue(pending.LessonId, out var row) || pending.UpdatedAt >= row.UpdatedAt)
            {
                fromDb[pending.LessonId] = new Domain.LessonProgress
                {
                    LessonId = pending.LessonId,
                    PositionSec = pending.PositionSec,
                    Completed = pending.Completed || (row?.Completed ?? false),
                    UpdatedAt = pending.UpdatedAt,
                };
            }
        }

        return fromDb.Values
            .Select(p => new LessonProgressResponse(p.LessonId, p.PositionSec, p.Completed, p.UpdatedAt))
            .ToList();
    }

    private Guid GetUserId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
