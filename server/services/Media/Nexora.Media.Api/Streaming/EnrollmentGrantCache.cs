using System.Collections.Concurrent;

namespace Nexora.Media.Api.Streaming;

/// <summary>≤60s authz grant cache (hardened §2.3.3, S7). Generation-keyed so an
/// `Unenrolled` event invalidates a user's WHOLE course instantly (bump = every
/// cached lesson grant for that user+course misses on the next lookup) — the
/// send-side TTL alone would leave up to 60s of zombie access. In-memory is
/// correct at warm-tier single-replica scale; Redis if Media ever scales out.</summary>
public sealed class EnrollmentGrantCache
{
    private sealed record Entry(bool Enrolled, long Generation, DateTimeOffset ExpiresAt);

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<(Guid UserId, Guid CourseId), long> _generations = new();
    private readonly ConcurrentDictionary<(Guid UserId, Guid LessonId), Entry> _entries = new();

    public bool TryGet(Guid userId, Guid courseId, Guid lessonId, DateTimeOffset now, out bool enrolled)
    {
        enrolled = false;
        if (!_entries.TryGetValue((userId, lessonId), out var entry)) return false;
        if (entry.ExpiresAt < now) return false;
        if (entry.Generation != CurrentGeneration(userId, courseId)) return false; // invalidated
        enrolled = entry.Enrolled;
        return true;
    }

    /// <summary>Snapshot the generation BEFORE the enrollment lookup, then pass it to
    /// Set — if an Unenrolled bump lands during the lookup, the cached entry carries
    /// the old generation and immediately fails TryGet (closes the TOCTOU window
    /// where a stale positive could otherwise live the full TTL).</summary>
    public long CurrentGeneration(Guid userId, Guid courseId) =>
        _generations.GetValueOrDefault((userId, courseId), 0);

    public void Set(Guid userId, Guid courseId, Guid lessonId, bool enrolled, long capturedGeneration, DateTimeOffset now) =>
        _entries[(userId, lessonId)] = new Entry(enrolled, capturedGeneration, now.Add(Ttl));

    /// <summary>Called by the Unenrolled consumer (§1.7 leg 3).</summary>
    public void Invalidate(Guid userId, Guid courseId) =>
        _generations.AddOrUpdate((userId, courseId), 1, (_, gen) => gen + 1);
}
