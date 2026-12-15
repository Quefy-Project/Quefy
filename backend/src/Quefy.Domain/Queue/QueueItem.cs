using Quefy.Domain.Catalog;
using Quefy.Domain.Common;

namespace Quefy.Domain.Queue;

public enum QueueItemStatus
{
    /// <summary>Waiting in the ranked queue.</summary>
    Pending = 0,

    /// <summary>Judged off-vibe under the Approve policy; waits for a host decision.</summary>
    AwaitingApproval = 1,

    /// <summary>Chosen to play next and handed to the speaker for a gapless transition.</summary>
    Next = 2,

    Playing = 3,
    Played = 4,
    Skipped = 5,
    Removed = 6,
    Rejected = 7,
}

public enum QueueItemSource
{
    Guest = 0,
    Host = 1,
    AiDj = 2,
}

public enum EndReason
{
    Completed = 0,
    SkippedByVote = 1,
    SkippedByHost = 2,
    SkippedByOwner = 3,
    RemovedByOwner = 4,
    RemovedByHost = 5,
    Rejected = 6,
    SpeakerError = 7,
    ReplacedOnSpeaker = 8,
}

public enum VibeVerdict
{
    Unknown = 0,
    Checking = 1,
    Fits = 2,
    Borderline = 3,
    Off = 4,
}

/// <summary>A track requested in a room, with an explicit lifecycle state machine.</summary>
public sealed class QueueItem
{
    private static readonly Dictionary<QueueItemStatus, QueueItemStatus[]> Transitions = new()
    {
        [QueueItemStatus.Pending] = [QueueItemStatus.AwaitingApproval, QueueItemStatus.Next, QueueItemStatus.Playing, QueueItemStatus.Removed],
        [QueueItemStatus.AwaitingApproval] = [QueueItemStatus.Pending, QueueItemStatus.Rejected, QueueItemStatus.Removed],
        [QueueItemStatus.Next] = [QueueItemStatus.Pending, QueueItemStatus.Playing, QueueItemStatus.Removed, QueueItemStatus.Skipped],
        [QueueItemStatus.Playing] = [QueueItemStatus.Played, QueueItemStatus.Skipped],
        [QueueItemStatus.Played] = [],
        [QueueItemStatus.Skipped] = [],
        [QueueItemStatus.Removed] = [],
        [QueueItemStatus.Rejected] = [],
    };

    private QueueItem()
    {
    }

    public Guid Id { get; private set; }

    public Guid RoomId { get; private set; }

    public Guid TrackId { get; private set; }

    public Track? Track { get; private set; }

    /// <summary>Who requested it; the AI DJ system user for <see cref="QueueItemSource.AiDj"/>.</summary>
    public Guid AddedByUserId { get; private set; }

    public QueueItemSource Source { get; private set; }

    public QueueItemStatus Status { get; private set; }

    public DateTimeOffset AddedAt { get; private set; }

    /// <summary>Set when a host chose "Play next"; pinned items jump the ranking.</summary>
    public DateTimeOffset? PinnedAt { get; private set; }

    public DateTimeOffset? PrimedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public EndReason? EndReason { get; private set; }

    public int? VibeScore { get; private set; }

    public VibeVerdict VibeVerdict { get; private set; }

    public string? VibeReason { get; private set; }

    public string? VibeProfileHash { get; private set; }

    /// <summary>Why the AI DJ picked it.</summary>
    public string? AiNote { get; private set; }

    /// <summary>Postgres xmin; optimistic concurrency token.</summary>
    public uint RowVersion { get; private set; }

    public List<Vote> Votes { get; private set; } = [];

    public List<SkipVote> SkipVotes { get; private set; } = [];

    public bool IsWaiting => Status is QueueItemStatus.Pending or QueueItemStatus.Next or QueueItemStatus.AwaitingApproval;

    public bool IsFinished => Status is QueueItemStatus.Played or QueueItemStatus.Skipped or QueueItemStatus.Removed or QueueItemStatus.Rejected;

    public static QueueItem Create(Guid id, Guid roomId, Track track, Guid addedBy, QueueItemSource source, DateTimeOffset now, string? aiNote = null) => new()
    {
        Id = id,
        RoomId = roomId,
        TrackId = track.Id,
        Track = track,
        AddedByUserId = addedBy,
        Source = source,
        Status = QueueItemStatus.Pending,
        AddedAt = now,
        AiNote = aiNote,
    };

    public bool CanTransitionTo(QueueItemStatus next) => Transitions[Status].Contains(next);

    public void Prime(DateTimeOffset now)
    {
        MoveTo(QueueItemStatus.Next);
        PrimedAt = now;
    }

    public void Unprime()
    {
        MoveTo(QueueItemStatus.Pending);
        PrimedAt = null;
    }

    public void StartPlaying(DateTimeOffset startedAt)
    {
        MoveTo(QueueItemStatus.Playing);
        StartedAt = startedAt;
    }

    public void Finish(DateTimeOffset now, EndReason reason)
    {
        var target = reason == Queue.EndReason.Completed || reason == Queue.EndReason.ReplacedOnSpeaker
            ? QueueItemStatus.Played
            : QueueItemStatus.Skipped;
        MoveTo(target);
        EndedAt = now;
        EndReason = reason;
    }

    public void Remove(DateTimeOffset now, bool byHost)
    {
        MoveTo(QueueItemStatus.Removed);
        EndedAt = now;
        EndReason = byHost ? Queue.EndReason.RemovedByHost : Queue.EndReason.RemovedByOwner;
        PinnedAt = null;
    }

    public void HoldForApproval() => MoveTo(QueueItemStatus.AwaitingApproval);

    public void Approve() => MoveTo(QueueItemStatus.Pending);

    public void Reject(DateTimeOffset now)
    {
        MoveTo(QueueItemStatus.Rejected);
        EndedAt = now;
        EndReason = Queue.EndReason.Rejected;
    }

    public void Pin(DateTimeOffset now)
    {
        if (Status is not (QueueItemStatus.Pending or QueueItemStatus.AwaitingApproval or QueueItemStatus.Next))
        {
            throw new QuefyException(Errors.InvalidStateTransition, "Only waiting tracks can be pinned.");
        }

        if (Status == QueueItemStatus.AwaitingApproval)
        {
            Approve();
        }

        PinnedAt = now;
    }

    public void Unpin() => PinnedAt = null;

    public void MarkVibeChecking(string profileHash)
    {
        VibeVerdict = VibeVerdict.Checking;
        VibeProfileHash = profileHash;
    }

    public void ApplyVibe(string profileHash, int score, VibeVerdict verdict, string? reason)
    {
        VibeProfileHash = profileHash;
        VibeScore = Math.Clamp(score, 0, 100);
        VibeVerdict = verdict;
        VibeReason = reason is { Length: > 140 } ? reason[..140] : reason;
    }

    public void ClearVibe()
    {
        VibeProfileHash = null;
        VibeScore = null;
        VibeVerdict = VibeVerdict.Unknown;
        VibeReason = null;
    }

    public int NetVotes => Votes.Sum(v => v.Value);

    private void MoveTo(QueueItemStatus next)
    {
        if (!CanTransitionTo(next))
        {
            throw new QuefyException(Errors.InvalidStateTransition, $"A {Status} track can't become {next}.")
                .With("status", Status.ToString());
        }

        Status = next;
    }
}
