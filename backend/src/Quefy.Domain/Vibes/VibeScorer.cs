using Quefy.Domain.Catalog;
using Quefy.Domain.Queue;

namespace Quefy.Domain.Vibes;

/// <summary>A feature-based or blended vibe judgement.</summary>
public readonly record struct VibeScore(int Score, VibeVerdict Verdict, string Source);

/// <summary>
/// Numeric half of Vibe Match. Each defined dimension scores 1 inside the target range and decays
/// linearly to 0 at <see cref="Tolerance"/> outside it; the score is the mean over known dimensions.
/// </summary>
public static class VibeScorer
{
    /// <summary>Distance outside the range (on a 0..1 scale) at which a dimension scores 0.</summary>
    public const double Tolerance = 0.35;

    /// <summary>Tempo tolerance in BPM, roughly 0.35 of a typical 100 BPM span.</summary>
    public const double TempoTolerance = 30;

    public const int FitsThreshold = 65;
    public const int BorderlineThreshold = 40;

    /// <summary>Returns null when the track has no overlapping data with the profile.</summary>
    public static double? FeatureFit(VibeProfile profile, Track track)
    {
        var f = track.Features;
        var parts = new List<double>(6);

        void Add(ValueRange? range, double? value, double tolerance)
        {
            if (range is not null && value is not null)
            {
                parts.Add(Math.Max(0, 1 - (range.DistanceTo(value.Value) / tolerance)));
            }
        }

        Add(profile.Energy, f?.Energy, Tolerance);
        Add(profile.Valence, f?.Valence, Tolerance);
        Add(profile.Danceability, f?.Danceability, Tolerance);
        Add(profile.Acousticness, f?.Acousticness, Tolerance);
        Add(profile.Tempo, f?.Tempo ?? track.Bpm, TempoTolerance);

        if (track.ReleaseYear is { } year && (profile.YearFrom is not null || profile.YearTo is not null))
        {
            var inside = (profile.YearFrom is null || year >= profile.YearFrom) && (profile.YearTo is null || year <= profile.YearTo);
            parts.Add(inside ? 1 : 0.2);
        }

        var genreScore = GenreFit(profile, track.Genres);
        if (genreScore is not null)
        {
            parts.Add(genreScore.Value);
        }

        return parts.Count == 0 ? null : parts.Average();
    }

    /// <summary>Weighted blend: the LLM knows songs, features measure them. Either may be missing.</summary>
    public static VibeScore Blend(double? featureFit, int? llmScore)
    {
        if (featureFit is null && llmScore is null)
        {
            return new VibeScore(0, VibeVerdict.Unknown, "none");
        }

        var (score, source) = (featureFit, llmScore) switch
        {
            ({ } f, { } l) => ((int)Math.Round((0.4 * f * 100) + (0.6 * l)), "blend"),
            ({ } f, null) => ((int)Math.Round(f * 100), "features"),
            (null, { } l) => (l, "llm"),
            _ => (0, "none"),
        };

        return new VibeScore(Math.Clamp(score, 0, 100), VerdictFor(score), source);
    }

    public static VibeVerdict VerdictFor(int score) => score switch
    {
        >= FitsThreshold => VibeVerdict.Fits,
        >= BorderlineThreshold => VibeVerdict.Borderline,
        _ => VibeVerdict.Off,
    };

    private static double? GenreFit(VibeProfile profile, string[] genres)
    {
        if (genres.Length == 0 || (profile.IncludeGenres.Length == 0 && profile.ExcludeGenres.Length == 0))
        {
            return null;
        }

        static bool Matches(string genre, string[] list) =>
            list.Any(g => genre.Contains(g, StringComparison.OrdinalIgnoreCase) || g.Contains(genre, StringComparison.OrdinalIgnoreCase));

        if (genres.Any(g => Matches(g, profile.ExcludeGenres)))
        {
            return 0;
        }

        if (profile.IncludeGenres.Length == 0)
        {
            return null;
        }

        return genres.Any(g => Matches(g, profile.IncludeGenres)) ? 1 : 0.5;
    }
}
