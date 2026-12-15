using Microsoft.EntityFrameworkCore;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Domain.Queue;

namespace Quefy.Application.Rooms;

/// <summary>The party in numbers: aggregated from the queue history, available to (former) members and after the party ended.</summary>
public sealed class RecapService(IAppDbContext db, RoomAccess access)
{
    public async Task<RecapDto> GetAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        await access.RequireViewerAsync(roomId, userId, ct);
        var room = await db.Rooms.AsNoTracking().FirstAsync(r => r.Id == roomId, ct);

        var started = await db.QueueItems.AsNoTracking().AsSplitQuery()
            .Where(i => i.RoomId == roomId && i.StartedAt != null
                && (i.Status == QueueItemStatus.Played || i.Status == QueueItemStatus.Skipped || i.Status == QueueItemStatus.Playing))
            .Include(i => i.Track)
            .Include(i => i.Votes)
            .ToListAsync(ct);

        var adders = started.Select(i => i.AddedByUserId).Distinct().ToList();
        var people = await db.Users.AsNoTracking()
            .Where(u => adders.Contains(u.Id))
            .Select(u => new PersonDto(u.Id, u.DisplayName, u.AvatarColor))
            .ToDictionaryAsync(p => p.Id, ct);

        var memberCount = await db.RoomMembers.CountAsync(m => m.RoomId == roomId && !m.IsBanned, ct);
        var votesCast = await db.Votes.CountAsync(v => db.QueueItems.Any(i => i.Id == v.QueueItemId && i.RoomId == roomId), ct);
        var vibe = room.ActiveVibeId is { } vid
            ? await db.Vibes.AsNoTracking().Where(v => v.Id == vid).Select(v => v.PresetKey ?? v.Profile.Name).FirstOrDefaultAsync(ct)
            : null;

        return Aggregate(room.Id, room.Name, room.Code, room.IsActive, room.CreatedAt, room.EndedAt, started, people, memberCount, votesCast, vibe);
    }

    /// <summary>Pure aggregation (unit-tested).</summary>
    public static RecapDto Aggregate(
        Guid roomId, string name, string code, bool isActive, DateTimeOffset createdAt, DateTimeOffset? endedAt,
        IReadOnlyList<QueueItem> started, IReadOnlyDictionary<Guid, PersonDto> people, int memberCount, int votesCast, string? vibeName)
    {
        RecapTrackDto ToTrack(QueueItem i) => new(
            i.Track!.ToDto(),
            i.Source == QueueItemSource.AiDj ? null : people.GetValueOrDefault(i.AddedByUserId, Mapping.UnknownPerson),
            i.Source,
            i.Votes.Count(v => v.Value > 0),
            i.Votes.Count(v => v.Value < 0),
            i.StartedAt);

        var minutes = started.Where(i => i.EndedAt != null).Sum(i =>
            Math.Min((i.EndedAt!.Value - i.StartedAt!.Value).TotalMilliseconds, i.Track!.DurationMs)) / 60000.0;

        var top = started
            .OrderByDescending(i => i.Votes.Sum(v => (int)v.Value))
            .ThenByDescending(i => i.Votes.Count(v => v.Value > 0))
            .ThenBy(i => i.StartedAt)
            .Take(5)
            .Select(ToTrack)
            .ToList();

        var contributors = started
            .Where(i => i.Source != QueueItemSource.AiDj)
            .GroupBy(i => i.AddedByUserId)
            .Select(g => new RecapPersonDto(
                people.GetValueOrDefault(g.Key, Mapping.UnknownPerson), g.Count(), g.Sum(i => i.Votes.Count(v => v.Value > 0))))
            .OrderByDescending(p => p.SongsPlayed).ThenByDescending(p => p.UpvotesReceived)
            .Take(5)
            .ToList();

        var ordered = started.OrderBy(i => i.StartedAt).ToList();
        return new RecapDto(
            roomId, name, code, isActive, createdAt, endedAt,
            started.Count, (int)Math.Round(minutes), memberCount, votesCast,
            started.Count(i => i.Source == QueueItemSource.AiDj), vibeName, top, contributors,
            ordered.Count > 0 ? ToTrack(ordered[0]) : null,
            ordered.Count > 0 ? ToTrack(ordered[^1]) : null);
    }
}
