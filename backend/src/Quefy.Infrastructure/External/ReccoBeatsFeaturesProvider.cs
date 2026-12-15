using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Quefy.Application.Abstractions;
using Quefy.Domain.Catalog;

namespace Quefy.Infrastructure.External;

/// <summary>
/// ReccoBeats (no key): Spotify-style audio features looked up by ISRC. The response's <c>href</c>
/// points at the Spotify track, which gives Quefy the Spotify id for the bridge for free.
/// </summary>
public sealed class ReccoBeatsFeaturesProvider(HttpClient http) : IAudioFeaturesProvider
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(AudioFeatures? Features, string? SpotifyId)> GetByIsrcAsync(string isrc, CancellationToken ct)
    {
        using var response = await http.GetAsync($"v1/audio-features?ids={Uri.EscapeDataString(isrc)}", ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
        {
            return (null, null);
        }

        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadFromJsonAsync<Page>(Json, ct);
        var row = page?.Content?.FirstOrDefault(r => string.Equals(r.Isrc, isrc, StringComparison.OrdinalIgnoreCase)) ?? page?.Content?.FirstOrDefault();
        if (row is null)
        {
            return (null, null);
        }

        var features = new AudioFeatures
        {
            Energy = row.Energy,
            Valence = row.Valence,
            Danceability = row.Danceability,
            Tempo = row.Tempo,
            Acousticness = row.Acousticness,
            Instrumentalness = row.Instrumentalness,
            Speechiness = row.Speechiness,
            Loudness = row.Loudness,
            Source = "reccobeats",
        };

        return (features, SpotifyId(row.Href));
    }

    private static string? SpotifyId(string? href)
    {
        const string marker = "open.spotify.com/track/";
        var i = href?.IndexOf(marker, StringComparison.Ordinal) ?? -1;
        if (i < 0)
        {
            return null;
        }

        var id = href![(i + marker.Length)..].Split('?', '/')[0];
        return id.Length is >= 15 and <= 32 && id.All(char.IsLetterOrDigit) ? id : null;
    }

    private sealed record Row(
        string? Href,
        string? Isrc,
        double? Acousticness,
        double? Danceability,
        double? Energy,
        double? Instrumentalness,
        double? Loudness,
        double? Speechiness,
        double? Tempo,
        double? Valence);

    private sealed record Page(Row[]? Content);
}
