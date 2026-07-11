using Microsoft.EntityFrameworkCore;
using Nexora.Learning.Domain;
using Nexora.Learning.Infrastructure;

namespace Nexora.Learning.Api.Progress;

/// <summary>Flushes the Redis buffer to learning-db every ~15s (plan §9).
/// Upserts are last-write-wins on UpdatedAt so a late flush never regresses a
/// newer row. Learning is warm-tier (COST.md §3) so the loop is always alive.</summary>
public sealed class ProgressFlushService(
    IServiceScopeFactory scopes,
    ILogger<ProgressFlushService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
    private const int BatchSize = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, stoppingToken);
                using var scope = scopes.CreateScope();
                var buffer = scope.ServiceProvider.GetRequiredService<IProgressBuffer>();
                var db = scope.ServiceProvider.GetRequiredService<LearningDbContext>();
                await FlushOnceAsync(buffer, db, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Progress flush failed; entries stay buffered until the next sweep.");
            }
        }
    }

    /// <summary>One flush pass — public+static so tests drive it deterministically.</summary>
    public static async Task FlushOnceAsync(IProgressBuffer buffer, LearningDbContext db, CancellationToken ct)
    {
        var entries = await buffer.DrainAsync(BatchSize, ct);
        if (entries.Count == 0) return;

        foreach (var entry in entries)
        {
            var row = await db.LessonProgress.SingleOrDefaultAsync(
                p => p.UserId == entry.UserId && p.LessonId == entry.LessonId, ct);
            if (row is null)
            {
                db.LessonProgress.Add(new LessonProgress
                {
                    Id = Guid.NewGuid(),
                    UserId = entry.UserId,
                    CourseId = entry.CourseId,
                    LessonId = entry.LessonId,
                    PositionSec = entry.PositionSec,
                    Completed = entry.Completed,
                    UpdatedAt = entry.UpdatedAt,
                });
            }
            else if (entry.UpdatedAt >= row.UpdatedAt)
            {
                row.PositionSec = entry.PositionSec;
                row.Completed = row.Completed || entry.Completed; // completion never un-completes
                row.UpdatedAt = entry.UpdatedAt;
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Unique (UserId, LessonId) race with a concurrent flush/insert —
            // drop this batch's conflicting inserts; the marker returns on the next PUT.
            db.ChangeTracker.Clear();
        }
    }
}
