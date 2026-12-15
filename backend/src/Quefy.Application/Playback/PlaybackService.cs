using Microsoft.EntityFrameworkCore;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Playback;

public sealed class PlaybackService(
    IAppDbContext db,
    RoomAccess access,
    RoomReadModel read,
    ListenerCounter listeners,
    PlaybackOrchestrator orchestrator,
    RoomBroadcaster broadcaster,
    TimeProvider clock)
{
    public async Task<PlaybackDto> GetAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct);
        return await read.GetPlaybackAsync(roomId, ct);
    }

    public async Task<IReadOnlyList<QueueItemDto>> HistoryAsync(Guid roomId, Guid userId, int limit, CancellationToken ct)
    {
        await access.RequireViewerAsync(roomId, userId, ct);
        return await read.GetHistoryAsync(roomId, limit, ct);
    }

    /// <summary>
    /// Fair Skip. The vote and the threshold check happen under the room lock; the skip itself is an
    /// idempotent orchestrator call guarded by the expected item id, so it fires exactly once.
    /// The submitter's own vote skips immediately.
    /// </summary>
    public async Task<SkipStatusDto> CastSkipVoteAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        Guid itemId;
        bool skipNow;
        EndReason reason;
        SkipStatusDto status;

        await using (var tx = await db.BeginTransactionAsync(ct))
        {
            await db.LockRoomAsync(roomId, ct);
            var (room, member) = await access.RequireActiveRoomAsync(roomId, userId, ct);
            var playing = await db.QueueItems.FirstOrDefaultAsync(i => i.RoomId == roomId && i.Status == QueueItemStatus.Playing, ct)
                ?? throw new QuefyException(Errors.NothingPlaying);
            itemId = playing.Id;
            var now = clock.GetUtcNow();

            if (!await db.SkipVotes.AnyAsync(v => v.QueueItemId == itemId && v.UserId == userId, ct))
            {
                db.SkipVotes.Add(SkipVote.Cast(itemId, userId, now));
            }

            member.Touch(now);
            EventLog.Add(db, roomId, userId, RoomEventTypes.SkipVoteCast, new { itemId }, now);
            await db.SaveChangesAsync(ct);

            var active = await listeners.ActiveListenersAsync(roomId, ct);
            var voters = await db.SkipVotes.Where(v => v.QueueItemId == itemId).Select(v => v.UserId).ToListAsync(ct);
            var counted = voters.Count(active.Contains);
            var threshold = SkipPolicy.Threshold(active.Count, room.Settings.SkipRatio);
            status = new SkipStatusDto(voters.Count, threshold, active.Count, voters);

            var isOwner = playing.AddedByUserId == userId;
            skipNow = isOwner || counted >= threshold;
            reason = isOwner ? EndReason.SkippedByOwner : EndReason.SkippedByVote;
            await tx.CommitAsync(ct);
        }

        QuefyTelemetry.SkipVotes.Add(1);
        if (skipNow)
        {
            await orchestrator.SkipAsync(roomId, itemId, reason);
        }
        else
        {
            broadcaster.Publish(roomId, RoomParts.Playback);
        }

        return status;
    }

    public async Task RetractSkipVoteAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        await access.RequireActiveRoomAsync(roomId, userId, ct);
        var itemId = await db.QueueItems.Where(i => i.RoomId == roomId && i.Status == QueueItemStatus.Playing).Select(i => (Guid?)i.Id).FirstOrDefaultAsync(ct)
            ?? throw new QuefyException(Errors.NothingPlaying);
        var vote = await db.SkipVotes.FirstOrDefaultAsync(v => v.QueueItemId == itemId && v.UserId == userId, ct);
        if (vote is not null)
        {
            db.SkipVotes.Remove(vote);
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        broadcaster.Publish(roomId, RoomParts.Playback);
    }

    /// <summary>
    /// Replays the most recently finished track: it is queued again, pinned to the top, and the current
    /// track is ended. The history keeps both plays.
    /// </summary>
    private async Task PlayPreviousAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        Guid? primedCleared = null;
        await using (var tx = await db.BeginTransactionAsync(ct))
        {
            await db.LockRoomAsync(roomId, ct);
            await access.RequireActiveRoomAsync(roomId, userId, ct);
            var last = await db.QueueItems
                .Where(i => i.RoomId == roomId && i.StartedAt != null && i.EndedAt != null
                    && (i.Status == QueueItemStatus.Played || i.Status == QueueItemStatus.Skipped)
                    && (i.EndReason == null || i.EndReason != EndReason.SpeakerError))
                .OrderByDescending(i => i.EndedAt)
                .FirstOrDefaultAsync(ct)
                ?? throw new QuefyException(Errors.NothingPlaying, "There is no previous song.");
            var now = clock.GetUtcNow();

            var primed = await db.QueueItems.FirstOrDefaultAsync(i => i.RoomId == roomId && i.Status == QueueItemStatus.Next, ct);
            if (primed is not null)
            {
                primed.Unprime();
                primedCleared = primed.Id;
            }

            var track = await db.Tracks.FirstAsync(t => t.Id == last.TrackId, ct);
            var replay = QueueItem.Create(Ids.New(), roomId, track, userId, QueueItemSource.Host, now);
            replay.Pin(now);
            db.QueueItems.Add(replay);
            EventLog.Add(db, roomId, userId, RoomEventTypes.TrackAdded, new { replay.Id, track = track.Ref, source = "previous" }, now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (primedCleared is not null)
        {
            await orchestrator.ClearPrimedAsync(roomId);
        }

        if (!await orchestrator.SkipAsync(roomId, null, EndReason.SkippedByHost))
        {
            await orchestrator.NudgeAsync(roomId);
        }
    }

    public async Task CommandAsync(Guid roomId, Guid userId, PlaybackCommand command, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct, RoomRole.CoHost);
        var room = await db.Rooms.AsNoTracking().FirstAsync(r => r.Id == roomId, ct);
        room.EnsureActive();

        switch (command)
        {
            case PlaybackCommand.Pause:
                await orchestrator.PauseAsync(roomId);
                break;
            case PlaybackCommand.Play:
                await orchestrator.ResumeAsync(roomId);
                break;
            case PlaybackCommand.Previous:
                await PlayPreviousAsync(roomId, userId, ct);
                break;
            case PlaybackCommand.Skip:
                if (!await orchestrator.SkipAsync(roomId, null, EndReason.SkippedByHost))
                {
                    throw new QuefyException(Errors.NothingPlaying);
                }

                break;
        }
    }
}
