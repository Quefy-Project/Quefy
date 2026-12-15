using Microsoft.EntityFrameworkCore;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;
using Quefy.Application.Realtime;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Rooms;

/// <summary>
/// Builds read-side DTOs (queries only, no tracking). Each result is labelled with the room version
/// read <em>before</em> its content, so a label is never newer than the data it describes.
/// </summary>
public sealed class RoomReadModel(
    IAppDbContext db,
    IPublicUrls urls,
    PresenceTracker presence,
    SpeakerRegistry speakers,
    ListenerCounter listeners,
    TimeProvider clock)
{
    private static readonly QueueItemStatus[] WaitingStatuses = [QueueItemStatus.Pending, QueueItemStatus.Next, QueueItemStatus.AwaitingApproval];
    private static readonly QueueItemStatus[] PlayedStatuses = [QueueItemStatus.Playing, QueueItemStatus.Played, QueueItemStatus.Skipped];

    public async Task<RoomSnapshotDto> GetSnapshotAsync(Guid roomId, Guid userId, CancellationToken ct = default)
    {
        var room = await GetRoomAsync(roomId, ct);
        var role = await db.RoomMembers.AsNoTracking()
            .Where(m => m.RoomId == roomId && m.UserId == userId)
            .Select(m => (RoomRole?)m.Role)
            .FirstOrDefaultAsync(ct) ?? RoomRole.Guest;

        return new RoomSnapshotDto(
            room.Version,
            room,
            role,
            await GetMembersAsync(roomId, ct),
            await GetQueueAsync(roomId, ct),
            await GetPlaybackAsync(roomId, ct),
            await GetVibeStateAsync(roomId, ct),
            clock.GetUtcNow());
    }

    public async Task<RoomDto> GetRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        var room = await db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, ct)
            ?? throw new QuefyException(Errors.RoomNotFound);
        return room.ToDto(urls);
    }

    public async Task<QueueDto> GetQueueAsync(Guid roomId, CancellationToken ct = default)
    {
        var head = await db.Rooms.AsNoTracking().Where(r => r.Id == roomId)
            .Select(r => new { r.Version, r.Settings })
            .FirstOrDefaultAsync(ct) ?? throw new QuefyException(Errors.RoomNotFound);

        var waiting = await db.QueueItems.AsNoTracking().AsSplitQuery()
            .Where(i => i.RoomId == roomId && WaitingStatuses.Contains(i.Status))
            .Include(i => i.Track)
            .Include(i => i.Votes)
            .ToListAsync(ct);

        var recent = await RecentPlaysAsync(roomId, ct);
        var people = await PeopleAsync(waiting.Select(i => i.AddedByUserId), ct);
        PersonDto Person(Guid id) => people.GetValueOrDefault(id, Mapping.UnknownPerson);

        var pending = waiting.Where(i => i.Status == QueueItemStatus.Pending).ToList();
        var ranked = FairPlayRanker.Rank(
            pending.Select(ToCandidate).ToList(),
            recent,
            head.Settings.VibePolicy == VibePolicy.Warn,
            clock.GetUtcNow());

        var byId = pending.ToDictionary(i => i.Id);
        var items = new List<QueueItemDto>(waiting.Count);
        var next = waiting.FirstOrDefault(i => i.Status == QueueItemStatus.Next);
        if (next is not null)
        {
            items.Add(next.ToDto(Person(next.AddedByUserId), position: 0));
        }

        items.AddRange(ranked.Select(r => byId[r.ItemId].ToDto(Person(byId[r.ItemId].AddedByUserId), r)));

        var awaiting = waiting.Where(i => i.Status == QueueItemStatus.AwaitingApproval)
            .OrderBy(i => i.AddedAt)
            .Select(i => i.ToDto(Person(i.AddedByUserId)))
            .ToList();

        return new QueueDto(head.Version, items, awaiting);
    }

    /// <summary>The waiting track Fair-Play would play next (pinned first), or null.</summary>
    public async Task<Guid?> TopPendingAsync(Guid roomId, RoomSettings settings, CancellationToken ct = default)
    {
        var pending = await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == roomId && i.Status == QueueItemStatus.Pending)
            .Select(i => new RankCandidate(i.Id, i.AddedByUserId, i.Source, i.AddedAt, i.PinnedAt, i.Votes.Sum(v => (int)v.Value), i.VibeVerdict, i.VibeScore))
            .ToListAsync(ct);
        if (pending.Count == 0)
        {
            return null;
        }

        var recent = await RecentPlaysAsync(roomId, ct);
        return FairPlayRanker.Rank(pending, recent, settings.VibePolicy == VibePolicy.Warn, clock.GetUtcNow())[0].ItemId;
    }

    public async Task<PlaybackDto> GetPlaybackAsync(Guid roomId, CancellationToken ct = default)
    {
        var version = await db.Rooms.AsNoTracking().Where(r => r.Id == roomId).Select(r => (long?)r.Version).FirstOrDefaultAsync(ct)
            ?? throw new QuefyException(Errors.RoomNotFound);
        var now = clock.GetUtcNow();
        var session = speakers.ForRoom(roomId);

        var current = await db.QueueItems.AsNoTracking().AsSplitQuery()
            .Where(i => i.RoomId == roomId && i.Status == QueueItemStatus.Playing)
            .Include(i => i.Track)
            .Include(i => i.Votes)
            .Include(i => i.SkipVotes)
            .OrderBy(i => i.Id)
            .FirstOrDefaultAsync(ct);

        var speaker = await GetSpeakerStatusAsync(roomId, ct);

        if (current is null)
        {
            var external = session?.External;
            return new PlaybackDto(
                version, null, external is not null && session?.State?.IsPlaying == true,
                session?.PositionAt(now) ?? 0, session?.State?.DurationMs ?? 0, now, null, speaker, external);
        }

        var people = await PeopleAsync([current.AddedByUserId], ct);
        var stateMatches = session?.State is { } s && (s.ItemId == current.Id || (s.Uri is not null && s.Uri == current.Track!.SpotifyUri));
        long position;
        long duration;
        bool isPlaying;
        if (stateMatches)
        {
            position = session!.PositionAt(now);
            duration = session.State!.DurationMs > 0 ? session.State.DurationMs : current.Track!.DurationMs;
            isPlaying = session.State.IsPlaying;
        }
        else
        {
            // No live report yet: estimate from the start time.
            duration = current.Track!.DurationMs;
            position = current.StartedAt is { } started ? Math.Clamp((long)(now - started).TotalMilliseconds, 0, duration) : 0;
            isPlaying = session is not null;
        }

        var active = await listeners.ActiveListenersAsync(roomId, ct);
        var settings = await db.Rooms.AsNoTracking().Where(r => r.Id == roomId).Select(r => r.Settings).FirstAsync(ct);
        var skipVoters = current.SkipVotes.Select(v => v.UserId).ToList();
        var skip = new SkipStatusDto(
            skipVoters.Count,
            SkipPolicy.Threshold(active.Count, settings.SkipRatio),
            active.Count,
            skipVoters);

        return new PlaybackDto(
            version,
            current.ToDto(people.GetValueOrDefault(current.AddedByUserId, Mapping.UnknownPerson)),
            isPlaying,
            position,
            duration,
            now,
            skip,
            speaker,
            null);
    }

    public async Task<MembersDto> GetMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        var version = await db.Rooms.AsNoTracking().Where(r => r.Id == roomId).Select(r => (long?)r.Version).FirstOrDefaultAsync(ct)
            ?? throw new QuefyException(Errors.RoomNotFound);

        var members = await db.RoomMembers.AsNoTracking()
            .Where(m => m.RoomId == roomId && m.LeftAt == null && !m.IsBanned)
            .Select(m => new { m.UserId, m.User!.DisplayName, m.User.AvatarColor, m.Role, m.JoinedAt })
            .ToListAsync(ct);

        var added = await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == roomId && i.Source != QueueItemSource.AiDj)
            .GroupBy(i => i.AddedByUserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

        var online = presence.OnlineUsers(roomId);
        var active = await listeners.ActiveListenersAsync(roomId, ct);

        var list = members
            .Select(m => new MemberDto(m.UserId, m.DisplayName, m.AvatarColor, m.Role, online.Contains(m.UserId), m.JoinedAt, added.GetValueOrDefault(m.UserId)))
            .OrderByDescending(m => m.Role)
            .ThenByDescending(m => m.IsOnline)
            .ThenBy(m => m.JoinedAt)
            .ToList();

        return new MembersDto(version, list, active.Count);
    }

    public async Task<VibeStateDto> GetVibeStateAsync(Guid roomId, CancellationToken ct = default)
    {
        var head = await db.Rooms.AsNoTracking().Where(r => r.Id == roomId)
            .Select(r => new { r.Version, r.Settings, r.ActiveVibeId })
            .FirstOrDefaultAsync(ct) ?? throw new QuefyException(Errors.RoomNotFound);

        var vibe = head.ActiveVibeId is { } id
            ? await db.Vibes.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct)
            : null;

        return new VibeStateDto(head.Version, vibe?.ToDto(), head.Settings.VibePolicy);
    }

    public async Task<IReadOnlyList<QueueItemDto>> GetHistoryAsync(Guid roomId, int limit, CancellationToken ct = default)
    {
        var items = await db.QueueItems.AsNoTracking().AsSplitQuery()
            .Where(i => i.RoomId == roomId && (i.Status == QueueItemStatus.Played || i.Status == QueueItemStatus.Skipped))
            .OrderByDescending(i => i.EndedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .Include(i => i.Track)
            .Include(i => i.Votes)
            .ToListAsync(ct);

        var people = await PeopleAsync(items.Select(i => i.AddedByUserId), ct);
        return items.Select(i => i.ToDto(people.GetValueOrDefault(i.AddedByUserId, Mapping.UnknownPerson))).ToList();
    }

    public async Task<SpeakerStatusDto?> GetSpeakerStatusAsync(Guid roomId, CancellationToken ct = default)
    {
        var session = speakers.ForRoom(roomId);
        var speaker = await db.Speakers.AsNoTracking()
            .Where(s => s.RoomId == roomId && s.RevokedAt == null)
            .OrderByDescending(s => s.PairedAt)
            .FirstOrDefaultAsync(ct);

        if (speaker is null)
        {
            return null;
        }

        var online = session is not null && session.SpeakerId == speaker.Id;
        return new SpeakerStatusDto(speaker.Id, speaker.Kind, speaker.Name, online, online ? clock.GetUtcNow() : speaker.LastSeenAt);
    }

    private async Task<List<RecentPlay>> RecentPlaysAsync(Guid roomId, CancellationToken ct) =>
        await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == roomId && PlayedStatuses.Contains(i.Status))
            .OrderByDescending(i => i.StartedAt)
            .Take(FairPlayWeights.Default.AirtimeWindow)
            .Select(i => new RecentPlay(i.AddedByUserId, i.Source))
            .ToListAsync(ct);

    private async Task<Dictionary<Guid, PersonDto>> PeopleAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        if (set.Count == 0)
        {
            return [];
        }

        return await db.Users.AsNoTracking()
            .Where(u => set.Contains(u.Id))
            .Select(u => new PersonDto(u.Id, u.DisplayName, u.AvatarColor))
            .ToDictionaryAsync(p => p.Id, ct);
    }

    private static RankCandidate ToCandidate(QueueItem i) =>
        new(i.Id, i.AddedByUserId, i.Source, i.AddedAt, i.PinnedAt, i.NetVotes, i.VibeVerdict, i.VibeScore);
}
