using System.Collections.Concurrent;
using System.Text.Json;
using Quefy.Application.Abstractions;
using Quefy.Domain.Catalog;

namespace Quefy.Api.Tests.Integration;

/// <summary>
/// A tiny Deezer: three scenes (Russian rap/pop, Ukrainian pop, global pop), artist radio and related graphs, and
/// Deezer's literal search (every word must appear as written, so "kalush стефанія" finds nothing by itself).
/// </summary>
public sealed class FakeCatalog : ICatalogProvider
{
    public sealed record Song(long Id, string Artist, string ArtistId, string Title, bool Explicit = false, int Year = 2018, string Genre = "pop")
    {
        public string Ref => $"deezer:{Id}";

        public TrackMetadata Meta => new()
        {
            Provider = "deezer",
            ProviderTrackId = Id.ToString(),
            Title = Title,
            Artist = Artist,
            ProviderArtistId = ArtistId,
            Album = Title,
            DurationMs = 200_000,
            Explicit = Explicit,
            ReleaseYear = Year,
            Genres = [Genre],
            Isrc = $"TEST{Id:D8}",
        };
    }

    public static readonly Song Motylek = new(101, "Макс Корж", "korzh", "Мотылёк", Year: 2016, Genre: "rap/hip hop");
    public static readonly Song Endorfin = new(102, "Макс Корж", "korzh", "Эндорфин", Year: 2017, Genre: "rap/hip hop");
    public static readonly Song Polozhenie = new(103, "Скриптонит", "skryptonite", "Положение", Year: 2017, Genre: "rap/hip hop");
    public static readonly Song Vecherinka = new(104, "Скриптонит", "skryptonite", "Вечеринка", Explicit: true, Genre: "rap/hip hop");
    public static readonly Song Gorod = new(105, "Oxxxymiron", "oxxxymiron", "Город под подошвой", Explicit: true, Year: 2015, Genre: "rap/hip hop");
    public static readonly Song Sansara = new(106, "Баста", "basta", "Сансара", Year: 2017, Genre: "rap/hip hop");
    public static readonly Song Tantsy = new(107, "ATL", "atl", "Танцы", Year: 2019, Genre: "rap/hip hop");
    public static readonly Song Pulya = new(108, "Хаски", "husky", "Пуля-дура", Year: 2017, Genre: "rap/hip hop");
    public static readonly Song Levitating = new(201, "Dua Lipa", "dualipa", "Levitating", Year: 2020);
    public static readonly Song Physical = new(202, "Dua Lipa", "dualipa", "Physical", Year: 2020);
    public static readonly Song OneKiss = new(203, "Calvin Harris", "calvin", "One Kiss", Year: 2018, Genre: "dance");
    public static readonly Song Stefania = new(301, "KALUSH", "kalush", "Stefania (Kalush Orchestra)", Year: 2022);
    public static readonly Song Dodomu = new(302, "KALUSH", "kalush", "Dodomu", Year: 2021);
    public static readonly Song Shum = new(303, "Go_A", "goa", "Шум", Year: 2021);

    private static readonly Song[] All = [Motylek, Endorfin, Polozhenie, Vecherinka, Gorod, Sansara, Tantsy, Pulya, Levitating, Physical, OneKiss, Stefania, Dodomu, Shum];

    /// <summary>Artist radio: the artist's own songs plus neighbours (one off-scene stray, like the real thing).</summary>
    private static readonly Dictionary<string, Song[]> Radio = new()
    {
        ["korzh"] = [Endorfin, Vecherinka, Sansara, Tantsy, Levitating, Pulya],
        ["skryptonite"] = [Vecherinka, Sansara, Pulya, Endorfin],
        ["oxxxymiron"] = [Pulya, Sansara, Tantsy],
        ["kalush"] = [Dodomu, Shum],
    };

    private static readonly Dictionary<string, Song[]> Related = new()
    {
        ["korzh"] = [Tantsy, Sansara],
    };

    public ConcurrentQueue<string> Searches { get; } = new();

    public Task<IReadOnlyList<TrackMetadata>> SearchAsync(string query, int limit, CancellationToken ct)
    {
        Searches.Enqueue(query);
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IReadOnlyList<TrackMetadata> hits = All
            .Where(s => words.All(w => $"{s.Artist} {s.Title}".ToLowerInvariant().Contains(w)))
            .Take(limit)
            .Select(s => s.Meta)
            .ToList();
        return Task.FromResult(hits);
    }

    public Task<TrackMetadata?> GetTrackAsync(string providerTrackId, CancellationToken ct) =>
        Task.FromResult(All.FirstOrDefault(s => s.Id.ToString() == providerTrackId)?.Meta);

    public Task<string?> GetPreviewUrlAsync(string providerTrackId, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<IReadOnlyList<TrackMetadata>> GetRelatedTracksAsync(string providerArtistId, int limit, CancellationToken ct) =>
        Task.FromResult(Lookup(Related, providerArtistId));

    public Task<IReadOnlyList<TrackMetadata>> GetArtistRadioAsync(string providerArtistId, int limit, CancellationToken ct) =>
        Task.FromResult(Lookup(Radio, providerArtistId));

    private static IReadOnlyList<TrackMetadata> Lookup(Dictionary<string, Song[]> graph, string artistId) =>
        graph.TryGetValue(artistId, out var songs) ? songs.Select(s => s.Meta).ToList() : [];
}

/// <summary>
/// A scripted LLM. <see cref="DjPicks"/> answers the DJ by looking at the request it got (e.g. the candidate ids it
/// was offered); other purposes (vibe judge, compile) get nothing, which the app treats as "AI unavailable".
/// </summary>
public sealed class FakeLanguageModel : ILanguageModel
{
    public bool IsConfigured { get; set; } = true;

    public ConcurrentQueue<LlmRequest> Requests { get; } = new();

    /// <summary>Returns the DJ's picks (artist, title, language, reason, id) for a dj_suggest request.</summary>
    public Func<LlmRequest, IEnumerable<object>>? DjPicks { get; set; }

    public Task<T?> CompleteJsonAsync<T>(LlmRequest request, CancellationToken ct) where T : class
    {
        Requests.Enqueue(request);
        if (request.Purpose != "dj_suggest" || DjPicks is null)
        {
            return Task.FromResult<T?>(null);
        }

        var json = JsonSerializer.Serialize(new { suggestions = DjPicks(request) });
        return Task.FromResult(JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    /// <summary>The candidate id the DJ was offered for a song, from the user message.</summary>
    public static string? CandidateId(LlmRequest request, FakeCatalog.Song song)
    {
        using var doc = JsonDocument.Parse(request.User);
        return doc.RootElement.GetProperty("candidates").EnumerateArray()
            .FirstOrDefault(c => c.GetProperty("artist").GetString() == song.Artist && c.GetProperty("title").GetString() == song.Title) is { ValueKind: JsonValueKind.Object } hit
            ? hit.GetProperty("id").GetString()
            : null;
    }
}
