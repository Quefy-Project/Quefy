using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Quefy.Domain.Queue;
using Quefy.Api.Infrastructure;
using Quefy.Application.Abstractions;
using Quefy.Application.Contracts;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;

namespace Quefy.Api.Hubs;

/// <summary>
/// Realtime channel for room members (/hubs/room). Clients call <see cref="JoinRoom"/> after every
/// (re)connect and receive a full snapshot; afterwards the server pushes versioned events:
/// room · queue · playback · members · vibe · ended · notice.
/// </summary>
[Authorize]
public sealed class RoomHub(
    PresenceTracker presence,
    RoomAccess access,
    RoomReadModel read,
    RoomBroadcaster broadcaster,
    IAppDbContext db,
    TimeProvider clock) : Hub
{
    private const string RoomKey = "roomId";
    private const string PersonKey = "person";
    private const string ThrottleKey = "reactionTimes";
    private const int MaxReactions = 8;
    private static readonly TimeSpan ReactionWindow = TimeSpan.FromSeconds(3);

    public static string Group(Guid roomId) => $"room:{roomId:N}";

    public async Task<RoomSnapshotDto> JoinRoom(Guid roomId)
    {
        var userId = Context.User!.UserId();
        var member = await access.RequireMemberAsync(roomId, userId, Context.ConnectionAborted);

        if (Context.Items.TryGetValue(RoomKey, out var current) && current is Guid previous && previous != roomId)
        {
            await LeaveCurrentAsync(previous);
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(roomId));
        Context.Items[RoomKey] = roomId;
        Context.Items[PersonKey] = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new PersonDto(u.Id, u.DisplayName, u.AvatarColor)).FirstAsync(Context.ConnectionAborted);
        member.Touch(clock.GetUtcNow());
        await db.SaveChangesAsync(Context.ConnectionAborted);

        if (presence.Connect(roomId, userId, Context.ConnectionId))
        {
            broadcaster.Publish(roomId, RoomParts.Members | RoomParts.Playback);
        }

        return await read.GetSnapshotAsync(roomId, userId, Context.ConnectionAborted);
    }

    /// <summary>Live reaction (heart, fire, clap, party, wow): broadcast to the room, never stored. Excess is dropped silently.</summary>
    public async Task React(Guid roomId, string kind)
    {
        var normalized = ReactionKinds.Normalize(kind) ?? throw new HubException("Unknown reaction. validation_failed");
        if (!Context.Items.TryGetValue(RoomKey, out var current) || current is not Guid id || id != roomId
            || Context.Items[PersonKey] is not PersonDto person)
        {
            throw new HubException("Join the room first. not_room_member");
        }

        var now = clock.GetUtcNow();
        var times = Context.Items.TryGetValue(ThrottleKey, out var t) && t is Queue<DateTimeOffset> q ? q : new Queue<DateTimeOffset>();
        Context.Items[ThrottleKey] = times;
        while (times.Count > 0 && now - times.Peek() > ReactionWindow)
        {
            times.Dequeue();
        }

        if (times.Count >= MaxReactions)
        {
            return;
        }

        times.Enqueue(now);
        var itemId = await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == roomId && i.Status == QueueItemStatus.Playing)
            .Select(i => (Guid?)i.Id).FirstOrDefaultAsync(Context.ConnectionAborted);
        await Clients.Group(Group(roomId)).SendAsync("reaction", new ReactionDto(roomId, normalized, person, itemId, now), Context.ConnectionAborted);
    }

    public async Task LeaveRoom(Guid roomId)
    {
        if (Context.Items.TryGetValue(RoomKey, out var current) && current is Guid id && id == roomId)
        {
            await LeaveCurrentAsync(roomId);
        }
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (presence.Disconnect(Context.ConnectionId) is { } wentOffline)
        {
            broadcaster.Publish(wentOffline.RoomId, RoomParts.Members | RoomParts.Playback);
        }

        return base.OnDisconnectedAsync(exception);
    }

    private async Task LeaveCurrentAsync(Guid roomId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(roomId));
        Context.Items.Remove(RoomKey);
        if (presence.Disconnect(Context.ConnectionId) is not null)
        {
            broadcaster.Publish(roomId, RoomParts.Members | RoomParts.Playback);
        }
    }
}

public sealed class SignalRRoomNotifier(IHubContext<RoomHub> hub) : IRoomNotifier
{
    private IClientProxy Room(Guid roomId) => hub.Clients.Group(RoomHub.Group(roomId));

    public Task QueueChangedAsync(Guid roomId, QueueDto queue) => Room(roomId).SendAsync("queue", queue);

    public Task PlaybackChangedAsync(Guid roomId, PlaybackDto playback) => Room(roomId).SendAsync("playback", playback);

    public Task MembersChangedAsync(Guid roomId, MembersDto members) => Room(roomId).SendAsync("members", members);

    public Task RoomChangedAsync(Guid roomId, RoomDto room) => Room(roomId).SendAsync("room", room);

    public Task VibeChangedAsync(Guid roomId, VibeStateDto vibe) => Room(roomId).SendAsync("vibe", vibe);

    public Task RoomEndedAsync(Guid roomId) => Room(roomId).SendAsync("ended", new { roomId });

    public Task RemoveFromRoomAsync(Guid roomId, IEnumerable<string> connectionIds) =>
        Task.WhenAll(connectionIds.Select(id => hub.Groups.RemoveFromGroupAsync(id, RoomHub.Group(roomId))));

    public Task NoticeAsync(Guid userId, NoticeDto notice) => hub.Clients.User(userId.ToString()).SendAsync("notice", notice);
}
