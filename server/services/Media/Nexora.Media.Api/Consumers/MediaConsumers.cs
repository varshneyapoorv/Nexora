using MassTransit;
using Microsoft.EntityFrameworkCore;
using Nexora.Contracts;
using Nexora.Media.Api.Streaming;
using Nexora.Media.Domain;
using Nexora.Media.Infrastructure;

namespace Nexora.Media.Api.Consumers;

/// <summary>Feeds the stream-authz projection (hardened §2.2). Upsert — Catalog
/// republishes on every course publish, and at-least-once delivery duplicates are harmless.</summary>
public sealed class LessonPublishedConsumer(MediaDbContext db) : IConsumer<LessonPublished>
{
    public async Task Consume(ConsumeContext<LessonPublished> context)
    {
        var e = context.Message;
        var row = await db.LessonProjections.SingleOrDefaultAsync(
            p => p.LessonId == e.LessonId, context.CancellationToken);

        if (row is null)
        {
            db.LessonProjections.Add(new LessonStreamProjection
            {
                LessonId = e.LessonId,
                CourseId = e.CourseId,
                CourseEducatorId = e.CourseEducatorId,
                IsPreview = e.IsPreview,
                YouTubeVideoId = e.YouTubeVideoId,
                MediaAssetId = e.MediaAssetId,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }
        else
        {
            row.CourseId = e.CourseId;
            row.CourseEducatorId = e.CourseEducatorId;
            row.IsPreview = e.IsPreview;
            row.YouTubeVideoId = e.YouTubeVideoId;
            row.MediaAssetId = e.MediaAssetId;
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }

        try
        {
            await db.SaveChangesAsync(context.CancellationToken);
        }
        catch (DbUpdateException)
        {
            // concurrent upsert race — if the row exists the content is equivalent
            if (!await db.LessonProjections.AsNoTracking()
                    .AnyAsync(p => p.LessonId == e.LessonId, context.CancellationToken))
                throw;
        }
    }
}

/// <summary>Unpublish/delete: without this, a stale row keeps authorizing a
/// retired preview lesson forever (the reason LessonRetired exists).</summary>
public sealed class LessonRetiredConsumer(MediaDbContext db) : IConsumer<LessonRetired>
{
    public async Task Consume(ConsumeContext<LessonRetired> context) =>
        await db.LessonProjections
            .Where(p => p.LessonId == context.Message.LessonId)
            .ExecuteDeleteAsync(context.CancellationToken);
}

/// <summary>§1.7 leg 3: refund revokes stream access ≤ immediately (cache bump),
/// not just at the 60s TTL.</summary>
public sealed class UnenrolledStreamConsumer(
    EnrollmentGrantCache cache,
    ILogger<UnenrolledStreamConsumer> logger) : IConsumer<Unenrolled>
{
    public Task Consume(ConsumeContext<Unenrolled> context)
    {
        cache.Invalidate(context.Message.UserId, context.Message.CourseId);
        logger.LogInformation("Stream grant cache invalidated for user {UserId} / course {CourseId} (refund)",
            context.Message.UserId, context.Message.CourseId);
        return Task.CompletedTask;
    }
}

/// <summary>M7 worker's completion signal: the asset becomes streamable.
/// Idempotent + safe against re-delivery: only a still-Validated asset flips to
/// Ready, so a duplicate (or a VideoReady arriving after a manual retry) is a no-op.</summary>
public sealed class VideoReadyConsumer(MediaDbContext db, ILogger<VideoReadyConsumer> logger) : IConsumer<VideoReady>
{
    public async Task Consume(ConsumeContext<VideoReady> context)
    {
        var e = context.Message;
        var updated = await db.Assets
            .Where(a => a.Id == e.AssetId && a.Status == AssetStatus.Validated)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, AssetStatus.Ready)
                .SetProperty(a => a.HlsPlaylistKey, e.HlsPlaylistKey)
                .SetProperty(a => a.Qualities, string.Join(',', e.Qualities))
                .SetProperty(a => a.UpdatedAt, DateTimeOffset.UtcNow),
            context.CancellationToken);

        if (updated == 0)
            logger.LogWarning("VideoReady for unknown/not-validated asset {AssetId} ignored", e.AssetId);
    }
}

/// <summary>M7 worker's failure signal: mark the asset TranscodeFailed with a
/// reason (surfaced to the educator's upload status). Only a Validated asset is
/// affected — never clobbers one that already reached Ready.</summary>
public sealed class VideoTranscodeFailedConsumer(MediaDbContext db, ILogger<VideoTranscodeFailedConsumer> logger)
    : IConsumer<VideoTranscodeFailed>
{
    public async Task Consume(ConsumeContext<VideoTranscodeFailed> context)
    {
        var e = context.Message;
        var reason = e.Reason.Length > 500 ? e.Reason[..500] : e.Reason;
        var updated = await db.Assets
            .Where(a => a.Id == e.AssetId && a.Status == AssetStatus.Validated)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, AssetStatus.TranscodeFailed)
                .SetProperty(a => a.RejectReason, reason)
                .SetProperty(a => a.UpdatedAt, DateTimeOffset.UtcNow),
            context.CancellationToken);

        logger.LogError("Transcode failed for asset {AssetId}: {Reason} ({Updated} row)", e.AssetId, reason, updated);
    }
}
