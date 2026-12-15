using Quefy.Domain.Catalog;
using Quefy.Domain.Common;
using Quefy.Domain.Rooms;

namespace Quefy.Domain.Queue;

/// <summary>Everything needed to decide whether a member may add a track right now.</summary>
public sealed record AddRequestContext(
    RoomSettings Settings,
    RoomRole Role,
    Track Track,
    int RequesterWaitingCount,
    Guid? AlreadyQueuedItemId,
    DateTimeOffset? LastPlayedAt,
    DateTimeOffset Now);

/// <summary>Anti-spam rules of AI Fair-Play. Hosts and co-hosts are exempt from the quota and the no-repeat window (they can replay a song).</summary>
public static class QueueRules
{
    public static void EnsureCanAdd(AddRequestContext ctx)
    {
        var s = ctx.Settings;
        var isModerator = ctx.Role >= RoomRole.CoHost;

        if (!s.GuestsCanAdd && !isModerator)
        {
            throw new QuefyException(Errors.GuestsCannotAdd);
        }

        if (ctx.AlreadyQueuedItemId is { } existing)
        {
            throw new QuefyException(Errors.TrackAlreadyQueued).With("queueItemId", existing);
        }

        if (!isModerator && ctx.LastPlayedAt is { } playedAt && s.RecentRepeatMinutes > 0 && ctx.Now - playedAt < TimeSpan.FromMinutes(s.RecentRepeatMinutes))
        {
            var availableAt = playedAt.AddMinutes(s.RecentRepeatMinutes);
            throw new QuefyException(Errors.TrackRecentlyPlayed).With("availableAt", availableAt);
        }

        if (ctx.Track.DurationMs > s.MaxTrackMinutes * 60_000)
        {
            throw new QuefyException(Errors.TrackTooLong).With("maxMinutes", s.MaxTrackMinutes);
        }

        if (ctx.Track.Explicit && !s.AllowExplicit)
        {
            throw new QuefyException(Errors.ExplicitNotAllowed);
        }

        if (!isModerator && ctx.RequesterWaitingCount >= s.MaxPendingPerGuest)
        {
            throw new QuefyException(Errors.QueueQuotaExceeded).With("limit", s.MaxPendingPerGuest);
        }
    }
}

/// <summary>Fair Skip: a strict majority (by default) of active listeners skips the current track.</summary>
public static class SkipPolicy
{
    public static int Threshold(int activeListeners, double ratio)
    {
        var listeners = Math.Max(1, activeListeners);
        return Math.Min(listeners, (int)Math.Floor(listeners * ratio) + 1);
    }
}
