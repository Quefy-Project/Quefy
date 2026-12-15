using System.Collections.Concurrent;
using Quefy.Application.Contracts;
using Quefy.Domain.Speakers;

namespace Quefy.Application.Playback;

/// <summary>Live state of the speaker connected to one room (owned by this API instance).</summary>
public sealed class SpeakerSession(Guid roomId, Guid speakerId, SpeakerKind kind, string name, string connectionId, DateTimeOffset connectedAt)
{
    public Guid RoomId { get; } = roomId;

    public Guid SpeakerId { get; } = speakerId;

    public SpeakerKind Kind { get; } = kind;

    public string Name { get; } = name;

    public string ConnectionId { get; } = connectionId;

    public DateTimeOffset ConnectedAt { get; } = connectedAt;

    public SpeakerStateReport? State { get; private set; }

    public DateTimeOffset StateAt { get; private set; } = connectedAt;

    /// <summary>The item we told the speaker to play and haven't seen confirmed yet.</summary>
    public Guid? PendingPlayItemId { get; set; }

    public DateTimeOffset? PlaySentAt { get; set; }

    /// <summary>The item handed to the speaker's own queue for a gapless transition.</summary>
    public Guid? PrimedItemId { get; set; }

    public DateTimeOffset? PrimedAt { get; set; }

    /// <summary>Set when the speaker plays something Quefy didn't queue.</summary>
    public ExternalTrackDto? External { get; set; }

    public bool SupportsQueueing => Kind == SpeakerKind.SpotifyBridge;

    public void Report(SpeakerStateReport state, DateTimeOffset now)
    {
        State = state;
        StateAt = now;
    }

    /// <summary>Position now, extrapolated from the last report while playing.</summary>
    public long PositionAt(DateTimeOffset now)
    {
        if (State is null)
        {
            return 0;
        }

        var position = State.IsPlaying ? State.PositionMs + (long)(now - StateAt).TotalMilliseconds : State.PositionMs;
        return State.DurationMs > 0 ? Math.Min(position, State.DurationMs) : position;
    }

    public long? RemainingMs(DateTimeOffset now) =>
        State is { DurationMs: > 0 } s ? s.DurationMs - PositionAt(now) : null;

    public bool PlayInFlight(DateTimeOffset now, TimeSpan grace) => PlaySentAt is { } sent && now - sent < grace;
}

/// <summary>Maps rooms to their connected speaker. At most one live speaker per room.</summary>
public sealed class SpeakerRegistry
{
    private readonly ConcurrentDictionary<Guid, SpeakerSession> _byRoom = new();
    private readonly ConcurrentDictionary<string, SpeakerSession> _byConnection = new();

    /// <summary>Registers a session and returns the one it replaced (to be told to stop).</summary>
    public SpeakerSession? Register(SpeakerSession session)
    {
        SpeakerSession? previous = null;
        _byRoom.AddOrUpdate(session.RoomId, session, (_, old) =>
        {
            previous = old;
            return session;
        });
        _byConnection[session.ConnectionId] = session;
        if (previous is not null && previous.ConnectionId != session.ConnectionId)
        {
            _byConnection.TryRemove(previous.ConnectionId, out _);
            return previous;
        }

        return null;
    }

    /// <summary>Removes the session for a closed connection; returns it if it was the room's live speaker.</summary>
    public SpeakerSession? Unregister(string connectionId)
    {
        if (!_byConnection.TryRemove(connectionId, out var session))
        {
            return null;
        }

        return _byRoom.TryRemove(new KeyValuePair<Guid, SpeakerSession>(session.RoomId, session)) ? session : null;
    }

    public void RemoveRoom(Guid roomId)
    {
        if (_byRoom.TryRemove(roomId, out var session))
        {
            _byConnection.TryRemove(session.ConnectionId, out _);
        }
    }

    public SpeakerSession? ForRoom(Guid roomId) => _byRoom.GetValueOrDefault(roomId);

    public SpeakerSession? ForConnection(string connectionId) => _byConnection.GetValueOrDefault(connectionId);

    public IReadOnlyCollection<SpeakerSession> All => _byRoom.Values.ToList();

    public int Count => _byRoom.Count;
}
