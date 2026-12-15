using System.Collections.Concurrent;

namespace Quefy.Application.Queue;

/// <summary>
/// Token bucket per (room, user): capacity 2, one token refilled every cooldown period. Lets a guest add
/// two songs quickly, then paces them. In-memory; a Redis bucket would replace it when scaling out.
/// </summary>
public sealed class AddThrottle(TimeProvider clock)
{
    public const int Capacity = 2;

    private sealed class Bucket
    {
        public double Tokens = Capacity;
        public DateTimeOffset Updated;
    }

    private readonly ConcurrentDictionary<(Guid Room, Guid User), Bucket> _buckets = new();

    /// <summary>Takes a token, or returns false with the wait until the next one.</summary>
    public bool TryTake(Guid roomId, Guid userId, int cooldownSeconds, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (cooldownSeconds <= 0)
        {
            return true;
        }

        var now = clock.GetUtcNow();
        var bucket = _buckets.GetOrAdd((roomId, userId), _ => new Bucket { Updated = now });
        lock (bucket)
        {
            var refill = (now - bucket.Updated).TotalSeconds / cooldownSeconds;
            bucket.Tokens = Math.Min(Capacity, bucket.Tokens + refill);
            bucket.Updated = now;
            if (bucket.Tokens >= 1)
            {
                bucket.Tokens -= 1;
                return true;
            }

            retryAfter = TimeSpan.FromSeconds(Math.Ceiling((1 - bucket.Tokens) * cooldownSeconds));
            return false;
        }
    }

    /// <summary>Gives a token back when the add failed for another reason.</summary>
    public void Refund(Guid roomId, Guid userId)
    {
        if (_buckets.TryGetValue((roomId, userId), out var bucket))
        {
            lock (bucket)
            {
                bucket.Tokens = Math.Min(Capacity, bucket.Tokens + 1);
            }
        }
    }

    /// <summary>Drops buckets that are full again (idle users).</summary>
    public void Prune(TimeSpan idle)
    {
        var cutoff = clock.GetUtcNow() - idle;
        foreach (var (key, bucket) in _buckets)
        {
            if (bucket.Updated < cutoff)
            {
                _buckets.TryRemove(key, out _);
            }
        }
    }
}
