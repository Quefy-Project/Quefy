namespace Quefy.Domain.Common;

/// <summary>
/// Append-only analytics and audit stream. Powers the party recap, product funnels and the
/// analytics model. Payload is a small jsonb document.
/// </summary>
public sealed class RoomEvent
{
    private RoomEvent()
    {
    }

    public Guid Id { get; private set; }

    public Guid RoomId { get; private set; }

    public Guid? UserId { get; private set; }

    public string Type { get; private set; } = "";

    public string Payload { get; private set; } = "{}";

    public DateTimeOffset CreatedAt { get; private set; }

    public static RoomEvent Create(Guid id, Guid roomId, Guid? userId, string type, string payloadJson, DateTimeOffset now) => new()
    {
        Id = id,
        RoomId = roomId,
        UserId = userId,
        Type = type,
        Payload = payloadJson,
        CreatedAt = now,
    };
}

/// <summary>Event type names (stable; used in analytics queries).</summary>
public static class RoomEventTypes
{
    public const string RoomCreated = "room_created";
    public const string MemberJoined = "member_joined";
    public const string MemberLeft = "member_left";
    public const string MemberRemoved = "member_removed";
    public const string TrackAdded = "track_added";
    public const string TrackRemoved = "track_removed";
    public const string VoteCast = "vote_cast";
    public const string SkipVoteCast = "skip_vote_cast";
    public const string TrackStarted = "track_started";
    public const string TrackFinished = "track_finished";
    public const string TrackSkipped = "track_skipped";
    public const string TrackApproved = "track_approved";
    public const string TrackRejected = "track_rejected";
    public const string VibeSet = "vibe_set";
    public const string SettingsChanged = "settings_changed";
    public const string SpeakerPaired = "speaker_paired";
    public const string DjAutofill = "dj_autofill";
    public const string RoomEnded = "room_ended";
}

/// <summary>Stored response of a POST carrying an Idempotency-Key, replayed on retries for 24 h.</summary>
public sealed class IdempotencyRecord
{
    private IdempotencyRecord()
    {
    }

    public Guid UserId { get; private set; }

    public string Key { get; private set; } = "";

    public string RequestHash { get; private set; } = "";

    /// <summary>0 while the first request is still running.</summary>
    public int StatusCode { get; private set; }

    public string? ResponseBody { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public bool IsCompleted => StatusCode != 0;

    public static IdempotencyRecord Start(Guid userId, string key, string requestHash, DateTimeOffset now) => new()
    {
        UserId = userId,
        Key = key,
        RequestHash = requestHash,
        CreatedAt = now,
        ExpiresAt = now.AddHours(24),
    };

    public void Complete(int statusCode, string? body)
    {
        StatusCode = statusCode;
        ResponseBody = body;
    }
}
