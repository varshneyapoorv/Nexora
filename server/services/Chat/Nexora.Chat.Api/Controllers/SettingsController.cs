using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Api.Auth;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;

namespace Nexora.Chat.Api.Controllers;

public sealed record ChatSettingsDto(bool DndEnabled);

/// <summary>Educator office-hours / DND toggle (M5). When on, students can't OPEN a
/// new DM to this user; existing threads keep working.</summary>
[ApiController]
[Route("api/chat/settings")]
[Authorize]
public class SettingsController(ChatDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ChatSettingsDto>> Get(CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();
        var dnd = await db.UserSettings.AsNoTracking()
            .Where(s => s.UserId == me).Select(s => s.DndEnabled).SingleOrDefaultAsync(ct);
        return new ChatSettingsDto(dnd);
    }

    [HttpPut("dnd")]
    public async Task<ActionResult<ChatSettingsDto>> SetDnd([FromBody] ChatSettingsDto body, CancellationToken ct)
    {
        var me = User.GetUserId();
        if (me == Guid.Empty) return Forbid();
        var s = await db.UserSettings.SingleOrDefaultAsync(x => x.UserId == me, ct);
        if (s is null) { s = new UserSettings { UserId = me }; db.UserSettings.Add(s); }
        s.DndEnabled = body.DndEnabled;
        await db.SaveChangesAsync(ct);
        return new ChatSettingsDto(s.DndEnabled);
    }
}
