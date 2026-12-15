namespace Quefy.Domain.Common;

/// <summary>Error category; the API layer maps each kind to one HTTP status code.</summary>
public enum ErrorKind
{
    BadRequest,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    Unprocessable,
    TooManyRequests,
    BadGateway,
    Unavailable,
}

/// <summary>A stable, machine-readable error. <see cref="Code"/> never changes once published.</summary>
public sealed record ErrorCode(string Code, ErrorKind Kind, string Title);

/// <summary>
/// The complete error catalog. Clients localize by <see cref="ErrorCode.Code"/>, so titles here are
/// developer-facing English only.
/// </summary>
public static class Errors
{
    // 400
    public static readonly ErrorCode ValidationFailed = new("validation_failed", ErrorKind.BadRequest, "One or more fields are invalid.");
    public static readonly ErrorCode MalformedRequest = new("malformed_request", ErrorKind.BadRequest, "The request could not be read.");

    // 401
    public static readonly ErrorCode Unauthorized = new("unauthorized", ErrorKind.Unauthorized, "Authentication is required.");
    public static readonly ErrorCode RefreshTokenInvalid = new("refresh_token_invalid", ErrorKind.Unauthorized, "The refresh token is invalid or expired.");
    public static readonly ErrorCode RefreshTokenReused = new("refresh_token_reused", ErrorKind.Unauthorized, "The refresh token was already used; the session has been revoked.");

    // 403
    public static readonly ErrorCode NotRoomMember = new("not_room_member", ErrorKind.Forbidden, "You are not a member of this room.");
    public static readonly ErrorCode HostOnly = new("host_only", ErrorKind.Forbidden, "Only the host or a co-host can do this.");
    public static readonly ErrorCode OwnerOnly = new("owner_only", ErrorKind.Forbidden, "Only the room owner can do this.");
    public static readonly ErrorCode BannedFromRoom = new("banned_from_room", ErrorKind.Forbidden, "You were removed from this room.");
    public static readonly ErrorCode SpeakerScopeRequired = new("speaker_scope_required", ErrorKind.Forbidden, "A speaker token is required.");
    public static readonly ErrorCode NotYourTrack = new("not_your_track", ErrorKind.Forbidden, "You can only remove tracks you added.");

    // 404
    public static readonly ErrorCode RoomNotFound = new("room_not_found", ErrorKind.NotFound, "Room not found.");
    public static readonly ErrorCode QueueItemNotFound = new("queue_item_not_found", ErrorKind.NotFound, "Queue item not found.");
    public static readonly ErrorCode TrackNotFound = new("track_not_found", ErrorKind.NotFound, "Track not found.");
    public static readonly ErrorCode MemberNotFound = new("member_not_found", ErrorKind.NotFound, "Member not found.");
    public static readonly ErrorCode PairingCodeInvalid = new("pairing_code_invalid", ErrorKind.NotFound, "The pairing code is invalid or expired.");
    public static readonly ErrorCode SpeakerNotFound = new("speaker_not_found", ErrorKind.NotFound, "Speaker not found.");
    public static readonly ErrorCode NothingPlaying = new("nothing_playing", ErrorKind.NotFound, "Nothing is playing right now.");
    public static readonly ErrorCode UserNotFound = new("user_not_found", ErrorKind.NotFound, "User not found.");

    // 409
    public static readonly ErrorCode TrackAlreadyQueued = new("track_already_queued", ErrorKind.Conflict, "This track is already in the queue.");
    public static readonly ErrorCode TrackRecentlyPlayed = new("track_recently_played", ErrorKind.Conflict, "This track was played recently.");
    public static readonly ErrorCode ConcurrencyConflict = new("concurrency_conflict", ErrorKind.Conflict, "The resource was changed by someone else. Reload and try again.");
    public static readonly ErrorCode RoomNotActive = new("room_not_active", ErrorKind.Conflict, "This party has ended.");
    public static readonly ErrorCode IdempotencyKeyReused = new("idempotency_key_reused", ErrorKind.Conflict, "This Idempotency-Key was already used for a different request.");
    public static readonly ErrorCode InvalidStateTransition = new("invalid_state_transition", ErrorKind.Conflict, "The item can't change to that state anymore.");
    public static readonly ErrorCode RequestInProgress = new("request_in_progress", ErrorKind.Conflict, "An identical request is still being processed.");

    // 422
    public static readonly ErrorCode QueueQuotaExceeded = new("queue_quota_exceeded", ErrorKind.Unprocessable, "You already have the maximum number of tracks waiting.");
    public static readonly ErrorCode TrackTooLong = new("track_too_long", ErrorKind.Unprocessable, "This track is longer than the room allows.");
    public static readonly ErrorCode ExplicitNotAllowed = new("explicit_not_allowed", ErrorKind.Unprocessable, "Explicit tracks are not allowed in this room.");
    public static readonly ErrorCode CannotVoteOwnTrack = new("cannot_vote_own_track", ErrorKind.Unprocessable, "You can't vote for your own track.");
    public static readonly ErrorCode VibePromptRejected = new("vibe_prompt_rejected", ErrorKind.Unprocessable, "This vibe description couldn't be understood.");
    public static readonly ErrorCode RoomFull = new("room_full", ErrorKind.Unprocessable, "This party is full.");
    public static readonly ErrorCode InvalidSetting = new("invalid_setting", ErrorKind.Unprocessable, "A room setting is out of range.");
    public static readonly ErrorCode InvalidDisplayName = new("invalid_display_name", ErrorKind.Unprocessable, "The name must be 1-32 visible characters.");
    public static readonly ErrorCode CannotChangeOwner = new("cannot_change_owner", ErrorKind.Unprocessable, "The room owner's role can't be changed.");
    public static readonly ErrorCode NotVotable = new("not_votable", ErrorKind.Unprocessable, "Only waiting tracks can be voted on.");
    public static readonly ErrorCode GuestsCannotAdd = new("guests_cannot_add", ErrorKind.Unprocessable, "The host has paused requests.");

    // 429
    public static readonly ErrorCode RateLimited = new("rate_limited", ErrorKind.TooManyRequests, "Too many requests. Slow down a little.");
    public static readonly ErrorCode AddCooldown = new("add_cooldown", ErrorKind.TooManyRequests, "You're adding tracks too quickly.");
    public static readonly ErrorCode AiBudgetExceeded = new("ai_budget_exceeded", ErrorKind.TooManyRequests, "The AI DJ needs a break in this room.");

    // 502 / 503
    public static readonly ErrorCode UpstreamUnavailable = new("upstream_unavailable", ErrorKind.BadGateway, "The music catalog is temporarily unavailable.");
    public static readonly ErrorCode SpeakerOffline = new("speaker_offline", ErrorKind.Unavailable, "No speaker is connected to this room.");
    public static readonly ErrorCode DatabaseUnavailable = new("database_unavailable", ErrorKind.Unavailable, "Quefy can't reach its database right now. Try again in a moment.");
    public static readonly ErrorCode AiUnavailable = new("ai_unavailable", ErrorKind.Unavailable, "The AI service is not configured or unavailable.");
}

/// <summary>Thrown by domain and application code; translated to RFC 9457 problem details by the API.</summary>
public sealed class QuefyException(ErrorCode error, string? detail = null) : Exception(detail ?? error.Title)
{
    public ErrorCode Error { get; } = error;

    public string? Detail { get; } = detail;

    /// <summary>Extra machine-readable fields copied into the problem details body.</summary>
    public Dictionary<string, object?> Extensions { get; } = [];

    public QuefyException With(string key, object? value)
    {
        Extensions[key] = value;
        return this;
    }
}
