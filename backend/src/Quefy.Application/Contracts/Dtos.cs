using System.ComponentModel.DataAnnotations;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Speakers;
using Quefy.Domain.Vibes;

namespace Quefy.Application.Contracts;

// ───────────────────────────── Identity ─────────────────────────────

/// <summary>Creates an anonymous device account.</summary>
/// <param name="DisplayName">Shown to other guests; 1-32 characters.</param>
/// <param name="AvatarColor">One of the palette colours (#RRGGBB); random when omitted.</param>
/// <param name="Locale">BCP-47 language tag, e.g. "uk-UA".</param>
public sealed record DeviceAuthRequest(
    [Required, StringLength(32, MinimumLength = 1)] string DisplayName,
    [StringLength(7)] string? AvatarColor,
    [StringLength(16)] string? Locale);

public sealed record RefreshRequest([Required, StringLength(200)] string RefreshToken);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    UserDto User);

public sealed record UserDto(Guid Id, string DisplayName, string AvatarColor, string? Locale);

public sealed record UpdateProfileRequest(
    [StringLength(32, MinimumLength = 1)] string? DisplayName,
    [StringLength(7)] string? AvatarColor,
    [StringLength(16)] string? Locale);

public sealed record PersonDto(Guid Id, string DisplayName, string AvatarColor);

public sealed record MyRoomDto(Guid RoomId, string Code, string Name, RoomRole Role, bool IsActive, int MemberCount, DateTimeOffset JoinedAt, DateTimeOffset LastActiveAt);

// ───────────────────────────── Rooms ─────────────────────────────

/// <summary>Starts a party. The creator becomes its host.</summary>
/// <param name="Name">Party name, 1-48 characters.</param>
/// <param name="VibePreset">Optional preset key (see GET /vibes/presets).</param>
/// <param name="VibePrompt">Optional free-text vibe, compiled by AI.</param>
/// <param name="Settings">Optional rules; defaults apply when omitted.</param>
public sealed record CreateRoomRequest(
    [Required, StringLength(48, MinimumLength = 1)] string Name,
    [StringLength(32)] string? VibePreset,
    [StringLength(280)] string? VibePrompt,
    RoomSettings? Settings);

public sealed record RoomDto(
    Guid Id,
    string Code,
    string Name,
    Guid HostUserId,
    RoomStatus Status,
    RoomSettings Settings,
    int SettingsRevision,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EndedAt,
    string InviteUrl,
    long Version);

public sealed record RoomPreviewDto(
    Guid Id,
    string Code,
    string Name,
    PersonDto Host,
    int MemberCount,
    bool IsActive,
    TrackDto? NowPlaying,
    string? VibeName,
    RoomRole? MyRole,
    bool IsBanned);

public sealed record JoinRoomResponse(Guid RoomId, RoomRole Role, bool Rejoined);

/// <summary>Changes the party name and/or rules. <paramref name="ExpectedRevision"/> guards against lost updates.</summary>
public sealed record UpdateRoomRequest(
    [StringLength(48, MinimumLength = 1)] string? Name,
    RoomSettings? Settings,
    [Required] int? ExpectedRevision);

public sealed record MemberDto(
    Guid UserId,
    string DisplayName,
    string AvatarColor,
    RoomRole Role,
    bool IsOnline,
    DateTimeOffset JoinedAt,
    int TracksAdded);

public sealed record MembersDto(long Version, IReadOnlyList<MemberDto> Members, int ActiveListeners);

public sealed record UpdateMemberRequest([Required] RoomRole? Role);

/// <summary>Everything a client needs to render a room, labelled with one version.</summary>
public sealed record RoomSnapshotDto(
    long Version,
    RoomDto Room,
    RoomRole MyRole,
    MembersDto Members,
    QueueDto Queue,
    PlaybackDto Playback,
    VibeStateDto Vibe,
    DateTimeOffset ServerTime);

// ───────────────────────────── Queue ─────────────────────────────

public sealed record TrackDto(
    string Ref,
    string Title,
    string Artist,
    string? Album,
    int DurationMs,
    string? ArtworkUrl,
    string? ArtworkSmallUrl,
    string? ArtworkColor,
    bool Explicit,
    double? Bpm,
    int? ReleaseYear);

public sealed record VibeMatchDto(int? Score, VibeVerdict Verdict, string? Reason);

/// <param name="Position">1-based rank among waiting tracks (the primed next track is 0).</param>
/// <param name="Factors">Terms of the Fair-Play score, for the "why here?" explanation.</param>
public sealed record QueueItemDto(
    Guid Id,
    TrackDto Track,
    QueueItemStatus Status,
    QueueItemSource Source,
    PersonDto AddedBy,
    DateTimeOffset AddedAt,
    int? Position,
    double? Score,
    IReadOnlyList<RankFactor> Factors,
    int Upvotes,
    int Downvotes,
    IReadOnlyList<Guid> UpvoterIds,
    IReadOnlyList<Guid> DownvoterIds,
    VibeMatchDto Vibe,
    bool IsPinned,
    string? AiNote,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    EndReason? EndReason);

