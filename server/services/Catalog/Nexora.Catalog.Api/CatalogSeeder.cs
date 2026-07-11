using Microsoft.EntityFrameworkCore;
using Nexora.Catalog.Domain;
using Nexora.Catalog.Infrastructure;

namespace Nexora.Catalog.Api;

/// <summary>
/// Idempotent demo seed: ≥3 published courses × ≥5 lessons using public YouTube
/// content (plan.md §10 — no self-hosted content required for breadth). Owned by
/// a fixed "Nexora Academy" educator id; these are browse/preview demo courses,
/// not tied to a real Identity login. The one real-HLS course is wired in M6/M7.
/// </summary>
public static class CatalogSeeder
{
    // Deterministic demo educator (not a real Identity account — display name is denormalized).
    private static readonly Guid SeedEducatorId = Guid.Parse("00000000-0000-0000-0000-00000000ed11");
    private const string SeedEducator = "Nexora Academy";

    public static async Task SeedAsync(CatalogDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Courses.AnyAsync(ct)) return; // idempotent

        db.Courses.AddRange(
            Course("Modern HTML & CSS from Scratch", "html-css",
                "Build responsive, accessible websites with semantic HTML5 and modern CSS.",
                "https://i.ytimg.com/vi/G3e-cpL7ofc/hqdefault.jpg", 499m, CourseLevel.Beginner, featured: true,
                ("Getting Started", [
                    ("What is HTML?", 720, true,  "UB1O30fR-EE"),
                    ("Your First Web Page", 900, true, "kUMe1FH4CHE"),
                    ("Semantic HTML", 840, false, "kGW8Al_cga4"),
                ]),
                ("Styling with CSS", [
                    ("CSS Fundamentals", 1100, false, "1PnVor36_40"),
                    ("Flexbox Deep Dive", 1500, false, "fYq5PXgSsbE"),
                    ("CSS Grid Layout", 1600, false, "EFafSYg-PkI"),
                ])),

            Course("JavaScript Essentials", "javascript-essentials",
                "Master the language of the web: variables, functions, DOM, async, and ES modules.",
                "https://i.ytimg.com/vi/W6NZfCO5SIk/hqdefault.jpg", 799m, CourseLevel.Intermediate, featured: true,
                ("Language Basics", [
                    ("Variables & Types", 800, true, "W6NZfCO5SIk"),
                    ("Functions & Scope", 950, false, "N8ap4k_1QEQ"),
                    ("Arrays & Objects", 1000, false, "R8rmfD9Y5-c"),
                ]),
                ("The Browser & Async", [
                    ("The DOM", 1200, false, "0ik6X4DJKCc"),
                    ("Events", 900, false, "e57ReoUn6kM"),
                    ("Promises & async/await", 1400, false, "DHvZLI7Db8E"),
                ])),

            Course("React 19 for Beginners", "react-19-beginners",
                "Build modern UIs with React 19 — components, hooks, state, and data fetching.",
                "https://i.ytimg.com/vi/SqcY0GlETPk/hqdefault.jpg", 1299m, CourseLevel.Intermediate, featured: false,
                ("React Foundations", [
                    ("Why React?", 700, true, "Tn6-PIqc4UM"),
                    ("Components & JSX", 1100, false, "SqcY0GlETPk"),
                    ("Props & State", 1250, false, "35lXWvCuM8o"),
                ]),
                ("Hooks & Data", [
                    ("useState & useEffect", 1500, false, "0ZJgIjIuY7U"),
                    ("Fetching Data", 1300, false, "00lxm_doFYw"),
                    ("Building a Real App", 1800, false, "bMknfKXIFA8"),
                ])));

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Catalog seeded: {Courses} demo courses", 3);
    }

    private static Course Course(
        string title, string slugBase, string description, string thumb,
        decimal price, CourseLevel level, bool featured,
        params (string Title, (string Title, int Dur, bool Preview, string Yt)[] Lessons)[] sections)
    {
        var courseId = Guid.NewGuid();
        var order = 0;
        return new Course
        {
            Id = courseId,
            Slug = $"{slugBase}-{Convert.ToHexString(courseId.ToByteArray())[..6].ToLowerInvariant()}",
            Title = title,
            Subtitle = description[..Math.Min(description.Length, 120)],
            Description = description,
            ThumbnailUrl = thumb,
            EducatorId = SeedEducatorId,
            EducatorDisplayName = SeedEducator,
            Price = price,
            Currency = "INR",
            Level = level,
            IsPublished = true,
            IsFeatured = featured,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            Sections = sections.Select(sec => new Section
            {
                Id = Guid.NewGuid(),
                CourseId = courseId,
                Title = sec.Title,
                Order = order++,
                Lessons = sec.Lessons.Select((l, i) => new Lesson
                {
                    Id = Guid.NewGuid(),
                    Title = l.Title,
                    Order = i,
                    DurationSec = l.Dur,
                    IsPreview = l.Preview,
                    YouTubeVideoId = l.Yt,
                }).ToList(),
            }).ToList(),
        };
    }
}
