using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Contracts;
using Nexora.Media.Infrastructure;

namespace Nexora.Media.Api.Controllers;

/// <summary>Service-to-service reads (X-Internal-Token enforced in Program).
/// /internal/* is NOT gateway-routed. Catalog calls this at lesson attach to
/// confirm the educator owns the asset they're referencing (Z2).</summary>
[ApiController]
[Route("internal/assets")]
public class InternalAssetsController(MediaDbContext db) : ControllerBase
{
    // GET /internal/assets/{id} — owner + status of a video asset
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MediaAssetInfo>> Get(Guid id, CancellationToken ct)
    {
        var asset = await db.Assets.AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new MediaAssetInfo(a.Id, a.EducatorId, a.Status.ToString()))
            .SingleOrDefaultAsync(ct);

        return asset is null ? NotFound() : asset;
    }
}
