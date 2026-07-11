using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Contracts;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Controllers;

/// <summary>Service-to-service reads. /internal/* is NOT routed by the gateway
/// (it only proxies /api/*) — internal ingress only; per-service identity at M10.</summary>
[ApiController]
[Route("internal/educators")]
public class InternalEducatorsController(NexoraIdentityDbContext db) : ControllerBase
{
    // GET /internal/educators/{userId}/payout — Payments resolves the Route
    // linked account for the transfer leg of the split (hardened §1.5).
    [HttpGet("{userId:guid}/payout")]
    public async Task<ActionResult<EducatorPayoutInfo>> Payout(Guid userId, CancellationToken ct)
    {
        var profile = await db.EducatorProfiles.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new EducatorPayoutInfo(
                p.UserId, p.RouteLinkedAccountId, p.ApprovalStatus.ToString()))
            .SingleOrDefaultAsync(ct);

        return profile is null ? NotFound() : profile;
    }
}
