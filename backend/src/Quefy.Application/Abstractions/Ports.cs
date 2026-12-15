using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quefy.Application.Contracts;
using Quefy.Domain.Catalog;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Speakers;
using Quefy.Domain.Users;
using Quefy.Domain.Vibes;

namespace Quefy.Application.Abstractions;

/// <summary>Persistence port. Implemented by the EF Core context in Infrastructure.</summary>
public interface IAppDbContext
{
    DbSet<User> Users { get; }

    DbSet<RefreshToken> RefreshTokens { get; }

    DbSet<Room> Rooms { get; }

    DbSet<RoomMember> RoomMembers { get; }

    DbSet<Track> Tracks { get; }

    DbSet<QueueItem> QueueItems { get; }

    DbSet<Vote> Votes { get; }

    DbSet<SkipVote> SkipVotes { get; }

    DbSet<Vibe> Vibes { get; }

    DbSet<VibeEvaluation> VibeEvaluations { get; }

    DbSet<Speaker> Speakers { get; }

    DbSet<PairingCode> PairingCodes { get; }

    DbSet<RoomEvent> RoomEvents { get; }

    DbSet<IdempotencyRecord> IdempotencyRecords { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default);

    /// <summary>
    /// The room lock: atomically increments the room version inside the current transaction
    /// (<c>UPDATE rooms SET version = version + 1 … RETURNING version</c>). The row lock is held until
    /// commit, so all mutating commands on one room are serialized across every API instance.
    /// </summary>
    /// <exception cref="QuefyException">room_not_found when the room doesn't exist.</exception>
    Task<long> LockRoomAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>
    /// Atomic conditional increment of the room's AI call counter against its budget
    /// (<c>UPDATE … WHERE ai_calls_used &lt; budget</c>); false when the budget is exhausted.
    /// </summary>
    Task<bool> TryConsumeAiCallAsync(Guid roomId, CancellationToken ct = default);

    /// <summary>True when the exception is a unique-constraint violation.</summary>
    bool IsUniqueViolation(Exception exception);
}

/// <summary>Music catalog (Deezer).</summary>
public interface ICatalogProvider
{
    Task<IReadOnlyList<TrackMetadata>> SearchAsync(string query, int limit, CancellationToken ct);

    /// <summary>Full detail: ISRC, BPM, release year and album genres.</summary>
    Task<TrackMetadata?> GetTrackAsync(string providerTrackId, CancellationToken ct);

    /// <summary>A freshly signed 30-second preview URL (they expire).</summary>
    Task<string?> GetPreviewUrlAsync(string providerTrackId, CancellationToken ct);

    /// <summary>Top tracks of artists related to <paramref name="providerArtistId"/> (AI DJ fallback).</summary>
    Task<IReadOnlyList<TrackMetadata>> GetRelatedTracksAsync(string providerArtistId, int limit, CancellationToken ct);

    /// <summary>The provider's own "artist radio": tracks by the artist and similar ones (AI DJ candidate pool).</summary>
    Task<IReadOnlyList<TrackMetadata>> GetArtistRadioAsync(string providerArtistId, int limit, CancellationToken ct);
}

/// <summary>Audio features by ISRC (ReccoBeats), plus the Spotify id when known.</summary>
public interface IAudioFeaturesProvider
{
    Task<(AudioFeatures? Features, string? SpotifyId)> GetByIsrcAsync(string isrc, CancellationToken ct);
}

public interface IArtworkColorExtractor
{
    /// <summary>Dominant, UI-friendly colour of an image as #RRGGBB.</summary>
    Task<string?> ExtractAsync(string imageUrl, CancellationToken ct);
}

/// <summary>A JSON-schema-constrained LLM request.</summary>
public sealed record LlmRequest(string Purpose, string System, string User, string SchemaName, string JsonSchema, int MaxTokens = 800, double Temperature = 0.3);

/// <summary>Large language model port (OpenRouter). Returns null on any failure: callers degrade gracefully.</summary>
public interface ILanguageModel
{
    bool IsConfigured { get; }

    Task<T?> CompleteJsonAsync<T>(LlmRequest request, CancellationToken ct) where T : class;
}

/// <summary>Pushes realtime events to room members (SignalR in the Api).</summary>
public interface IRoomNotifier
{
    Task QueueChangedAsync(Guid roomId, QueueDto queue);

    Task PlaybackChangedAsync(Guid roomId, PlaybackDto playback);

    Task MembersChangedAsync(Guid roomId, MembersDto members);

    Task RoomChangedAsync(Guid roomId, RoomDto room);

    Task VibeChangedAsync(Guid roomId, VibeStateDto vibe);

    Task RoomEndedAsync(Guid roomId);

    Task NoticeAsync(Guid userId, NoticeDto notice);

    /// <summary>Stops delivering the room's broadcasts to these connections (kicked, banned or left).</summary>
    Task RemoveFromRoomAsync(Guid roomId, IEnumerable<string> connectionIds);
}

/// <summary>Sends commands to the room's speaker device.</summary>
public interface ISpeakerGateway
{
    Task SendAsync(string connectionId, SpeakerCommand command);

    /// <summary>The speaker's pairing ended (<see cref="SpeakerRevokeReasons"/>): it should forget it.</summary>
    Task RevokedAsync(string connectionId, string reason);
}

/// <summary>Issues signed access tokens (JWT in the Api).</summary>
public interface IAccessTokenIssuer
{
    (string Token, DateTimeOffset ExpiresAt) IssueUserToken(User user, Guid sessionId);

    (string Token, DateTimeOffset ExpiresAt) IssueSpeakerToken(Speaker speaker);
}
