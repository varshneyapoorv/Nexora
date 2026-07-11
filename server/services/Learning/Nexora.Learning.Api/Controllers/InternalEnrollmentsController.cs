using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Contracts;
using Nexora.Learning.Infrastructure;

namespace Nexora.Learning.Api.Controllers;

/// <summary>Service-to-service reads (X-Internal-Token enforced in Program).
/// /internal/* is NOT gateway-routed — mesh-only; per-service identity at M10.</summary>
[ApiController]
[Route("internal/enrollments")]
public class InternalEnrollmentsController(LearningDbContext db) : ControllerBase
{
    // GET /internal/enrollments/{userId}/{courseId} — Media's stream-authz source
    // of truth (Z6: enrollment is NEVER taken from a client claim).
    [HttpGet("{userId:guid}/{courseId:guid}")]
    public async Task<ActionResult<EnrollmentStatusInfo>> Check(Guid userId, Guid courseId, CancellationToken ct)
    {
        var enrolled = await db.Enrollments.AsNoTracking()
            .AnyAsync(e => e.UserId == userId && e.CourseId == courseId, ct);
        return new EnrollmentStatusInfo(userId, courseId, enrolled);
    }

    // GET /internal/enrollments/snapshot — the authoritative enrollment set Chat's
    // reconciler diffs against (M10/M2). Capped for the free tier; page-by-cursor
    // is the documented scale-up if the enrollment count ever exceeds the cap.
    [HttpGet("snapshot")]
    public async Task<ActionResult<List<EnrollmentSnapshotItem>>> Snapshot(CancellationToken ct)
    {
        return await db.Enrollments.AsNoTracking()
            .OrderBy(e => e.CreatedAt)
            .Take(10000)
            .Select(e => new EnrollmentSnapshotItem(e.UserId, e.CourseId, e.EducatorId))
            .ToListAsync(ct);
    }
}
