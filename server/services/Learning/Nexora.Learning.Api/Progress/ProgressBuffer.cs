using StackExchange.Redis;
using System.Collections.Concurrent;
using System.Text.Json;

namespace Nexora.Learning.Api.Progress;

public sealed record ProgressEntry(
    Guid UserId, Guid CourseId, Guid LessonId,
    int PositionSec, bool Completed, DateTimeOffset UpdatedAt);

/// <summary>The plan-§9 write buffer: progress PUTs (highest-volume write on the
/// platform) land here last-write-wins and are flushed to Postgres periodically.
/// Trade accepted: a crash loses a few seconds of resume marker — a bookmark,
/// not money — for ~10× fewer DB writes on the connection-capped free tier.</summary>
public interface IProgressBuffer
{
    Task WriteAsync(ProgressEntry entry, CancellationToken ct);
    /// <summary>Not-yet-flushed entries for one user+course (overlaid on DB reads).</summary>
    Task<IReadOnlyList<ProgressEntry>> PendingForCourseAsync(Guid userId, Guid courseId, CancellationToken ct);
    /// <summary>Removes and returns up to <paramref name="max"/> entries for the flusher.</summary>
    Task<IReadOnlyList<ProgressEntry>> DrainAsync(int max, CancellationToken ct);
}

/// <summary>One Redis hash; field = "user|course|lesson", value = json.
/// Field overwrite gives last-write-wins for free. The drain has a tiny
/// read-then-delete window in which a newer write can be lost — acceptable for
/// a resume marker (the next 5s PUT restores it); a Lua CAS isn't worth it (§4b).</summary>
public sealed class RedisProgressBuffer(IConnectionMultiplexer redis) : IProgressBuffer
{
    private const string Key = "nexora:progress:dirty";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task WriteAsync(ProgressEntry entry, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var field = Field(entry.UserId, entry.CourseId, entry.LessonId);

        // Completion is sticky even within the buffer window: a re-watch heartbeat
        // (completed=false) must not erase a completion that hasn't flushed yet.
        // Read-modify-write is non-atomic (fine at demo scale; a lost race just
        // recovers on the next full watch — the flush also ORs completion).
        if (!entry.Completed)
        {
            var existing = await db.HashGetAsync(Key, field);
            if (!existing.IsNullOrEmpty
                && JsonSerializer.Deserialize<ProgressEntry>(existing.ToString(), Json) is { Completed: true })
                entry = entry with { Completed = true };
        }

        await db.HashSetAsync(Key, field, JsonSerializer.Serialize(entry, Json));
    }

    public async Task<IReadOnlyList<ProgressEntry>> PendingForCourseAsync(Guid userId, Guid courseId, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var result = new List<ProgressEntry>();
        await foreach (var e in db.HashScanAsync(Key, $"{userId}|{courseId}|*"))
            result.Add(JsonSerializer.Deserialize<ProgressEntry>(e.Value.ToString(), Json)!);
        return result;
    }

    public async Task<IReadOnlyList<ProgressEntry>> DrainAsync(int max, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var drained = new List<ProgressEntry>();
        var fields = new List<RedisValue>();
        await foreach (var e in db.HashScanAsync(Key))
        {
            drained.Add(JsonSerializer.Deserialize<ProgressEntry>(e.Value.ToString(), Json)!);
            fields.Add(e.Name);
            if (drained.Count >= max) break;
        }
        if (fields.Count > 0)
            await db.HashDeleteAsync(Key, [.. fields]);
        return drained;
    }

    private static string Field(Guid u, Guid c, Guid l) => $"{u}|{c}|{l}";
}

/// <summary>Test double with the same semantics (also usable if Redis is ever
/// dropped locally). Registered under Testing instead of Redis.</summary>
public sealed class InMemoryProgressBuffer : IProgressBuffer
{
    private readonly ConcurrentDictionary<string, ProgressEntry> _entries = new();

    public Task WriteAsync(ProgressEntry entry, CancellationToken ct)
    {
        var key = $"{entry.UserId}|{entry.CourseId}|{entry.LessonId}";
        // Sticky completion within the buffer window (mirrors the Redis impl).
        if (!entry.Completed && _entries.TryGetValue(key, out var prev) && prev.Completed)
            entry = entry with { Completed = true };
        _entries[key] = entry;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ProgressEntry>> PendingForCourseAsync(Guid userId, Guid courseId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProgressEntry>>(
            [.. _entries.Values.Where(e => e.UserId == userId && e.CourseId == courseId)]);

    public Task<IReadOnlyList<ProgressEntry>> DrainAsync(int max, CancellationToken ct)
    {
        var drained = new List<ProgressEntry>();
        foreach (var key in _entries.Keys.Take(max))
            if (_entries.TryRemove(key, out var entry))
                drained.Add(entry);
        return Task.FromResult<IReadOnlyList<ProgressEntry>>(drained);
    }
}
