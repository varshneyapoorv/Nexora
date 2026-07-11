using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Learning.Infrastructure;

namespace Nexora.Learning.Api.Controllers;

public sealed record EnrollmentResponse(Guid CourseId, string CourseTitle, DateTimeOffset EnrolledAt);

public sealed record EnrollmentStatusResponse(bool Enrolled);

[ApiController]
[Route("api/learning/enrollments")]
[Authorize]
public class EnrollmentsController(LearningDbContext db) : ControllerBase
{
    // GET /api/learning/enrollments/me — the student's library
    [HttpGet("me")]
    public async Task<ActionResult<List<EnrollmentResponse>>> Mine(CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty) return Forbid();

        return await db.Enrollments.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new EnrollmentResponse(x.CourseId, x.CourseTitleSnapshot, x.CreatedAt))
            .ToListAsync(ct);
    }

    // GET /api/learning/enrollments/me/{courseId} — gates the course page CTA
    [HttpGet("me/{courseId:guid}")]
    public async Task<ActionResult<EnrollmentStatusResponse>> Status(Guid courseId, CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId == Guid.Empty) return Forbid();

        var enrolled = await db.Enrollments.AsNoTracking()
            .AnyAsync(x => x.UserId == userId && x.CourseId == courseId, ct);
        return new EnrollmentStatusResponse(enrolled);
    }

    /// <summary>User id from the signed JWT only (Z1); Guid.Empty = unusable token.</summary>
    private Guid GetUserId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }
}
