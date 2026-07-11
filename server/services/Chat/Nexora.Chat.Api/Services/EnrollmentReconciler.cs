using Microsoft.EntityFrameworkCore;
using Nexora.Chat.Domain;
using Nexora.Chat.Infrastructure;
using Nexora.Contracts;

namespace Nexora.Chat.Api.Services;

/// <summary>Learning internal read (X-Internal-Token attached in Program). Virtual for tests.</summary>
public class LearningEnrollmentClient(HttpClient http)
{
    public virtual async Task<IReadOnlyList<EnrollmentSnapshotItem>> SnapshotAsync(CancellationToken ct)
    {
        var res = await http.GetAsync("internal/enrollments/snapshot", ct);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<List<EnrollmentSnapshotItem>>(ct) ?? [];
    }
}

/// <summary>Closes the M2 gap: the enrollment read-model is event-fed, but events can
/// be lost/delayed. This periodically diffs the projection against Learning's
/// authoritative snapshot and repairs drift — deleting rows Learning no longer has
/// (a removed user chatting) and adding/fixing rows it does. The staleness bound is
/// the sweep interval; a lost `Unenrolled` self-corrects within one cycle.</summary>
public sealed class EnrollmentReconciler(
    IServiceScopeFactory scopes,
    ILogger<EnrollmentReconciler> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small initial delay so startup isn't contended.
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
                var learning = scope.ServiceProvider.GetRequiredService<LearningEnrollmentClient>();
                var snapshot = await learning.SnapshotAsync(stoppingToken);
                // Operator signal when the delete-backstop self-disables (review #15):
                // an empty or cap-truncated snapshot means M2 degrades to events-only.
                if (snapshot.Count == 0 || snapshot.Count >= SnapshotCap)
                    logger.LogWarning("Reconcile delete-backstop SKIPPED this cycle (snapshot count {Count}; cap {Cap}) — read-model self-correction is events-only until it clears",
                        snapshot.Count, SnapshotCap);
                var (added, removed) = await ReconcileAsync(db, snapshot, stoppingToken);
                if (added + removed > 0)
                    logger.LogInformation("Enrollment reconcile: +{Added} -{Removed} drift corrected", added, removed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Enrollment reconcile sweep failed; retrying next interval");
            }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Matches the Learning snapshot endpoint's cap. A snapshot AT the cap
    /// may be truncated, so we can't treat "absent from snapshot" as authoritative —
    /// deletes are skipped in that case (adds/fixes still run). Paging is the scale-up.</summary>
    public const int SnapshotCap = 10000;

    /// <summary>One reconcile pass — public/static so tests drive it deterministically.
    /// Returns (added, removed). Truth = the Learning snapshot.
    ///
    /// DELETE SAFETY: the delete phase only runs when the snapshot is trustworthy as
    /// a COMPLETE set — never on an empty response (a Learning blip would otherwise
    /// wipe every projection row → mass chat-access loss) and never when it may be
    /// truncated at the cap. When deletes are skipped, the live `Unenrolled` event is
    /// still the primary revocation path; the reconciler just can't backstop it that
    /// cycle. Adds/fixes always run (safe — they only grant access Learning confirms).</summary>
    public static async Task<(int Added, int Removed)> ReconcileAsync(
        ChatDbContext db, IReadOnlyList<EnrollmentSnapshotItem> snapshot, CancellationToken ct)
    {
        // Membership (for the DELETE decision) uses EVERY snapshot row. Educator
        // truth (for add/drift-repair) uses only rows with a KNOWN educator — a
        // Guid.Empty educator (e.g. a pre-M10 enrollment the migration defaulted to
        // zero) is "member, educator unknown": it must not be deleted, and must
        // never overwrite Chat's correct value with zero (which would break S↔E authz).
        var members = snapshot.Select(s => (s.UserId, s.CourseId)).ToHashSet();
        var educatorTruth = snapshot
            .Where(s => s.EducatorId != Guid.Empty)
            .GroupBy(s => (s.UserId, s.CourseId))
            .ToDictionary(g => g.Key, g => g.First().EducatorId);

        var rows = await db.EnrollmentProjections.ToListAsync(ct);
        var have = rows.Select(r => (r.UserId, r.CourseId)).ToHashSet();

        var deletesTrustworthy = snapshot.Count > 0 && snapshot.Count < SnapshotCap;

        var removed = 0;
        foreach (var row in rows)
        {
            var key = (row.UserId, row.CourseId);
            if (!members.Contains(key))
            {
                if (deletesTrustworthy)
                {
                    db.EnrollmentProjections.Remove(row); // Learning dropped it → stale (M2)
                    removed++;
                }
            }
            else if (educatorTruth.TryGetValue(key, out var edu) && row.EducatorId != edu)
            {
                row.EducatorId = edu; // repair drift — only ever to a REAL educator, never to zero
                row.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        var added = 0;
        foreach (var (key, educatorId) in educatorTruth) // only add rows whose educator we know
        {
            if (!have.Contains(key))
            {
                db.EnrollmentProjections.Add(new EnrollmentProjection
                {
                    Id = Guid.NewGuid(), UserId = key.UserId, CourseId = key.CourseId,
                    EducatorId = educatorId, UpdatedAt = DateTimeOffset.UtcNow,
                });
                added++;
            }
        }

        await db.SaveChangesAsync(ct);
        return (added, removed);
    }
}
