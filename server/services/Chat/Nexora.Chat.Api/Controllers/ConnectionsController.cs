using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Auth;
using Nexora.Chat.Api.Services;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Controllers;

public sealed record CreateConnectionRequest(Guid ToUserId, Guid CourseId);
public sealed record ConnectionDto(Guid Id, Guid FromUserId, Guid ToUserId, Guid CourseId, string Status, DateTimeOffset CreatedAt);

/// <summary>Student↔student connection requests (plan §9b): a DM needs a shared
/// course AND an accepted request. All checks are server-side against the read model.</summary>
[ApiController]
[Route("api/chat/connections")]
[Authorize]
public class ConnectionsController(
    ChatDbContext db,
    ChatAuthorizer authorizer,
    ConversationService conversations,
    SendRateLimiter rateLimiter) : ControllerBase
{
    private const int MaxOpenPending = 50;

    // POST /api/chat/connections { toUserId, courseId } — request to connect
    [HttpPost]
    public async Task<ActionResult<ConnectionDto>> Request(CreateConnectionRequest req, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();
        if (req.ToUserId == me) return Conflict(new ProblemDetails { Title = "You can't connect with yourself." });

        // Anti-spam (review #5): per-user rate limit + a cap on open outgoing requests.
        if (!rateLimiter.TryAcquire(me))
            return Problem(statusCode: 429, title: "You're sending requests too fast — slow down.");
        if (await db.ConnectionRequests.CountAsync(r => r.FromUserId == me && r.Status == ConnectionStatus.Pending, ct) >= MaxOpenPending)
            return Problem(statusCode: 429, title: "You have too many pending requests.");

        // Both must currently be enrolled in the shared course (read model).
        var iAmIn = await db.EnrollmentProjections.AsNoTracking().AnyAsync(e => e.UserId == me && e.CourseId == req.CourseId, ct);
        var theyAreIn = await db.EnrollmentProjections.AsNoTracking().AnyAsync(e => e.UserId == req.ToUserId && e.CourseId == req.CourseId, ct);
        if (!iAmIn || !theyAreIn)
            return Problem(statusCode: 403, title: "You can only connect with students in a course you share.");

        if (await authorizer.IsBlockedBetweenAsync(me, req.ToUserId, ct))
            return Problem(statusCode: 403, title: "You can't connect with this person.");

        // Reuse only a LIVE request (Pending/Accepted) either direction — a Rejected
        // row must NOT be returned as-is (that deadlocked the pair forever, review #6).
        var live = await db.ConnectionRequests.FirstOrDefaultAsync(
            r => r.Status != ConnectionStatus.Rejected &&
                 ((r.FromUserId == me && r.ToUserId == req.ToUserId) || (r.FromUserId == req.ToUserId && r.ToUserId == me)), ct);
        if (live is not null) return ToDto(live);

        // Supersede any stale Rejected rows between the pair so a fresh request can be made.
        var rejected = await db.ConnectionRequests
            .Where(r => r.Status == ConnectionStatus.Rejected &&
                        ((r.FromUserId == me && r.ToUserId == req.ToUserId) || (r.FromUserId == req.ToUserId && r.ToUserId == me)))
            .ToListAsync(ct);
        db.ConnectionRequests.RemoveRange(rejected);

        var cr = new ConnectionRequest
        {
            Id = Guid.NewGuid(), FromUserId = me, ToUserId = req.ToUserId, CourseId = req.CourseId,
            Status = ConnectionStatus.Pending, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ConnectionRequests.Add(cr);
        await db.SaveChangesAsync(ct);
        return ToDto(cr);
    }

    // GET /api/chat/connections — my incoming + outgoing pending
    [HttpGet]
    public async Task<ActionResult<List<ConnectionDto>>> Mine(CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();
        return await db.ConnectionRequests.AsNoTracking()
            .Where(r => (r.FromUserId == me || r.ToUserId == me) && r.Status == ConnectionStatus.Pending)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new ConnectionDto(r.Id, r.FromUserId, r.ToUserId, r.CourseId, r.Status.ToString(), r.CreatedAt))
            .ToListAsync(ct);
    }

    // POST /api/chat/connections/{id}/accept — only the recipient; creates the thread
    [HttpPost("{id:guid}/accept")]
    public async Task<ActionResult<ConnectionDto>> Accept(Guid id, CancellationToken ct)
    {
        var me = User.GetUserId();
        var cr = await db.ConnectionRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (cr is null || cr.ToUserId != me) return NotFound(); // only the addressee can accept
        if (cr.Status != ConnectionStatus.Pending) return Conflict(new ProblemDetails { Title = "Request is not pending." });

        cr.Status = ConnectionStatus.Accepted;
        await db.SaveChangesAsync(ct);
        await conversations.OpenStudentStudentAsync(cr.FromUserId, cr.ToUserId, cr.CourseId, ct);
        return ToDto(cr);
    }

    // POST /api/chat/connections/{id}/reject — only the recipient
    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct)
    {
        var me = User.GetUserId();
        var cr = await db.ConnectionRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (cr is null || cr.ToUserId != me) return NotFound();
        cr.Status = ConnectionStatus.Rejected;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static ConnectionDto ToDto(ConnectionRequest r) =>
        new(r.Id, r.FromUserId, r.ToUserId, r.CourseId, r.Status.ToString(), r.CreatedAt);
}
