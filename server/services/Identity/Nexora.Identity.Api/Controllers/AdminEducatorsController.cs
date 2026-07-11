using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Identity.Api.Auth;
using Nexora.Identity.Api.Contracts;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Controllers;

/// <summary>Admin-only educator lifecycle: approve / suspend (SECURITY.md Z3/Z4).
/// Role comes from the signed JWT — never from the request.</summary>
[ApiController]
[Route("api/auth/admin/educators")]
[Authorize(Roles = nameof(UserRole.Admin))]
public class AdminEducatorsController(
    NexoraIdentityDbContext db,
    RefreshTokenService refreshTokens,
    ILogger<AdminEducatorsController> logger) : ControllerBase
{
    // GET /api/auth/admin/educators?status=Pending&page=1&pageSize=50
    [HttpGet]
    public async Task<ActionResult<List<EducatorSummaryResponse>>> List(
        [FromQuery] EducatorApprovalStatus? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        var query =
            from p in db.EducatorProfiles.AsNoTracking()
            join u in db.Users.AsNoTracking() on p.UserId equals u.Id
            where status == null || p.ApprovalStatus == status
            orderby p.CreatedAt
            select new EducatorSummaryResponse(
                p.UserId, u.Email!, u.DisplayName, p.ApprovalStatus.ToString(), p.CreatedAt);

        (page, pageSize) = (Math.Max(page, 1), Math.Clamp(pageSize, 1, 100));
        return await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct); // review #12 — paged
    }

    // POST /api/auth/admin/educators/{userId}/approve
    [HttpPost("{userId:guid}/approve")]
    public async Task<IActionResult> Approve(Guid userId, CancellationToken ct)
    {
        var profile = await db.EducatorProfiles.SingleOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null) return NotFound();

        profile.ApprovalStatus = EducatorApprovalStatus.Approved;
        profile.ApprovedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Educator {UserId} approved by admin {Admin}", userId, User.Identity?.Name);
        return NoContent();
    }

    // POST /api/auth/admin/educators/{userId}/suspend
    [HttpPost("{userId:guid}/suspend")]
    public async Task<IActionResult> Suspend(Guid userId, CancellationToken ct)
    {
        var profile = await db.EducatorProfiles.SingleOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null) return NotFound();

        profile.ApprovalStatus = EducatorApprovalStatus.Suspended;
        await db.SaveChangesAsync(ct);

        // Force re-login: kill all refresh families; stale access token dies ≤15 min.
        await refreshTokens.RevokeAllForUserAsync(userId, ct);

        logger.LogWarning("Educator {UserId} suspended by admin {Admin}", userId, User.Identity?.Name);
        return NoContent();
    }
}
