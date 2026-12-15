namespace Quefy.Domain.Catalog;

/// <summary>
/// Spotify-style audio features (0..1 except tempo in BPM and loudness in dB).
/// Source records where they came from ("reccobeats", "deezer-bpm").
/// </summary>
public sealed record AudioFeatures
{
    public double? Energy { get; init; }

    public double? Valence { get; init; }

    public double? Danceability { get; init; }

    public double? Tempo { get; init; }

    public double? Acousticness { get; init; }

    public double? Instrumentalness { get; init; }

    public double? Speechiness { get; init; }

    public double? Loudness { get; init; }

    public string Source { get; init; } = "unknown";
}

/// <summary>
/// A cached catalog track. The canonical identity is (Provider, ProviderTrackId); ISRC links it to
/// other services (ReccoBeats, Spotify).
/// </summary>
public sealed class Track
{
    private Track()
    {
    }

    public Guid Id { get; private set; }

    public string Provider { get; private set; } = "deezer";

    public string ProviderTrackId { get; private set; } = "";

    public string? Isrc { get; private set; }

    /// <summary>Spotify base-62 id, resolved lazily (ReccoBeats or the Spotify bridge).</summary>
    public string? SpotifyId { get; private set; }

    public string Title { get; private set; } = "";

    public string Artist { get; private set; } = "";

    public string? ProviderArtistId { get; private set; }

    public string? Album { get; private set; }

    public int DurationMs { get; private set; }

    public string? ArtworkUrl { get; private set; }

    public string? ArtworkSmallUrl { get; private set; }

    /// <summary>Dominant artwork colour (#RRGGBB) used to tint the content layer.</summary>
    public string? ArtworkColor { get; private set; }

    public bool Explicit { get; private set; }

    public double? Bpm { get; private set; }

    public int? ReleaseYear { get; private set; }

    public string[] Genres { get; private set; } = [];

    public AudioFeatures? Features { get; private set; }

    public DateTimeOffset? EnrichedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastUsedAt { get; private set; }

    /// <summary>"spotify:track:…" when known.</summary>
    public string? SpotifyUri => SpotifyId is null ? null : $"spotify:track:{SpotifyId}";

    public string Ref => $"{Provider}:{ProviderTrackId}";

    public static Track Create(Guid id, TrackMetadata m, DateTimeOffset now)
    {
        var track = new Track { Id = id, Provider = m.Provider, ProviderTrackId = m.ProviderTrackId, CreatedAt = now };
        track.Apply(m, now);
        return track;
    }

    /// <summary>Refreshes provider metadata without losing enrichment.</summary>
    public void Apply(TrackMetadata m, DateTimeOffset now)
    {
        Title = Truncate(m.Title, 300);
        Artist = Truncate(m.Artist, 300);
        ProviderArtistId = m.ProviderArtistId;
        Album = m.Album is null ? null : Truncate(m.Album, 300);
        DurationMs = m.DurationMs;
        ArtworkUrl = m.ArtworkUrl;
        ArtworkSmallUrl = m.ArtworkSmallUrl;
        Explicit = m.Explicit;
        Isrc = m.Isrc ?? Isrc;
        Bpm = m.Bpm is > 0 ? m.Bpm : Bpm;
        ReleaseYear = m.ReleaseYear ?? ReleaseYear;
        if (m.Genres is { Length: > 0 })
        {
            Genres = m.Genres;
        }

        LastUsedAt = now;
    }

    public void Touch(DateTimeOffset now) => LastUsedAt = now;

    public void SetSpotifyId(string? spotifyId)
    {
        if (!string.IsNullOrWhiteSpace(spotifyId))
        {
            SpotifyId = spotifyId;
        }
    }

    public void SetArtworkColor(string? color) => ArtworkColor = color ?? ArtworkColor;

    public void Enrich(AudioFeatures? features, DateTimeOffset now)
    {
        if (features is not null)
        {
            Features = features;
        }
        else if (Features is null && Bpm is > 0)
        {
            Features = new AudioFeatures { Tempo = Bpm, Source = "deezer-bpm" };
        }

        EnrichedAt = now;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>Provider-neutral metadata as returned by a catalog search.</summary>
public sealed record TrackMetadata
{
    public required string Provider { get; init; }

    public required string ProviderTrackId { get; init; }

    public required string Title { get; init; }

    public required string Artist { get; init; }

    public string? ProviderArtistId { get; init; }

    public string? Album { get; init; }

    public int DurationMs { get; init; }

    public string? ArtworkUrl { get; init; }

    public string? ArtworkSmallUrl { get; init; }

    public bool Explicit { get; init; }

    public string? Isrc { get; init; }

    public double? Bpm { get; init; }

    public int? ReleaseYear { get; init; }

    public string[]? Genres { get; init; }

    public string? PreviewUrl { get; init; }

    public string Ref => $"{Provider}:{ProviderTrackId}";
}
