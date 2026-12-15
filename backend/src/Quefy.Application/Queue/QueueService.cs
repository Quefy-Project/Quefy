using Microsoft.EntityFrameworkCore;
using Quefy.Application.Abstractions;
using Quefy.Application.Catalog;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Application.Vibes;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Queue;

public sealed class QueueService(
    IAppDbContext db,
    RoomAccess access,
    CatalogService catalog,
    TrackStore tracks,
    AddThrottle throttle,
    RoomReadModel read,
    RoomBroadcaster broadcaster,
    IRoomNotifier notifier,
    PlaybackOrchestrator orchestrator,
    TrackProcessingQueue processing,
    TimeProvider clock)
{
    private static readonly QueueItemStatus[] Waiting = [QueueItemStatus.Pending, QueueItemStatus.Next, QueueItemStatus.AwaitingApproval];

    public Task<QueueDto> GetAsync(Guid roomId, Guid userId, CancellationToken ct) =>
        EnsureMember(roomId, userId, ct, () => read.GetQueueAsync(roomId, ct));

    public async Task<QueueItemDto> AddAsync(Guid roomId, Guid userId, AddTrackRequest request, CancellationToken ct)
    {
        // Cheap checks first, then network (catalog), then the short locked transaction.
        await access.RequireMemberAsync(roomId, userId, ct);
        var meta = await catalog.GetTrackAsync(request.TrackRef, ct);
        var track = await tracks.UpsertAsync(meta, ct);

        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, member) = await access.RequireActiveRoomAsync(roomId, userId, ct);
        var now = clock.GetUtcNow();

        var existing = await db.QueueItems
            .Where(i => i.RoomId == roomId && i.TrackId == track.Id && Waiting.Contains(i.Status))
            .Select(i => (Guid?)i.Id)
            .FirstOrDefaultAsync(ct);
        // A track the speaker couldn't play (not found on Spotify, …) was never heard: it doesn't count as played.
        var lastPlayed = await db.QueueItems
            .Where(i => i.RoomId == roomId && i.TrackId == track.Id && i.StartedAt != null
                && (i.EndReason == null || i.EndReason != EndReason.SpeakerError))
            .MaxAsync(i => i.StartedAt, ct);
        var mine = await db.QueueItems.CountAsync(i => i.RoomId == roomId && i.AddedByUserId == userId && Waiting.Contains(i.Status), ct);

        try
        {
            QueueRules.EnsureCanAdd(new AddRequestContext(room.Settings, member.Role, track, mine, existing, lastPlayed, now));
        }
        catch (QuefyException ex)
        {
            QuefyTelemetry.AddRejected.Add(1, new KeyValuePair<string, object?>("code", ex.Error.Code));
            throw;
        }

        if (!member.IsModerator && !throttle.TryTake(roomId, userId, room.Settings.AddCooldownSeconds, out var retryAfter))
        {
            QuefyTelemetry.AddRejected.Add(1, new KeyValuePair<string, object?>("code", Errors.AddCooldown.Code));
            throw new QuefyException(Errors.AddCooldown).With("retryAfterSeconds", (int)retryAfter.TotalSeconds);
        }

        var source = member.IsModerator ? QueueItemSource.Host : QueueItemSource.Guest;
        var item = QueueItem.Create(Ids.New(), roomId, track, userId, source, now);
        var vibeHash = room.ActiveVibeId is null || room.Settings.VibePolicy == VibePolicy.Off
            ? null
            : await db.Vibes.Where(v => v.Id == room.ActiveVibeId).Select(v => v.ProfileHash).FirstOrDefaultAsync(ct);
        if (vibeHash is not null)
        {
            item.MarkVibeChecking(vibeHash);
        }

        db.QueueItems.Add(item);
        member.Touch(now);
        EventLog.Add(db, roomId, userId, RoomEventTypes.TrackAdded, new { item.Id, track = track.Ref, source }, now);

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            throttle.Refund(roomId, userId);
            throw;
        }

        QuefyTelemetry.TracksAdded.Add(1, new KeyValuePair<string, object?>("source", source.ToString()));
        processing.Enqueue(new TrackJob(roomId, item.Id, track.Id, now));
        broadcaster.Publish(roomId, RoomParts.Queue | RoomParts.Members);
        await orchestrator.NudgeAsync(roomId);

        return await ItemDtoAsync(roomId, item.Id, ct);
    }

    public async Task RemoveAsync(Guid roomId, Guid userId, Guid itemId, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (_, member) = await access.RequireActiveRoomAsync(roomId, userId, ct);
        var item = await RequireItemAsync(roomId, itemId, ct);

        var own = item.AddedByUserId == userId;
        if (!own && !member.IsModerator)
        {
            throw new QuefyException(Errors.NotYourTrack);
        }

        var wasNext = item.Status == QueueItemStatus.Next;
        var now = clock.GetUtcNow();
        item.Remove(now, byHost: !own);
        EventLog.Add(db, roomId, userId, RoomEventTypes.TrackRemoved, new { item.Id, byHost = !own }, now);
        await SaveConcurrentAsync(ct);
        await tx.CommitAsync(ct);

        if (wasNext)
        {
            await orchestrator.ClearPrimedAsync(roomId);
        }

        if (!own)
        {
            await notifier.NoticeAsync(item.AddedByUserId, new NoticeDto(NoticeKinds.TrackRemoved, roomId, item.Id, item.Track?.Title));
        }

        broadcaster.Publish(roomId, RoomParts.Queue);
    }

    public async Task<QueueItemDto> VoteAsync(Guid roomId, Guid userId, Guid itemId, int value, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (_, member) = await access.RequireActiveRoomAsync(roomId, userId, ct);
        var item = await db.QueueItems.FirstOrDefaultAsync(i => i.Id == itemId && i.RoomId == roomId, ct)
            ?? throw new QuefyException(Errors.QueueItemNotFound);

        if (!item.IsWaiting)
        {
            throw new QuefyException(Errors.NotVotable);
        }

        if (item.AddedByUserId == userId)
        {
            throw new QuefyException(Errors.CannotVoteOwnTrack);
        }

        var now = clock.GetUtcNow();
        var vote = await db.Votes.FirstOrDefaultAsync(v => v.QueueItemId == itemId && v.UserId == userId, ct);
        if (value == 0)
        {
            if (vote is not null)
            {
                db.Votes.Remove(vote);
            }
        }
        else if (vote is null)
        {
            db.Votes.Add(Vote.Cast(itemId, userId, (short)value, now));
        }
        else
        {
            vote.Change((short)value, now);
        }

        member.Touch(now);
        EventLog.Add(db, roomId, userId, RoomEventTypes.VoteCast, new { itemId, value }, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        QuefyTelemetry.VotesCast.Add(1, new KeyValuePair<string, object?>("value", value));
        broadcaster.Publish(roomId, RoomParts.Queue);
        return await ItemDtoAsync(roomId, itemId, ct);
    }

    public async Task<QueueItemDto> ApproveAsync(Guid roomId, Guid userId, Guid itemId, bool approve, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        await access.RequireActiveRoomAsync(roomId, userId, ct, RoomRole.CoHost);
        var item = await RequireItemAsync(roomId, itemId, ct);
        var now = clock.GetUtcNow();

        if (approve)
        {
            item.Approve();
        }
        else
        {
            item.Reject(now);
        }

        EventLog.Add(db, roomId, userId, approve ? RoomEventTypes.TrackApproved : RoomEventTypes.TrackRejected, new { item.Id }, now);
        await SaveConcurrentAsync(ct);
        await tx.CommitAsync(ct);

        await notifier.NoticeAsync(item.AddedByUserId, new NoticeDto(approve ? NoticeKinds.TrackApproved : NoticeKinds.TrackRejected, roomId, item.Id, item.Track?.Title));
        broadcaster.Publish(roomId, RoomParts.Queue);
        if (approve)
        {
            await orchestrator.NudgeAsync(roomId);
        }

        return await ItemDtoAsync(roomId, itemId, ct);
    }

    /// <summary>"Play next": pins the track to the top; unprimes a different next track if needed.</summary>
    public async Task<QueueItemDto> PinAsync(Guid roomId, Guid userId, Guid itemId, bool pin, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        await access.RequireActiveRoomAsync(roomId, userId, ct, RoomRole.CoHost);
        var item = await RequireItemAsync(roomId, itemId, ct);

        if (pin)
        {
            item.Pin(clock.GetUtcNow());
        }
        else
        {
            item.Unpin();
        }

        await SaveConcurrentAsync(ct);
        await tx.CommitAsync(ct);

        broadcaster.Publish(roomId, RoomParts.Queue);
        await orchestrator.NudgeAsync(roomId, repriming: pin);
        return await ItemDtoAsync(roomId, itemId, ct);
    }

    private async Task<QueueItem> RequireItemAsync(Guid roomId, Guid itemId, CancellationToken ct) =>
        await db.QueueItems.Include(i => i.Track).FirstOrDefaultAsync(i => i.Id == itemId && i.RoomId == roomId, ct)
        ?? throw new QuefyException(Errors.QueueItemNotFound);

    private async Task<QueueItemDto> ItemDtoAsync(Guid roomId, Guid itemId, CancellationToken ct)
    {
        var queue = await read.GetQueueAsync(roomId, ct);
        var dto = queue.Items.Concat(queue.AwaitingApproval).FirstOrDefault(i => i.Id == itemId);
        if (dto is not null)
        {
            return dto;
        }

        // Finished or removed: map it directly.
        var item = await db.QueueItems.AsNoTracking().Include(i => i.Track).Include(i => i.Votes).FirstAsync(i => i.Id == itemId, ct);
        var person = await db.Users.AsNoTracking().Where(u => u.Id == item.AddedByUserId).Select(u => new PersonDto(u.Id, u.DisplayName, u.AvatarColor)).FirstOrDefaultAsync(ct);
        return item.ToDto(person ?? Mapping.UnknownPerson);
    }

    /// <summary>Saves, translating an optimistic-concurrency loss (xmin) into 409.</summary>
    private async Task SaveConcurrentAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new QuefyException(Errors.ConcurrencyConflict);
        }
    }

    private async Task<T> EnsureMember<T>(Guid roomId, Guid userId, CancellationToken ct, Func<Task<T>> query)
    {
        await access.RequireMemberAsync(roomId, userId, ct);
        return await query();
    }
}
