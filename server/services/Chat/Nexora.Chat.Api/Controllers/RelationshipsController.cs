using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Auth;
using Nexora.Chat.Api.Realtime;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Controllers;

/// <summary>Per-user relationship flags (block/mute/archive). Block additionally
/// removes the blocked user from the live SignalR groups of shared conversations
/// (M3) — a send-side check alone would leave a connected client still receiving.</summary>
[ApiController]
[Route("api/chat/relationships")]
[Authorize]
public class RelationshipsController(
    ChatDbContext db,
    ConnectionTracker tracker,
    IHubContext<ChatHub> hub,
    ILogger<RelationshipsController> logger) : ControllerBase
{
    // {op} not {action} — "action" is a reserved MVC route token (binds the method name).
    [HttpPost("{otherUserId:guid}/{op}")]
    public async Task<IActionResult> Set(Guid otherUserId, string op, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();
        if (otherUserId == me) return BadRequest();

        var rel = await db.Relationships.SingleOrDefaultAsync(r => r.UserId == me && r.OtherUserId == otherUserId, ct);
        if (rel is null)
        {
            rel = new UserRelationship { Id = Guid.NewGuid(), UserId = me, OtherUserId = otherUserId };
            db.Relationships.Add(rel);
        }

        switch (op.ToLowerInvariant())
        {
            case "block": rel.Blocked = true; break;
            case "unblock": rel.Blocked = false; break;
            case "mute": rel.Muted = true; break;
            case "unmute": rel.Muted = false; break;
            case "archive": rel.Archived = true; break;
            case "unarchive": rel.Archived = false; break;
            default: return NotFound();
        }
        await db.SaveChangesAsync(ct);

        if (op.Equals("block", StringComparison.OrdinalIgnoreCase))
            await SharedGroupsAsync(me, otherUserId, add: false, ct); // M3 — evict
        else if (op.Equals("unblock", StringComparison.OrdinalIgnoreCase))
            await SharedGroupsAsync(me, otherUserId, add: true, ct);  // review #18 — re-add live conns

        return NoContent();
    }

    /// <summary>Add/remove BOTH parties' live connections to/from the groups of the
    /// conversations they share. Remove on block (M3 — stop receiving); add on unblock
    /// so real-time resumes without waiting for a reconnect (review #18).</summary>
    private async Task SharedGroupsAsync(Guid me, Guid other, bool add, CancellationToken ct)
    {
        var shared = await db.Conversations.AsNoTracking()
            .Where(c => c.Participants.Any(p => p.UserId == me) && c.Participants.Any(p => p.UserId == other))
            .Select(c => c.Id).ToListAsync(ct);

        foreach (var convId in shared)
        {
            var group = ChatHub.Group(convId);
            foreach (var uid in new[] { me, other })
                foreach (var conn in tracker.ConnectionsOf(uid))
                    if (add) await hub.Groups.AddToGroupAsync(conn, group, ct);
                    else await hub.Groups.RemoveFromGroupAsync(conn, group, ct);
        }
        logger.LogInformation("{Op} {Me}↔{Other}: {N} shared conversation group(s)",
            add ? "Unblock re-add" : "Block evict", me, other, shared.Count);
    }
}
