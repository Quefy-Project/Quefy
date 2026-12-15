using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Realtime;
using Quefy.Domain.Common;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Rooms;

/// <summary>Room-scoped authorization: membership and role checks used by every room operation.</summary>
public sealed class RoomAccess(IAppDbContext db)
{
    /// <summary>Loads the caller's membership (tracked) or throws 404 / 403.</summary>
    public async Task<RoomMember> RequireMemberAsync(Guid roomId, Guid userId, CancellationToken ct, RoomRole minRole = RoomRole.Guest)
    {
        var member = await db.RoomMembers.FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        if (member is null)
        {
            var exists = await db.Rooms.AnyAsync(r => r.Id == roomId, ct);
            throw new QuefyException(exists ? Errors.NotRoomMember : Errors.RoomNotFound);
        }

        if (member.IsBanned)
        {
            throw new QuefyException(Errors.BannedFromRoom);
        }

        if (member.LeftAt is not null)
        {
            throw new QuefyException(Errors.NotRoomMember, "You left this room. Join again to continue.");
        }

        if (member.Role < minRole)
        {
            throw new QuefyException(minRole == RoomRole.Host ? Errors.OwnerOnly : Errors.HostOnly);
        }

        return member;
    }

    /// <summary>Read-only access for current and former members (also after they left or the party ended); banned is still refused.</summary>
    public async Task RequireViewerAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        var member = await db.RoomMembers.AsNoTracking().FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        if (member is null)
        {
            var exists = await db.Rooms.AnyAsync(r => r.Id == roomId, ct);
            throw new QuefyException(exists ? Errors.NotRoomMember : Errors.RoomNotFound);
        }

        if (member.IsBanned)
        {
            throw new QuefyException(Errors.BannedFromRoom);
        }
    }

    /// <summary>Loads a room (tracked) and the caller's membership after the room lock was taken.</summary>
    public async Task<(Room Room, RoomMember Member)> RequireActiveRoomAsync(Guid roomId, Guid userId, CancellationToken ct, RoomRole minRole = RoomRole.Guest)
    {
        var member = await RequireMemberAsync(roomId, userId, ct, minRole);
        var room = await db.Rooms.FirstAsync(r => r.Id == roomId, ct);
        room.EnsureActive();
        return (room, member);
    }
}

/// <summary>Counts active listeners for Fair Skip: online now, or seen within the presence window.</summary>
public sealed class ListenerCounter(IAppDbContext db, PresenceTracker presence, IOptions<PlaybackOptions> options, TimeProvider clock)
{
    public async Task<IReadOnlySet<Guid>> ActiveListenersAsync(Guid roomId, CancellationToken ct)
    {
        var window = TimeSpan.FromMinutes(options.Value.PresenceWindowMinutes);
        var since = clock.GetUtcNow() - window;
        var recentInDb = await db.RoomMembers
            .Where(m => m.RoomId == roomId && m.LeftAt == null && !m.IsBanned && m.LastActiveAt >= since)
            .Select(m => m.UserId)
            .ToListAsync(ct);

        var set = new HashSet<Guid>(recentInDb);
        set.UnionWith(presence.RecentUsers(roomId, window));
        set.Remove(Ids.DjUserId);
        return set;
    }
}
