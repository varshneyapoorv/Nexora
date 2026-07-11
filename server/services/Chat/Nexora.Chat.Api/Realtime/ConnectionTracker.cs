using System.Collections.Concurrent;

namespace Nexora.Chat.Api.Realtime;

/// <summary>Tracks which SignalR connections a user has (a user may have several
/// tabs/devices). Lets consumers/controllers reach a user's live connections to
/// remove them from a conversation group on block/unenroll (M3 — send-side alone
/// isn't enough), and lets the hub know if a recipient is offline (→ MessageReceived).
/// In-memory per instance; with the Redis backplane, group ops still fan out across
/// instances, and "online" is a best-effort local hint (offline-notify tolerates it).</summary>
public sealed class ConnectionTracker
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _byUser = new();

    public void Add(Guid userId, string connectionId) =>
        _byUser.GetOrAdd(userId, _ => new()).TryAdd(connectionId, 0);

    public void Remove(Guid userId, string connectionId)
    {
        if (_byUser.TryGetValue(userId, out var set))
        {
            set.TryRemove(connectionId, out _);
            if (set.IsEmpty) _byUser.TryRemove(userId, out _);
        }
    }

    public IReadOnlyCollection<string> ConnectionsOf(Guid userId) =>
        _byUser.TryGetValue(userId, out var set) ? set.Keys.ToArray() : [];

    public bool IsOnline(Guid userId) => _byUser.ContainsKey(userId);
}
