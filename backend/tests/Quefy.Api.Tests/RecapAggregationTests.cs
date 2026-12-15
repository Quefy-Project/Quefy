using Quefy.Application.Contracts;
using Quefy.Application.Rooms;
using Quefy.Domain.Catalog;
using Quefy.Domain.Queue;

namespace Quefy.Api.Tests;

public class RecapAggregationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 20, 20, 0, 0, TimeSpan.Zero);
    private static readonly Guid Alex = Guid.NewGuid();
    private static readonly Guid Sam = Guid.NewGuid();
    private static readonly Guid Dj = Guid.NewGuid();

    private static readonly Dictionary<Guid, PersonDto> People = new()
    {
        [Alex] = new(Alex, "Alex", "#FF3B30"),
        [Sam] = new(Sam, "Sam", "#0A84FF"),
        [Dj] = new(Dj, "Quefy DJ", "#8E8E93"),
    };

    private static QueueItem Played(Guid by, QueueItemSource source, int minute, int durationSec, int listenedSec, params short[] votes)
    {
        var track = Track.Create(Guid.NewGuid(), new TrackMetadata { Provider = "test", ProviderTrackId = Guid.NewGuid().ToString(), Title = $"Song {minute}", Artist = "Artist", DurationMs = durationSec * 1000 }, T0);
        var item = QueueItem.Create(Guid.NewGuid(), Guid.NewGuid(), track, by, source, T0);
        var start = T0.AddMinutes(minute);
        item.StartPlaying(start);
        item.Finish(start.AddSeconds(listenedSec), EndReason.Completed);
        foreach (var v in votes)
        {
            item.Votes.Add(Vote.Cast(item.Id, Guid.NewGuid(), v, T0));
        }

        return item;
    }

    [Fact]
    public void Counts_listened_minutes_votes_and_contributors()
    {
        var items = new List<QueueItem>
        {
            Played(Alex, QueueItemSource.Guest, 0, 180, 180, 1, 1, -1),
            Played(Sam, QueueItemSource.Guest, 4, 200, 60, 1),
            Played(Dj, QueueItemSource.AiDj, 8, 120, 120),
            Played(Alex, QueueItemSource.Guest, 11, 240, 300, 1, 1, 1),
        };

        var recap = RecapService.Aggregate(Guid.NewGuid(), "Party", "ABC234", false, T0, T0.AddHours(1), items, People, memberCount: 3, votesCast: 7, vibeName: "party");

        Assert.Equal(4, recap.SongsPlayed);
        Assert.Equal(1, recap.AiDjSongs);
        // 180 + 60 + 120 + min(300, 240) = 600 s
        Assert.Equal(10, recap.MinutesPlayed);
        Assert.Equal("Song 11", recap.TopTracks[0].Track.Title);
        Assert.Equal(["Alex", "Sam"], recap.TopContributors.Select(c => c.Person.DisplayName));
        Assert.Equal(2, recap.TopContributors[0].SongsPlayed);
        Assert.Equal("Song 0", recap.FirstSong!.Track.Title);
        Assert.Equal("Song 11", recap.LastSong!.Track.Title);
        Assert.Null(recap.TopTracks.First(t => t.Source == QueueItemSource.AiDj).AddedBy);
    }

    [Fact]
    public void Empty_party_has_zeroes_and_no_highlights()
    {
        var recap = RecapService.Aggregate(Guid.NewGuid(), "Quiet", "ZZZ234", true, T0, null, [], People, 1, 0, null);

        Assert.Equal(0, recap.SongsPlayed);
        Assert.Empty(recap.TopTracks);
        Assert.Null(recap.FirstSong);
        Assert.Null(recap.LastSong);
    }
}
