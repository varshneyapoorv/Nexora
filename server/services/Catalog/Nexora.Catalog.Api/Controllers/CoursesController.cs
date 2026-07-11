using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nexora.Catalog.Api.Contracts;
using Nexora.Catalog.Infrastructure;

namespace Nexora.Catalog.Api.Controllers;

/// <summary>Public catalog — no auth. Only PUBLISHED courses are ever exposed here.</summary>
[ApiController]
[Route("api/catalog/courses")]
public class CoursesController(CatalogDbContext db) : ControllerBase
{
    private const int MaxPageSize = 50;

    // GET /api/catalog/courses?page=1&pageSize=20
    [HttpGet]
    public async Task<ActionResult<PagedResponse<CourseCardResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        (page, pageSize) = Normalize(page, pageSize);
        var baseQuery = db.Courses.AsNoTracking().Where(c => c.IsPublished);

        var total = await baseQuery.CountAsync(ct);
        var items = await baseQuery
            .OrderByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Include(c => c.Sections).ThenInclude(s => s.Lessons)
            .Select(c => c.ToCard())
            .ToListAsync(ct);

        return new PagedResponse<CourseCardResponse>(items, page, pageSize, total);
    }

    // GET /api/catalog/courses/featured
    [HttpGet("featured")]
    public async Task<ActionResult<List<CourseCardResponse>>> Featured(CancellationToken ct)
    {
        return await db.Courses.AsNoTracking()
            .Where(c => c.IsPublished && c.IsFeatured)
            .OrderByDescending(c => c.CreatedAt).Take(12)
            .Include(c => c.Sections).ThenInclude(s => s.Lessons)
            .Select(c => c.ToCard())
            .ToListAsync(ct);
    }

    // GET /api/catalog/courses/search?q=react
    // Postgres full-text search (plan.md §3 — NOT ILIKE). Query-time to_tsvector;
    // a stored generated tsvector + GIN index is the documented scale-up (see m3.md).
    [HttpGet("search")]
    public async Task<ActionResult<PagedResponse<CourseCardResponse>>> Search(
        [FromQuery] string q, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q))
            return new PagedResponse<CourseCardResponse>([], 1, pageSize, 0);

        (page, pageSize) = Normalize(page, pageSize);

        var baseQuery = db.Courses.AsNoTracking()
            .Where(c => c.IsPublished)
            .Where(c => EF.Functions.ToTsVector("english",
                    c.Title + " " + (c.Subtitle ?? "") + " " + (c.Description ?? ""))
                .Matches(EF.Functions.PlainToTsQuery("english", q)));

        var total = await baseQuery.CountAsync(ct);
        var items = await baseQuery
            .OrderByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Include(c => c.Sections).ThenInclude(s => s.Lessons)
            .Select(c => c.ToCard())
            .ToListAsync(ct);

        return new PagedResponse<CourseCardResponse>(items, page, pageSize, total);
    }

    // GET /api/catalog/courses/by-id/{id} — published detail by id (the watch
    // page navigates from enrollments, which carry courseId, not slug)
    [HttpGet("by-id/{id:guid}")]
    public async Task<ActionResult<CourseDetailResponse>> DetailById(Guid id, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking()
            .Include(c => c.Sections).ThenInclude(s => s.Lessons)
            .SingleOrDefaultAsync(c => c.Id == id && c.IsPublished, ct);

        return course is null ? NotFound() : course.ToDetail();
    }

    // GET /api/catalog/courses/{slug}  (published detail + curriculum)
    [HttpGet("{slug}")]
    public async Task<ActionResult<CourseDetailResponse>> Detail(string slug, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking()
            .Include(c => c.Sections).ThenInclude(s => s.Lessons)
            .SingleOrDefaultAsync(c => c.Slug == slug && c.IsPublished, ct);

        return course is null ? NotFound() : course.ToDetail();
    }

    private static (int, int) Normalize(int page, int pageSize) =>
        (Math.Max(page, 1), Math.Clamp(pageSize, 1, MaxPageSize));
}
