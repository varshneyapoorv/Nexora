using System.Text;
using System.Text.RegularExpressions;
using Nexora.Catalog.Domain;

namespace Nexora.Catalog.Api.Contracts;

public static partial class Mapping
{
    public static CourseCardResponse ToCard(this Course c) => new(
        c.Id, c.Slug, c.Title, c.Subtitle, c.ThumbnailUrl, c.EducatorDisplayName,
        c.Price, c.Currency, c.Level.ToString(), c.IsFeatured, c.LessonCount);

    /// <summary>includeVideoSources=false (public pages): video ids appear ONLY on
    /// preview lessons — a paid lesson's YouTube id in an anonymous response is
    /// free content (Z5-adjacent leak, fixed M6). The watch page gets non-preview
    /// sources from Media's enrollment-checked grant endpoint instead.
    /// Educators see their own course's sources (includeVideoSources=true).</summary>
    public static CourseDetailResponse ToDetail(this Course c, bool includeVideoSources = false) => new(
        c.Id, c.Slug, c.Title, c.Subtitle, c.Description, c.ThumbnailUrl, c.TrailerUrl,
        c.EducatorDisplayName, c.Price, c.Currency, c.Level.ToString(),
        c.IsPublished, c.LessonCount,
        c.Sections.OrderBy(s => s.Order)
            .Select(s => new SectionResponse(s.Id, s.Title, s.Order,
                s.Lessons.OrderBy(l => l.Order)
                    .Select(l => new LessonResponse(
                        l.Id, l.Title, l.Order, l.DurationSec, l.IsPreview,
                        includeVideoSources || l.IsPreview ? l.YouTubeVideoId : null,
                        includeVideoSources || l.IsPreview ? l.MediaAssetId : null))
                    .ToList()))
            .ToList());

    /// <summary>URL-safe slug + 24-bit random suffix backed by a unique index. A collision
    /// (astronomically unlikely at this scale) surfaces as a save failure, not silent data loss.</summary>
    public static string ToSlug(string title)
    {
        var lower = title.Trim().ToLowerInvariant();
        var slug = NonSlugChars().Replace(lower, "-").Trim('-');
        if (slug.Length > 120) slug = slug[..120].Trim('-');
        var suffix = Convert.ToHexString(Guid.NewGuid().ToByteArray())[..6].ToLowerInvariant();
        return $"{(slug.Length == 0 ? "course" : slug)}-{suffix}";
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugChars();
}
