using Quefy.Domain.Catalog;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Vibes;

namespace Quefy.Domain.Tests;

public class RulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 19, 22, 0, 0, TimeSpan.Zero);

    private static Track MakeTrack(int durationMs = 200_000, bool @explicit = false, AudioFeatures? features = null, string[]? genres = null)
    {
        var track = Track.Create(Guid.NewGuid(), new TrackMetadata
        {
            Provider = "deezer",
            ProviderTrackId = "1",
            Title = "Song",
            Artist = "Artist",
            DurationMs = durationMs,
            Explicit = @explicit,
            Genres = genres,
        }, Now);
        track.Enrich(features, Now);
        return track;
    }

    private static AddRequestContext Ctx(RoomSettings? s = null, RoomRole role = RoomRole.Guest, Track? track = null, int waiting = 0, Guid? queued = null, DateTimeOffset? lastPlayed = null) =>
        new(s ?? RoomSettings.Default, role, track ?? MakeTrack(), waiting, queued, lastPlayed, Now);

    [Theory]
    [InlineData(1, 0.5, 1)]
    [InlineData(2, 0.5, 2)]
    [InlineData(3, 0.5, 2)]
    [InlineData(4, 0.5, 3)]
    [InlineData(10, 0.5, 6)]
    [InlineData(10, 0.3, 4)]
    [InlineData(10, 0.9, 10)]
    [InlineData(0, 0.5, 1)]
    public void Skip_threshold_is_a_strict_majority_by_default(int listeners, double ratio, int expected)
    {
        Assert.Equal(expected, SkipPolicy.Threshold(listeners, ratio));
    }

    [Fact]
    public void Guest_quota_is_enforced_but_hosts_are_exempt()
    {
        var ex = Assert.Throws<QuefyException>(() => QueueRules.EnsureCanAdd(Ctx(waiting: 3)));
        Assert.Equal(Errors.QueueQuotaExceeded, ex.Error);
        QueueRules.EnsureCanAdd(Ctx(role: RoomRole.CoHost, waiting: 30));
    }

    [Fact]
    public void Duplicate_reports_the_existing_item_so_the_client_can_offer_an_upvote()
    {
        var existing = Guid.NewGuid();
        var ex = Assert.Throws<QuefyException>(() => QueueRules.EnsureCanAdd(Ctx(queued: existing)));
        Assert.Equal(Errors.TrackAlreadyQueued, ex.Error);
        Assert.Equal(existing, ex.Extensions["queueItemId"]);
    }

    [Fact]
    public void Recently_played_tracks_are_blocked_until_the_window_passes()
    {
        Assert.Throws<QuefyException>(() => QueueRules.EnsureCanAdd(Ctx(lastPlayed: Now.AddMinutes(-30))));
        QueueRules.EnsureCanAdd(Ctx(lastPlayed: Now.AddMinutes(-61)));
        // hosts and co-hosts may replay a song at once
        QueueRules.EnsureCanAdd(Ctx(role: RoomRole.CoHost, lastPlayed: Now.AddMinutes(-1)));
    }

    [Fact]
    public void Long_and_explicit_tracks_follow_room_settings()
    {
        Assert.Equal(Errors.TrackTooLong, Assert.Throws<QuefyException>(() => QueueRules.EnsureCanAdd(Ctx(track: MakeTrack(durationMs: 11 * 60_000)))).Error);
        var noExplicit = RoomSettings.Default with { AllowExplicit = false };
        Assert.Equal(Errors.ExplicitNotAllowed, Assert.Throws<QuefyException>(() => QueueRules.EnsureCanAdd(Ctx(noExplicit, track: MakeTrack(@explicit: true)))).Error);
    }

    [Fact]
    public void Settings_validation_rejects_out_of_range_values()
    {
        var ex = Assert.Throws<QuefyException>(() => (RoomSettings.Default with { SkipRatio = 0.1 }).Validate());
        Assert.Equal("skipRatio", ex.Extensions["field"]);
    }

    [Fact]
    public void Queue_item_follows_its_state_machine()
    {
        var item = QueueItem.Create(Guid.NewGuid(), Guid.NewGuid(), MakeTrack(), Guid.NewGuid(), QueueItemSource.Guest, Now);
        item.Prime(Now);
        item.StartPlaying(Now);
        item.Finish(Now, EndReason.SkippedByVote);

        Assert.Equal(QueueItemStatus.Skipped, item.Status);
        var ex = Assert.Throws<QuefyException>(() => item.StartPlaying(Now));
        Assert.Equal(Errors.InvalidStateTransition, ex.Error);
    }

    [Fact]
    public void Vibe_features_inside_ranges_fit_and_far_outside_do_not()
    {
        var party = VibePresets.All["party"];
        var banger = MakeTrack(features: new AudioFeatures { Energy = 0.9, Danceability = 0.8, Valence = 0.7, Tempo = 124 }, genres: ["dance"]);
        var lullaby = MakeTrack(features: new AudioFeatures { Energy = 0.05, Danceability = 0.2, Valence = 0.3, Tempo = 62 }, genres: ["ambient"]);

        Assert.Equal(1.0, VibeScorer.FeatureFit(party, banger));
        Assert.True(VibeScorer.FeatureFit(party, lullaby) < 0.3);
        Assert.Equal(VibeVerdict.Fits, VibeScorer.Blend(VibeScorer.FeatureFit(party, banger), 80).Verdict);
        Assert.Equal(VibeVerdict.Off, VibeScorer.Blend(VibeScorer.FeatureFit(party, lullaby), 10).Verdict);
        Assert.Equal(VibeVerdict.Unknown, VibeScorer.Blend(null, null).Verdict);
    }

    [Fact]
    public void Vibe_profile_hash_is_stable_and_ignores_the_display_name()
    {
        var p = VibePresets.All["chill"].Sanitized();
        Assert.Equal(p.ComputeHash(), (p with { Name = "Other" }).ComputeHash());
        Assert.NotEqual(p.ComputeHash(), (p with { Energy = new ValueRange(0, 0.9) }).ComputeHash());
    }

    [Theory]
    [InlineData("k7p-2qx", "K7P2QX", true)]
    [InlineData("K7P 2QX", "K7P2QX", true)]
    [InlineData("K0P2QX", "K0P2QX", false)]
    [InlineData("ABC", "ABC", false)]
    public void Room_codes_normalize_and_validate(string input, string normalized, bool valid)
    {
        Assert.Equal(normalized, RoomCode.Normalize(input));
        Assert.Equal(valid, RoomCode.IsWellFormed(RoomCode.Normalize(input)));
    }
}
