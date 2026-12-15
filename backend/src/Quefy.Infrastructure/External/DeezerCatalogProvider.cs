using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Hybrid;
using Quefy.Application.Abstractions;
using Quefy.Domain.Catalog;

namespace Quefy.Infrastructure.External;

/// <summary>
/// Deezer public API (no key; ~50 requests / 5 s per IP). Errors arrive as HTTP 200 with an
/// <c>error</c> object, so they are mapped to exceptions here and counted as upstream failures.
/// </summary>
public sealed class DeezerCatalogProvider(HttpClient http, HybridCache cache) : ICatalogProvider
{
    private static readonly HybridCacheEntryOptions GenreTtl = new() { Expiration = TimeSpan.FromDays(7), LocalCacheExpiration = TimeSpan.FromDays(1) };

    public async Task<IReadOnlyList<TrackMetadata>> SearchAsync(string query, int limit, CancellationToken ct)
    {
        var page = await GetAsync<DzPage<DzTrack>>($"search?q={Uri.EscapeDataString(query)}&limit={limit}", ct);
        return (page?.Data ?? []).Where(t => t.Readable != false).Select(t => Map(t)).ToList();
    }

    public async Task<TrackMetadata?> GetTrackAsync(string providerTrackId, CancellationToken ct)
    {
        var track = await GetAsync<DzTrack>($"track/{Uri.EscapeDataString(providerTrackId)}", ct, notFoundIsNull: true);
        if (track is null)
        {
            return null;
        }

        var genres = track.Album?.Id is { } albumId
            ? await cache.GetOrCreateAsync($"deezer:album-genres:{albumId}", async token => await AlbumGenresAsync(albumId, token), GenreTtl, cancellationToken: ct)
            : [];
        return Map(track, genres);
    }

    public async Task<string?> GetPreviewUrlAsync(string providerTrackId, CancellationToken ct) =>
        (await GetAsync<DzTrack>($"track/{Uri.EscapeDataString(providerTrackId)}", ct, notFoundIsNull: true))?.Preview is { Length: > 0 } preview ? preview : null;

    public async Task<IReadOnlyList<TrackMetadata>> GetRelatedTracksAsync(string providerArtistId, int limit, CancellationToken ct)
    {
        var related = await GetAsync<DzPage<DzArtist>>($"artist/{Uri.EscapeDataString(providerArtistId)}/related?limit=5", ct, notFoundIsNull: true);
        var tops = await Task.WhenAll((related?.Data ?? []).Take(5).Select(a => GetAsync<DzPage<DzTrack>>($"artist/{a.Id}/top?limit=3", ct, notFoundIsNull: true)));
        return tops.SelectMany(p => p?.Data ?? []).Select(t => Map(t)).Take(limit * 3).ToList();
    }

    public async Task<IReadOnlyList<TrackMetadata>> GetArtistRadioAsync(string providerArtistId, int limit, CancellationToken ct)
    {
        var radio = await GetAsync<DzPage<DzTrack>>($"artist/{Uri.EscapeDataString(providerArtistId)}/radio?limit={Math.Clamp(limit, 1, 50)}", ct, notFoundIsNull: true);
        return (radio?.Data ?? []).Select(t => Map(t)).ToList();
    }

    private async Task<string[]> AlbumGenresAsync(long albumId, CancellationToken ct)
    {
        var album = await GetAsync<DzAlbum>($"album/{albumId}", ct, notFoundIsNull: true);
        return album?.Genres?.Data?.Select(g => g.Name.ToLowerInvariant()).Where(n => n.Length > 0).ToArray() ?? [];
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken ct, bool notFoundIsNull = false) where T : class
    {
        using var response = await http.GetAsync(path, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (doc.RootElement.TryGetProperty("error", out var error))
        {
            var code = error.TryGetProperty("code", out var c) && c.TryGetInt32(out var n) ? n : 0;
            if (notFoundIsNull && code == 800)
            {
                return null; // "no data"
            }

            throw new HttpRequestException($"Deezer error {code}: {error}");
        }

        return doc.RootElement.Deserialize<T>(Json);
    }

    private static TrackMetadata Map(DzTrack t, string[]? genres = null) => new()
    {
        Provider = "deezer",
        ProviderTrackId = t.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Title = string.IsNullOrWhiteSpace(t.Title) ? t.TitleShort ?? "Unknown" : t.Title,
        Artist = t.Contributors is { Length: > 1 } contributors
            ? string.Join(", ", contributors.Select(c => c.Name).Distinct().Take(3))
            : t.Artist?.Name ?? "Unknown",
        ProviderArtistId = t.Artist?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Album = t.Album?.Title,
        DurationMs = t.Duration * 1000,
        ArtworkUrl = t.Album?.CoverXl ?? t.Album?.CoverBig,
        ArtworkSmallUrl = t.Album?.CoverMedium ?? t.Album?.CoverSmall,
        Explicit = t.ExplicitLyrics,
        Isrc = string.IsNullOrWhiteSpace(t.Isrc) ? null : t.Isrc,
        Bpm = t.Bpm is > 0 ? t.Bpm : null,
        ReleaseYear = (t.ReleaseDate ?? t.Album?.ReleaseDate) is { Length: >= 4 } date && int.TryParse(date[..4], out var y) && y > 1900 ? y : null,
        Genres = genres,
        PreviewUrl = t.Preview,
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private sealed record DzPage<T>(T[]? Data);

    private sealed record DzArtist(long Id, string Name);

    private sealed record DzGenre(string Name);

    private sealed record DzAlbum(
        long Id,
        string? Title,
        [property: JsonPropertyName("cover_small")] string? CoverSmall,
        [property: JsonPropertyName("cover_medium")] string? CoverMedium,
        [property: JsonPropertyName("cover_big")] string? CoverBig,
        [property: JsonPropertyName("cover_xl")] string? CoverXl,
        [property: JsonPropertyName("release_date")] string? ReleaseDate,
        DzPage<DzGenre>? Genres);

    private sealed record DzTrack(
        long Id,
        bool? Readable,
        string? Title,
        [property: JsonPropertyName("title_short")] string? TitleShort,
        string? Isrc,
        int Duration,
        double? Bpm,
        [property: JsonPropertyName("explicit_lyrics")] bool ExplicitLyrics,
        [property: JsonPropertyName("release_date")] string? ReleaseDate,
        string? Preview,
        DzArtist? Artist,
        DzArtist[]? Contributors,
        DzAlbum? Album);
}
