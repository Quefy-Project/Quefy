using Quefy.Domain.Queue;

namespace Quefy.Domain.Tests;

public class FairPlayRankerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 20, 0, 0, TimeSpan.Zero);
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Dj = Guid.Parse("00000000-0000-0000-0000-0000000000dd");

    private static RankCandidate Item(int n, Guid owner, int minute, int votes = 0, QueueItemSource source = QueueItemSource.Guest, DateTimeOffset? pinned = null) =>
        new(new Guid(n, 0, 0, new byte[8]), owner, source, T0.AddMinutes(minute), pinned, votes, VibeVerdict.Unknown, null);

    [Fact]
    public void Interleaves_owners_so_one_person_cannot_flood_the_queue()
    {
        // A adds three tracks at t=0, B adds one at t=5; ranked at t=6 (the example from PLAN.md §5.1).
        var a1 = Item(1, A, 0);
        var a2 = Item(2, A, 0);
        var a3 = Item(3, A, 0);
        var b1 = Item(4, B, 5);

        var ranked = FairPlayRanker.Rank([a1, a2, a3, b1], [], false, T0.AddMinutes(6));

        Assert.Equal([a1.ItemId, b1.ItemId, a2.ItemId, a3.ItemId], ranked.Select(r => r.ItemId));
        Assert.Equal(2.34, ranked[0].Score);
        Assert.Contains(ranked[2].Factors, f => f.Kind == FairPlayRanker.Kinds.OwnerOrdinal && f.Detail == 2);
    }

    [Fact]
    public void Votes_lift_a_track_above_older_ones()
    {
        var a1 = Item(1, A, 0);
        var b1 = Item(2, B, 5, votes: 2);

        var ranked = FairPlayRanker.Rank([a1, b1], [], false, T0.AddMinutes(6));

        Assert.Equal(b1.ItemId, ranked[0].ItemId);
    }

    [Fact]
    public void Penalizes_owner_with_more_than_a_fair_share_of_recent_airtime()
    {
        var a1 = Item(1, A, 0);
        var b1 = Item(2, B, 0);
        var recent = Enumerable.Repeat(new RecentPlay(A, QueueItemSource.Guest), 7)
            .Concat(Enumerable.Repeat(new RecentPlay(B, QueueItemSource.Guest), 3))
            .ToList();

        var ranked = FairPlayRanker.Rank([a1, b1], recent, false, T0.AddMinutes(3));

        Assert.Equal(b1.ItemId, ranked[0].ItemId);
        var airtime = Assert.Single(ranked[1].Factors, f => f.Kind == FairPlayRanker.Kinds.Airtime);
        Assert.Equal(70, airtime.Detail);
        Assert.Equal(-1.2, airtime.Value);
    }

    [Fact]
    public void Pinned_tracks_come_first_and_ai_dj_tracks_last()
    {
        var human = Item(1, A, 0, votes: 5);
        var pinned = Item(2, B, 10, votes: -3, pinned: T0.AddMinutes(11));
        var dj = Item(3, Dj, -60, votes: 9, source: QueueItemSource.AiDj);

        var ranked = FairPlayRanker.Rank([human, pinned, dj], [], false, T0.AddMinutes(12));

        Assert.Equal([pinned.ItemId, human.ItemId, dj.ItemId], ranked.Select(r => r.ItemId));
        Assert.Equal([1, 2, 3], ranked.Select(r => r.Position));
    }

    [Fact]
    public void Off_vibe_penalty_only_applies_when_enabled()
    {
        var offVibe = Item(1, A, 0) with { Verdict = VibeVerdict.Off, VibeScore = 20 };
        var fits = Item(2, B, 0) with { Verdict = VibeVerdict.Fits, VibeScore = 90 };

        var withPenalty = FairPlayRanker.Rank([offVibe, fits], [], true, T0.AddMinutes(2));
        var without = FairPlayRanker.Rank([offVibe, fits], [], false, T0.AddMinutes(2));

        Assert.Equal(fits.ItemId, withPenalty[0].ItemId);
        Assert.Contains(withPenalty[1].Factors, f => f.Kind == FairPlayRanker.Kinds.OffVibe);
        Assert.Equal(offVibe.ItemId, without[0].ItemId); // tie broken by id: deterministic
    }

    [Fact]
    public void Empty_queue_ranks_to_empty()
    {
        Assert.Empty(FairPlayRanker.Rank([], [], true, T0));
    }
}
