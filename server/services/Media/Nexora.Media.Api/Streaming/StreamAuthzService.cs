using Microsoft.EntityFrameworkCore;
using Nexora.Media.Api.Clients;
using Nexora.Media.Domain;
using Nexora.Media.Infrastructure;

namespace Nexora.Media.Api.Streaming;

public sealed record LessonFactsResult(
    Guid CourseId, Guid CourseEducatorId, bool IsPreview, string? YouTubeVideoId, Guid? MediaAssetId);

/// <summary>The hardened-§2.2 authz chain, in order:
/// projection (primary, survives Catalog downtime) → Catalog fallback on miss →
/// preview short-circuit (NO Learning call) → cached enrollment → Learning check.</summary>
public sealed class StreamAuthzService(
    MediaDbContext db,
    CatalogStreamClient catalog,
    LearningClient learning,
    EnrollmentGrantCache cache,
    ILogger<StreamAuthzService> logger)
{
    public async Task<LessonFactsResult?> ResolveLessonAsync(Guid lessonId, CancellationToken ct)
    {
        var row = await db.LessonProjections.AsNoTracking()
            .SingleOrDefaultAsync(p => p.LessonId == lessonId, ct);
        if (row is not null)
            return new LessonFactsResult(row.CourseId, row.CourseEducatorId, row.IsPreview, row.YouTubeVideoId, row.MediaAssetId);

        // Projection miss → ONE sync fallback; result is written back so the next
        // request stays local (and playback keeps working if Catalog goes down later).
        Nexora.Contracts.LessonStreamFacts? facts;
        try
        {
            facts = await catalog.GetStreamFactsAsync(lessonId, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Catalog fallback failed for lesson {LessonId} (projection miss)", lessonId);
            return null; // no projection + no Catalog = we cannot authorize; fail closed
        }
        if (facts is null || !facts.CoursePublished) return null;

        db.LessonProjections.Add(new LessonStreamProjection
        {
            LessonId = facts.LessonId,
            CourseId = facts.CourseId,
            CourseEducatorId = facts.CourseEducatorId,
            IsPreview = facts.IsPreview,
            YouTubeVideoId = facts.YouTubeVideoId,
            MediaAssetId = facts.MediaAssetId,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // concurrent fallback won the PK race — theirs is identical
        }

        return new LessonFactsResult(facts.CourseId, facts.CourseEducatorId, facts.IsPreview, facts.YouTubeVideoId, facts.MediaAssetId);
    }

    /// <summary>Enrollment with the ≤60s generation-keyed cache (S7).</summary>
    public async Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, Guid lessonId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (cache.TryGet(userId, courseId, lessonId, now, out var cached))
            return cached;

        // Capture the generation BEFORE the lookup — a concurrent Unenrolled bump
        // then invalidates the entry we're about to write (LOW TOCTOU fix).
        var generation = cache.CurrentGeneration(userId, courseId);
        var enrolled = await learning.IsEnrolledAsync(userId, courseId, ct);
        cache.Set(userId, courseId, lessonId, enrolled, generation, now);
        return enrolled;
    }
}
