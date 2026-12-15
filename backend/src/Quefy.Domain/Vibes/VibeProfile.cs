using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Quefy.Domain.Vibes;

/// <summary>An inclusive target range on a 0..1 feature scale (or BPM for tempo).</summary>
public sealed record ValueRange(double Min, double Max)
{
    public ValueRange Normalized(double floor, double ceiling)
    {
        var lo = Math.Clamp(Math.Min(Min, Max), floor, ceiling);
        var hi = Math.Clamp(Math.Max(Min, Max), floor, ceiling);
        return new ValueRange(lo, hi);
    }

    public bool Contains(double value) => value >= Min && value <= Max;

    /// <summary>Distance from the nearest edge, 0 when inside.</summary>
    public double DistanceTo(double value) => value < Min ? Min - value : value > Max ? value - Max : 0;
}

/// <summary>
/// The machine-readable vibe a room is aiming for. Compiled from a preset or by the LLM from the host's
/// free-text description, then used both for numeric feature matching and as LLM-judge context.
/// </summary>
public sealed record VibeProfile
{
    public string Name { get; init; } = "";

    /// <summary>One-sentence description shown to guests and given to the LLM judge.</summary>
    public string Summary { get; init; } = "";

    public ValueRange? Energy { get; init; }

    public ValueRange? Valence { get; init; }

    public ValueRange? Danceability { get; init; }

    public ValueRange? Acousticness { get; init; }

    /// <summary>BPM range.</summary>
    public ValueRange? Tempo { get; init; }

    public string[] IncludeGenres { get; init; } = [];

    public string[] ExcludeGenres { get; init; } = [];

    /// <summary>Earliest release year that fits, e.g. 1990 for "90s and later".</summary>
    public int? YearFrom { get; init; }

    public int? YearTo { get; init; }

    public string[] Keywords { get; init; } = [];

    /// <summary>Clamps ranges and trims lists so LLM output can't produce nonsense.</summary>
    public VibeProfile Sanitized() => this with
    {
        Name = Clip(Name, 40),
        Summary = Clip(Summary, 200),
        Energy = Energy?.Normalized(0, 1),
        Valence = Valence?.Normalized(0, 1),
        Danceability = Danceability?.Normalized(0, 1),
        Acousticness = Acousticness?.Normalized(0, 1),
        Tempo = Tempo?.Normalized(40, 220),
        IncludeGenres = CleanList(IncludeGenres),
        ExcludeGenres = CleanList(ExcludeGenres),
        Keywords = CleanList(Keywords),
        YearFrom = YearFrom is >= 1900 and <= 2100 ? YearFrom : null,
        YearTo = YearTo is >= 1900 and <= 2100 ? YearTo : null,
    };

    /// <summary>Stable content hash; evaluations are cached per (track, hash).</summary>
    public string ComputeHash()
    {
        var json = JsonSerializer.Serialize(this with { Name = "" });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..24];
    }

    private static string Clip(string value, int max) => (value ?? "").Trim() is var v && v.Length > max ? v[..max] : v;

    private static string[] CleanList(string[]? list) =>
        (list ?? []).Select(s => Clip(s, 40).ToLowerInvariant()).Where(s => s.Length > 0).Distinct().Take(12).ToArray();
}
