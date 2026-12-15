namespace Quefy.Domain.Queue;

/// <summary>One member's opinion of a waiting track. Composite key (item, user) makes it idempotent.</summary>
public sealed class Vote
{
    private Vote()
    {
    }

    public Guid QueueItemId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>+1 or −1. A cleared vote is deleted, not stored as 0.</summary>
    public short Value { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Vote Cast(Guid itemId, Guid userId, short value, DateTimeOffset now) => new()
    {
        QueueItemId = itemId,
        UserId = userId,
        Value = Normalize(value),
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void Change(short value, DateTimeOffset now)
    {
        Value = Normalize(value);
        UpdatedAt = now;
    }

    private static short Normalize(short value) => value >= 0 ? (short)1 : (short)-1;
}

/// <summary>A vote to skip the track that's playing now. Counted towards the Fair Skip threshold.</summary>
public sealed class SkipVote
{
    private SkipVote()
    {
    }

    public Guid QueueItemId { get; private set; }

    public Guid UserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static SkipVote Cast(Guid itemId, Guid userId, DateTimeOffset now) => new()
    {
        QueueItemId = itemId,
        UserId = userId,
        CreatedAt = now,
    };
}
