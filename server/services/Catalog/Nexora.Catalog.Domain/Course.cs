namespace Nexora.Catalog.Domain;

/// <summary>
/// A course owned by an educator (plan.md §3/§7). EducatorId is the Identity user's
/// sub; EducatorDisplayName is denormalized so public pages need no cross-service call.
/// Pure domain — no EF/Postgres types here (config lives in Infrastructure).
/// </summary>
public class Course
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = null!;
    public string Title { get; set; } = null!;
    public string? Subtitle { get; set; }
    public string? Description { get; set; }
    public string? ThumbnailUrl { get; set; }
    public string? TrailerUrl { get; set; }

    // Ownership (SECURITY.md Z2) — every mutation is checked against this.
    public Guid EducatorId { get; set; }
    public string EducatorDisplayName { get; set; } = null!;

    public decimal Price { get; set; }
    public string Currency { get; set; } = "INR";
    public CourseLevel Level { get; set; } = CourseLevel.AllLevels;

    public bool IsPublished { get; set; }
    public bool IsFeatured { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public List<Section> Sections { get; set; } = [];

    public int LessonCount => Sections.Sum(s => s.Lessons.Count);
}
