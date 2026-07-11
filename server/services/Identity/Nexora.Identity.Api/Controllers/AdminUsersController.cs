using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Identity.Domain;
using Nexora.Identity.Infrastructure;

namespace Nexora.Identity.Api.Controllers;

public sealed record AdminUserResponse(
    Guid Id, string Email, string DisplayName, string Role, string? EducatorStatus, DateTimeOffset CreatedAt);

/// <summary>Admin user management (M8). Read/search across all users. Role enforced
/// here AND at the gateway (`/api/auth/admin/**` → `admin` policy). Educator
/// approve/suspend lives in AdminEducatorsController.</summary>
[ApiController]
[Route("api/auth/admin/users")]
[Authorize(Roles = nameof(UserRole.Admin))]
public class AdminUsersController(NexoraIdentityDbContext db) : ControllerBase
{
    // GET /api/auth/admin/users?search=&role=Educator&page=1&pageSize=50
    [HttpGet]
    public async Task<ActionResult<List<AdminUserResponse>>> List(
        [FromQuery] string? search, [FromQuery] UserRole? role,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        var users = db.Users.AsNoTracking();
        if (role is not null)
            users = users.Where(u => u.Role == role);
        if (!string.IsNullOrWhiteSpace(search))
        {
            // Case-insensitive on Postgres (review #20) — parameterized, injection-safe.
            var term = $"%{search.Trim()}%";
            users = users.Where(u => EF.Functions.ILike(u.Email!, term) || EF.Functions.ILike(u.DisplayName, term));
        }

        // Left-join the educator profile so the row carries approval status when relevant.
        var query =
            from u in users
            join p in db.EducatorProfiles.AsNoTracking() on u.Id equals p.UserId into gp
            from p in gp.DefaultIfEmpty()
            orderby u.CreatedAt descending
            select new AdminUserResponse(
                u.Id, u.Email!, u.DisplayName, u.Role.ToString(),
                p != null ? p.ApprovalStatus.ToString() : null, u.CreatedAt);

        (page, pageSize) = (Math.Max(page, 1), Math.Clamp(pageSize, 1, 100));
        return await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct); // review #12 — paged
    }
}