/// <param name="Items">The primed next track first (if any), then waiting tracks in Fair-Play order.</param>
/// <param name="AwaitingApproval">Off-vibe tracks waiting for a host decision.</param>
public sealed record QueueDto(long Version, IReadOnlyList<QueueItemDto> Items, IReadOnlyList<QueueItemDto> AwaitingApproval);

/// <summary>Adds a catalog track to the queue.</summary>
/// <param name="TrackRef">Catalog reference from search results, e.g. "deezer:953097".</param>
public sealed record AddTrackRequest([Required, StringLength(64, MinimumLength = 3)] string TrackRef);

/// <param name="Value">1 = up, -1 = down, 0 = clear.</param>
public sealed record VoteRequest([Required, Range(-1, 1)] int? Value);

// ───────────────────────────── Playback ─────────────────────────────

public sealed record SkipStatusDto(int Votes, int Threshold, int ActiveListeners, IReadOnlyList<Guid> VoterIds);

public sealed record SpeakerStatusDto(Guid Id, SpeakerKind Kind, string Name, bool IsOnline, DateTimeOffset LastSeenAt);

/// <summary>A track the speaker plays that Quefy didn't queue (e.g. Spotify autoplay).</summary>
public sealed record ExternalTrackDto(string Title, string Artist, string? ArtworkUrl);

/// <summary>Playback state. Clients extrapolate progress from <paramref name="PositionMs"/> at <paramref name="ServerTime"/>.</summary>
public sealed record PlaybackDto(
    long Version,
    QueueItemDto? Current,
    bool IsPlaying,
    long PositionMs,
    long DurationMs,
    DateTimeOffset ServerTime,
    SkipStatusDto? Skip,
    SpeakerStatusDto? Speaker,
    ExternalTrackDto? External);

public enum PlaybackCommand
{
    Play,
    Pause,
    Skip,
    Previous,
}

// ───────────────────────────── Vibe ─────────────────────────────

public sealed record VibeDto(Guid Id, string? PresetKey, string? Prompt, VibeProfile Profile, string CompiledBy, DateTimeOffset CreatedAt);

public sealed record VibeStateDto(long Version, VibeDto? Vibe, VibePolicy Policy);

/// <summary>Sets the room vibe from a preset or a free-text description (or clears it when both are null).</summary>
public sealed record SetVibeRequest(
    [StringLength(32)] string? PresetKey,
    [StringLength(280)] string? Prompt,
    VibePolicy? Policy);

public sealed record VibePresetDto(string Key, VibeProfile Profile);

public sealed record VibeCheckRequest([Required, StringLength(64, MinimumLength = 3)] string TrackRef);

// ───────────────────────────── Catalog ─────────────────────────────

public sealed record CatalogTrackDto(
    string Ref,
    string Title,
    string Artist,
    string? Album,
    int DurationMs,
    string? ArtworkUrl,
    string? ArtworkSmallUrl,
    bool Explicit,
    string? ArtworkColor = null);

public sealed record SearchResponse(string Query, IReadOnlyList<CatalogTrackDto> Items);

// ───────────────────────────── Speakers ─────────────────────────────

public sealed record CreatePairingCodeRequest([Required] SpeakerKind? Kind);

public sealed record PairingCodeDto(string Code, DateTimeOffset ExpiresAt, SpeakerKind Kind, string ServerUrl);

/// <summary>Exchanges a pairing code for a speaker token (called by the Spotify bridge).</summary>
public sealed record PairSpeakerRequest(
    [Required, StringLength(12, MinimumLength = 4)] string Code,
    [StringLength(48)] string? Name);

public sealed record PairSpeakerResponse(Guid SpeakerId, Guid RoomId, string RoomName, SpeakerKind Kind, string AccessToken, DateTimeOffset ExpiresAt, string HubPath);

public sealed record SpeakerDto(Guid Id, SpeakerKind Kind, string Name, DateTimeOffset PairedAt, DateTimeOffset LastSeenAt, bool IsOnline);

/// <summary>A command pushed to a speaker over the speaker hub.</summary>
/// <param name="Type">play · queueNext · clearNext · pause · resume · stop</param>
/// <param name="Uri">Spotify URI when known; otherwise the bridge resolves it from <paramref name="Isrc"/> / title / artist.</param>
public sealed record SpeakerCommand(
    string Type,
    Guid? ItemId = null,
    string? Uri = null,
    string? PreviewUrl = null,
    string? Title = null,
    string? Artist = null,
    string? ArtworkUrl = null,
    long? DurationMs = null,
    long? PositionMs = null,
    string? Isrc = null)
{
    public static class Types
    {
        public const string Play = "play";
        public const string QueueNext = "queueNext";
        public const string ClearNext = "clearNext";
        public const string Pause = "pause";
        public const string Resume = "resume";
        public const string Stop = "stop";
    }
}

