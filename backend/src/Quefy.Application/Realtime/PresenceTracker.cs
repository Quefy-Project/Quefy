using System.Collections.Concurrent;

namespace Quefy.Application.Realtime;

/// <summary>
/// In-memory presence: which users have a live realtime connection to which room. A lease-style
/// "last seen" timestamp survives short disconnects (phones locking their screen), so Fair Skip counts
/// people who are at the party, not only people staring at the app.
/// </summary>
public sealed class PresenceTracker(TimeProvider clock)
{
    private sealed class UserPresence
    {
        public readonly HashSet<string> Connections = [];
        public DateTimeOffset LastSeen;
    }

    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, UserPresence>> _rooms = new();
    private readonly ConcurrentDictionary<string, (Guid RoomId, Guid UserId)> _connections = new();

    /// <summary>Registers a connection; returns true when the user just came online.</summary>
    public bool Connect(Guid roomId, Guid userId, string connectionId)
    {
        var users = _rooms.GetOrAdd(roomId, _ => new());
        var presence = users.GetOrAdd(userId, _ => new UserPresence());
        _connections[connectionId] = (roomId, userId);
        lock (presence)
        {
            var wasOffline = presence.Connections.Count == 0;
            presence.Connections.Add(connectionId);
            presence.LastSeen = clock.GetUtcNow();
            return wasOffline;
        }
    }

    /// <summary>Drops a connection; returns the room when the user went offline there.</summary>
    public (Guid RoomId, Guid UserId)? Disconnect(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var entry) ||
            !_rooms.TryGetValue(entry.RoomId, out var users) ||
            !users.TryGetValue(entry.UserId, out var presence))
        {
            return null;
        }

        lock (presence)
        {
            presence.Connections.Remove(connectionId);
            presence.LastSeen = clock.GetUtcNow();
            return presence.Connections.Count == 0 ? entry : null;
        }
    }

    /// <summary>Drops the user's presence in the room; returns the connection ids that were attached to it.</summary>
    public IReadOnlyList<string> Forget(Guid roomId, Guid userId)
    {
        if (_rooms.TryGetValue(roomId, out var users) && users.TryRemove(userId, out var presence))
        {
            lock (presence)
            {
                var ids = presence.Connections.ToList();
                foreach (var id in ids)
                {
                    _connections.TryRemove(id, out _);
                }

                return ids;
            }
        }

        return [];
    }

    public IReadOnlySet<Guid> OnlineUsers(Guid roomId)
    {
        if (!_rooms.TryGetValue(roomId, out var users))
        {
            return new HashSet<Guid>();
        }

        return users.Where(u => { lock (u.Value) { return u.Value.Connections.Count > 0; } }).Select(u => u.Key).ToHashSet();
    }

    /// <summary>Online now, or seen within <paramref name="window"/>.</summary>
    public IReadOnlySet<Guid> RecentUsers(Guid roomId, TimeSpan window)
    {
        if (!_rooms.TryGetValue(roomId, out var users))
        {
            return new HashSet<Guid>();
        }

        var since = clock.GetUtcNow() - window;
        return users.Where(u => { lock (u.Value) { return u.Value.Connections.Count > 0 || u.Value.LastSeen >= since; } })
            .Select(u => u.Key)
            .ToHashSet();
    }

    public IEnumerable<(Guid RoomId, Guid UserId)> AllOnline() =>
        _rooms.SelectMany(r => r.Value.Where(u => { lock (u.Value) { return u.Value.Connections.Count > 0; } }).Select(u => (r.Key, u.Key)));

    public int OnlineCount => _connections.Count;

    public int RoomsWithPresence => _rooms.Count(r => !r.Value.IsEmpty);
}
