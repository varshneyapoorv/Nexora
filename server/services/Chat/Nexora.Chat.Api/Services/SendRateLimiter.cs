using System.Collections.Concurrent;

namespace Nexora.Chat.Api.Services;

/// <summary>Per-user send throttle (SECURITY.md M4). Enforced INSIDE MessageService
/// so it covers BOTH transports — the hub can't be gated by ASP.NET rate-limiting
/// middleware (that gates the WS handshake, not each SendMessage over an open
/// socket). Fixed window, in-memory: correct at Chat's single always-on replica
/// (COST.md); move to a Redis token bucket if Chat ever scales &gt;1 (like the
/// ConnectionTracker).</summary>
public sealed class SendRateLimiter
{
    private const int MaxPerWindow = 30;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<Guid, (long WindowStartTicks, int Count)> _buckets = new();

    public bool TryAcquire(Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var updated = _buckets.AddOrUpdate(userId,
            _ => (now.Ticks, 1),
            (_, cur) =>
            {
                var start = new DateTimeOffset(cur.WindowStartTicks, TimeSpan.Zero);
                return now - start >= Window
                    ? (now.Ticks, 1)              // window elapsed → reset
                    : (cur.WindowStartTicks, cur.Count + 1);
            });
        return updated.Count <= MaxPerWindow;
    }
}