/// <summary>Why a speaker's pairing ended (payload of the <c>revoked</c> speaker-hub message).</summary>
public static class SpeakerRevokeReasons
{
    /// <summary>Another speaker was paired to the room.</summary>
    public const string Replaced = "replaced";

    /// <summary>The host disconnected this speaker.</summary>
    public const string Removed = "removed";

    /// <summary>The party ended.</summary>
    public const string Ended = "ended";

    /// <summary>Reconnected with a pairing that is no longer valid.</summary>
    public const string Invalid = "invalid";
}

/// <summary>What a speaker reports about itself (on change and every few seconds).</summary>
public sealed record SpeakerStateReport(
    string? Uri,
    Guid? ItemId,
    long PositionMs,
    long DurationMs,
    bool IsPlaying,
    string? Title,
    string? Artist,
    string? ArtworkUrl);

// ───────────────────────────── AI DJ ─────────────────────────────

/// <param name="Intent">A quick-chip key instead of free text: <c>similar</c>, <c>energy</c> or <c>surprise</c>.</param>
public sealed record DjSuggestRequest([StringLength(200)] string? Prompt, [RegularExpression("^(similar|energy|surprise)$")] string? Intent = null);

public sealed record DjSuggestionDto(CatalogTrackDto Track, string? Reason);

public sealed record DjSuggestResponse(string Source, IReadOnlyList<DjSuggestionDto> Items);

// ───────────────────────────── Notices ─────────────────────────────

/// <summary>A personal notification (e.g. "your track is playing"), localized on the client by <paramref name="Kind"/>.</summary>
public sealed record NoticeDto(string Kind, Guid RoomId, Guid? ItemId = null, string? TrackTitle = null, string? Detail = null);

// ───────────────────────────── Reactions ─────────────────────────────

/// <summary>A live reaction (room hub event <c>reaction</c>). Ephemeral: never stored.</summary>
/// <param name="Kind">heart · fire · clap · party · wow</param>
/// <param name="ItemId">The queue item that was playing when the reaction was sent, or null.</param>
public sealed record ReactionDto(Guid RoomId, string Kind, PersonDto By, Guid? ItemId, DateTimeOffset At);

public static class ReactionKinds
{
    public static readonly IReadOnlyList<string> All = ["heart", "fire", "clap", "party", "wow"];

    /// <summary>The canonical (lower-case) kind, or null when it isn't one of <see cref="All"/>.</summary>
    public static string? Normalize(string? kind) =>
        kind is { Length: > 0 and <= 16 } ? All.FirstOrDefault(k => string.Equals(k, kind.Trim(), StringComparison.OrdinalIgnoreCase)) : null;
}

// ───────────────────────────── Recap ─────────────────────────────

/// <summary>A track that played at the party.</summary>
/// <param name="AddedBy">Who requested it; null for AI DJ picks (see <paramref name="Source"/>).</param>
public sealed record RecapTrackDto(TrackDto Track, PersonDto? AddedBy, QueueItemSource Source, int Upvotes, int Downvotes, DateTimeOffset? StartedAt);

/// <summary>A guest whose requests played.</summary>
/// <param name="UpvotesReceived">Upvotes on their tracks that played.</param>
public sealed record RecapPersonDto(PersonDto Person, int SongsPlayed, int UpvotesReceived);

/// <summary>The party in numbers (GET /rooms/{id}/recap): available to members, also after they left or the party ended.</summary>
/// <param name="SongsPlayed">Tracks that actually started (played to the end or skipped later); tracks the speaker couldn't play don't count.</param>
/// <param name="MinutesPlayed">Listening time: Σ min(ended − started, duration), rounded to minutes.</param>
/// <param name="People">Everyone who ever joined (banned members excluded).</param>
/// <param name="VotesCast">Up and down votes on the party's tracks.</param>
/// <param name="VibeName">Preset key (localize it) or the custom vibe's name; null when no vibe was set.</param>
/// <param name="TopTracks">Up to 5 played tracks by net votes, then upvotes, then play order.</param>
/// <param name="TopContributors">Up to 5 guests (AI DJ excluded) by songs played, then upvotes received.</param>
public sealed record RecapDto(
    Guid RoomId,
    string Name,
    string Code,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EndedAt,
    int SongsPlayed,
    int MinutesPlayed,
    int People,
    int VotesCast,
    int AiDjSongs,
    string? VibeName,
    IReadOnlyList<RecapTrackDto> TopTracks,
    IReadOnlyList<RecapPersonDto> TopContributors,
    RecapTrackDto? FirstSong,
    RecapTrackDto? LastSong);

public static class NoticeKinds
{
    public const string TrackPlaying = "track_playing";
    public const string TrackApproved = "track_approved";
    public const string TrackRejected = "track_rejected";
    public const string TrackHeld = "track_held_for_approval";
    public const string TrackOffVibe = "track_off_vibe";
    public const string TrackSkipped = "track_skipped";
    public const string TrackRemoved = "track_removed";
    public const string RemovedFromRoom = "removed_from_room";
    public const string RoleChanged = "role_changed";
}
