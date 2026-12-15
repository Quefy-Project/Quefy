using System.Text.Json;
using System.Text.Json.Serialization;
using Quefy.Application.Abstractions;
using Quefy.Application.Contracts;
using Quefy.Domain.Catalog;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Users;
using Quefy.Domain.Vibes;

namespace Quefy.Application.Common;

public static class Mapping
{
    public static readonly PersonDto UnknownPerson = new(Guid.Empty, "Guest", "#8E8E93");

    public static TrackDto ToDto(this Track t) =>
        new(t.Ref, t.Title, t.Artist, t.Album, t.DurationMs, t.ArtworkUrl, t.ArtworkSmallUrl, t.ArtworkColor, t.Explicit, t.Bpm, t.ReleaseYear);

    public static CatalogTrackDto ToCatalogDto(this TrackMetadata m, string? artworkColor = null) =>
        new(m.Ref, m.Title, m.Artist, m.Album, m.DurationMs, m.ArtworkUrl, m.ArtworkSmallUrl, m.Explicit, artworkColor);

    public static PersonDto ToPerson(this User u) => new(u.Id, u.DisplayName, u.AvatarColor);

    public static UserDto ToDto(this User u) => new(u.Id, u.DisplayName, u.AvatarColor, u.Locale);

    public static RoomDto ToDto(this Room r, IPublicUrls urls) =>
        new(r.Id, r.Code, r.Name, r.HostUserId, r.Status, r.Settings, r.SettingsRevision, r.CreatedAt, r.EndedAt, urls.InviteUrl(r.Code), r.Version);

    public static VibeDto ToDto(this Vibe v) => new(v.Id, v.PresetKey, v.Prompt, v.Profile, v.CompiledBy, v.CreatedAt);

    public static QueueItemDto ToDto(this QueueItem i, PersonDto addedBy, RankedItem? rank = null, int? position = null)
    {
        var up = i.Votes.Where(v => v.Value > 0).Select(v => v.UserId).ToList();
        var down = i.Votes.Where(v => v.Value < 0).Select(v => v.UserId).ToList();
        return new QueueItemDto(
            i.Id,
            i.Track!.ToDto(),
            i.Status,
            i.Source,
            addedBy,
            i.AddedAt,
            position ?? rank?.Position,
            rank?.Score,
            rank?.Factors ?? [],
            up.Count,
            down.Count,
            up,
            down,
            new VibeMatchDto(i.VibeScore, i.VibeVerdict, i.VibeReason),
            i.PinnedAt is not null,
            i.AiNote,
            i.StartedAt,
            i.EndedAt,
            i.EndReason);
    }
}

/// <summary>Public origin used to build invite links (configured, or learned from incoming requests).</summary>
public interface IPublicUrls
{
    string BaseUrl { get; }

    string InviteUrl(string roomCode);
}

/// <summary>Appends analytics events to the room event stream (saved with the surrounding unit of work).</summary>
public static class EventLog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static void Add(IAppDbContext db, Guid roomId, Guid? userId, string type, object? payload, DateTimeOffset now) =>
        db.RoomEvents.Add(RoomEvent.Create(Ids.New(), roomId, userId, type, JsonSerializer.Serialize(payload ?? new { }, Json), now));
}
