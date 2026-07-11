using FluentValidation;
using Nexora.Catalog.Domain;

namespace Nexora.Catalog.Api.Contracts;

// ── Public read responses ───────────────────────────────────────────────────

public sealed record CourseCardResponse(
    Guid Id, string Slug, string Title, string? Subtitle, string? ThumbnailUrl,
    string EducatorDisplayName, decimal Price, string Currency, string Level,
    bool IsFeatured, int LessonCount);

public sealed record LessonResponse(
    Guid Id, string Title, int Order, int DurationSec, bool IsPreview,
    string? YouTubeVideoId, Guid? MediaAssetId);

public sealed record SectionResponse(Guid Id, string Title, int Order, List<LessonResponse> Lessons);

// Note: the educator's Identity subject id (Course.EducatorId) is intentionally NOT
// exposed here — a public, anonymous endpoint should not leak internal cross-service ids.
public sealed record CourseDetailResponse(
    Guid Id, string Slug, string Title, string? Subtitle, string? Description,
    string? ThumbnailUrl, string? TrailerUrl, string EducatorDisplayName,
    decimal Price, string Currency, string Level, bool IsPublished, int LessonCount,
    List<SectionResponse> Sections);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

// ── Write requests (server-owned fields — EducatorId, IsPublished, slug — are
//    NEVER bound from the client; api-design-rules) ─────────────────────────

public sealed record CreateCourseRequest(
    string Title, string? Subtitle, string? Description, string? ThumbnailUrl,
    string? TrailerUrl, decimal Price, string? Currency, CourseLevel Level);

public sealed record UpdateCourseRequest(
    string Title, string? Subtitle, string? Description, string? ThumbnailUrl,
    string? TrailerUrl, decimal Price, string? Currency, CourseLevel Level);

public sealed record CreateSectionRequest(string Title, int Order);

public sealed record CreateLessonRequest(
    string Title, int Order, int DurationSec, bool IsPreview,
    string? YouTubeVideoId, Guid? MediaAssetId);

// ── Validators ──────────────────────────────────────────────────────────────

public sealed class CreateCourseRequestValidator : AbstractValidator<CreateCourseRequest>
{
    public CreateCourseRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MinimumLength(3).MaximumLength(200);
        RuleFor(x => x.Subtitle).MaximumLength(300);
        RuleFor(x => x.Description).MaximumLength(8000);
        RuleFor(x => x.ThumbnailUrl).Must(UrlRules.BeHttps!).When(x => x.ThumbnailUrl is not null)
            .WithMessage(UrlRules.Message);
        RuleFor(x => x.TrailerUrl).Must(UrlRules.BeHttps!).When(x => x.TrailerUrl is not null)
            .WithMessage(UrlRules.Message);
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).LessThanOrEqualTo(1_000_000)
            .PrecisionScale(10, 2, ignoreTrailingZeros: true); // whole paise only — Payments converts exactly
        RuleFor(x => x.Currency).Length(3).When(x => x.Currency is not null);
    }
}

public sealed class UpdateCourseRequestValidator : AbstractValidator<UpdateCourseRequest>
{
    public UpdateCourseRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MinimumLength(3).MaximumLength(200);
        RuleFor(x => x.ThumbnailUrl).Must(UrlRules.BeHttps!).When(x => x.ThumbnailUrl is not null)
            .WithMessage(UrlRules.Message);
        RuleFor(x => x.TrailerUrl).Must(UrlRules.BeHttps!).When(x => x.TrailerUrl is not null)
            .WithMessage(UrlRules.Message);
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0).LessThanOrEqualTo(1_000_000)
            .PrecisionScale(10, 2, ignoreTrailingZeros: true); // whole paise only — Payments converts exactly
        RuleFor(x => x.Currency).Length(3).When(x => x.Currency is not null);
    }
}

/// <summary>Educator-supplied URLs render in anonymous users' browsers (img src,
/// future trailer embed) — only absolute https is storable (SECURITY.md Z1/C-class).</summary>
internal static class UrlRules
{
    public const string Message = "Must be an absolute https:// URL.";

    public static bool BeHttps(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && url.Length <= 2000;
}

public sealed class CreateSectionRequestValidator : AbstractValidator<CreateSectionRequest>
{
    public CreateSectionRequestValidator() =>
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
}

public sealed class CreateLessonRequestValidator : AbstractValidator<CreateLessonRequest>
{
    public CreateLessonRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DurationSec).GreaterThanOrEqualTo(0);
        RuleFor(x => x.YouTubeVideoId).MaximumLength(20);
        // Exactly one video source (or neither, for a not-yet-uploaded lesson).
        RuleFor(x => x)
            .Must(x => !(x.YouTubeVideoId is not null && x.MediaAssetId is not null))
            .WithMessage("A lesson has either a YouTubeVideoId or a MediaAssetId, not both.");
    }
}
