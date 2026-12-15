using Quefy.Application.Catalog;
using Quefy.Domain.Queue;

namespace Quefy.Application.Dj;

/// <summary>A queued or played song as a taste signal for the DJ.</summary>
public sealed record CrowdSong(
    string Title,
    string Artist,
    string? ArtistId,
    string[] Genres,
    int? Year,
    QueueItemSource Source,
    QueueItemStatus Status,
    EndReason? EndReason,
    int Up,
    int Down,
    DateTimeOffset At);

/// <summary>
/// What this crowd actually wants, distilled from its own requests. Guest and host songs are the signal (more with
/// upvotes); the DJ's own picks only count once the crowd upvoted them, so the DJ never feeds on its own guesses.
/// Songs skipped by vote, downvoted, or DJ picks the host threw out become "disliked".
/// </summary>
public sealed record CrowdTaste(
    IReadOnlyList<CrowdSong> Requests,
    IReadOnlyList<string> FavouriteArtists,
    IReadOnlyList<string> Genres,
    string? LanguageMix,
    MusicScript? DominantScript,
    string? Era,
    IReadOnlyList<string> Disliked,
    IReadOnlyList<string> SeedArtistIds)
{
    /// <summary>Share of the crowd's weight a script needs before the DJ keeps to it.</summary>
    public const double DominantShare = 0.65;

    public static readonly CrowdTaste Empty = new([], [], [], null, null, null, [], []);

    public bool IsEmpty => Requests.Count == 0;

    /// <summary>How much a song tells about the crowd's taste: 0 = nothing, negative = they disliked it.</summary>
    public static double Weight(CrowdSong s)
    {
        var net = s.Up - s.Down;
        if (s.EndReason == Domain.Queue.EndReason.SkippedByVote || net < 0)
        {
            return -1;
        }

        if (s.Source == QueueItemSource.AiDj)
        {
            if (s.EndReason is Domain.Queue.EndReason.SkippedByHost or Domain.Queue.EndReason.RemovedByHost || s.Status == QueueItemStatus.Removed)
            {
                return -1;
            }

            return net > 0 ? 0.5 * net : 0;
        }

        // A guest's own removal or a host rejection says nothing about the crowd.
        if (s.Status is QueueItemStatus.Removed or QueueItemStatus.Rejected)
        {
            return 0;
        }

        return 1 + 0.5 * net;
    }

    /// <param name="songs">Newest first.</param>
    public static CrowdTaste From(IReadOnlyList<CrowdSong> songs)
    {
        var weighted = songs.Select(s => (Song: s, Weight: Weight(s))).ToList();
        var liked = weighted.Where(w => w.Weight > 0).ToList();
        var disliked = weighted.Where(w => w.Weight < 0).Select(w => $"{w.Song.Artist} – {w.Song.Title}").Distinct().Take(8).ToList();
        if (liked.Count == 0)
        {
            return Empty with { Disliked = disliked };
        }

        var total = liked.Sum(w => w.Weight);

        var artists = liked
            .GroupBy(w => MusicText.Fold(w.Song.Artist))
            .Select(g => (Name: g.First().Song.Artist, Id: g.Select(w => w.Song.ArtistId).FirstOrDefault(id => id is not null), Weight: g.Sum(w => w.Weight)))
            .OrderByDescending(a => a.Weight)
            .ToList();

        var genres = liked
            .SelectMany(w => w.Song.Genres.Select(g => (Genre: g.Trim().ToLowerInvariant(), w.Weight)))
            .Where(g => g.Genre.Length > 0)
            .GroupBy(g => g.Genre)
            .OrderByDescending(g => g.Sum(x => x.Weight))
            .Select(g => g.Key)
            .Take(5)
            .ToList();

        var languages = liked
            .GroupBy(w => MusicText.LanguageOf(w.Song.Title, w.Song.Artist))
            .Select(g => (Language: g.Key, Share: g.Sum(w => w.Weight) / total))
            .OrderByDescending(l => l.Share)
            .Where(l => l.Share >= 0.1)
            .Take(4)
            .Select(l => $"{l.Language} {Math.Round(l.Share * 100)}%");

        var scripts = liked
            .GroupBy(w => MusicText.ScriptOf(w.Song.Title, w.Song.Artist))
            .Select(g => (Script: g.Key, Share: g.Sum(w => w.Weight) / total))
            .MaxBy(s => s.Share);

        return new CrowdTaste(
            liked.Select(w => w.Song).Take(15).ToList(),
            artists.Select(a => a.Name).Take(8).ToList(),
            genres,
            string.Join(", ", languages),
            // One song is an anecdote, not a crowd: wait for some weight before steering by script.
            total >= 3 && scripts.Share >= DominantShare && scripts.Script != MusicScript.Other ? scripts.Script : null,
            EraOf(liked.Where(w => w.Song.Year is > 1900).Select(w => w.Song.Year!.Value).ToList()),
            disliked,
            artists.Select(a => a.Id).OfType<string>().Take(3).ToList());
    }

    /// <summary>The middle 80 % of release years ("2016–2023"), when at least three are known.</summary>
    private static string? EraOf(List<int> years)
    {
        if (years.Count < 3)
        {
            return null;
        }

        years.Sort();
        var lo = years[(int)Math.Floor((years.Count - 1) * 0.1)];
        var hi = years[(int)Math.Ceiling((years.Count - 1) * 0.9)];
        return lo == hi ? lo.ToString() : $"{lo}–{hi}";
    }
}
