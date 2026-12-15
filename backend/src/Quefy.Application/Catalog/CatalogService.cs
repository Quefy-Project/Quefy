using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Domain.Catalog;
using Quefy.Domain.Common;

namespace Quefy.Application.Catalog;

/// <summary>
/// Catalog façade with cache-aside + single-flight (HybridCache stampede protection): twenty guests
/// typing the same query cause one upstream call.
/// </summary>
public sealed class CatalogService(ICatalogProvider provider, HybridCache cache, ILogger<CatalogService> log)
{
    private static readonly HybridCacheEntryOptions SearchTtl = new() { Expiration = TimeSpan.FromMinutes(15), LocalCacheExpiration = TimeSpan.FromMinutes(15) };
    private static readonly HybridCacheEntryOptions TrackTtl = new() { Expiration = TimeSpan.FromHours(6), LocalCacheExpiration = TimeSpan.FromHours(6) };
    private static readonly HybridCacheEntryOptions RadioTtl = new() { Expiration = TimeSpan.FromMinutes(30), LocalCacheExpiration = TimeSpan.FromMinutes(30) };
    private static readonly HybridCacheEntryOptions PreviewTtl = new() { Expiration = TimeSpan.FromMinutes(10), LocalCacheExpiration = TimeSpan.FromMinutes(10) };

    public async Task<SearchResponse> SearchAsync(string query, int limit, CancellationToken ct)
    {
        var q = Normalize(query);
        if (q.Length < 2)
        {
            return new SearchResponse(q, []);
        }

        limit = Math.Clamp(limit, 1, 50);
        var hit = true;
        var results = await cache.GetOrCreateAsync(
            $"search:{limit}:{q.ToLowerInvariant()}",
            async token =>
            {
                hit = false;
                return await UpstreamAsync(() => provider.SearchAsync(q, limit, token), "search");
            },
            SearchTtl,
            cancellationToken: ct);

        QuefyTelemetry.SearchRequests.Add(1, new KeyValuePair<string, object?>("cache", hit ? "hit" : "miss"));
        if (results.Count < Math.Min(limit, 3) && RelaxedQueries(q) is { Count: > 0 } relaxed)
        {
            var more = await Task.WhenAll(relaxed.Select(r => RelaxedSearchAsync(r, ct)));
            results = RankRelaxed(q, results.Concat(more.SelectMany(m => m)), limit);
        }

        return new SearchResponse(q, results.Select(r => r.ToCatalogDto()).ToList());
    }

    /// <summary>
    /// The provider ANDs every word, so one word in another script or spelling ("kalush стефанія" for "KALUSH – Stefania",
    /// "j balvin mi gente") empties the list. Then each half of the words is searched on its own.
    /// </summary>
    public static IReadOnlyList<string> RelaxedQueries(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
        {
            return [];
        }

        var half = (words.Length + 1) / 2;
        return new[] { string.Join(' ', words[..half]), string.Join(' ', words[half..]) }.Where(w => w.Length >= 2).Distinct().ToList();
    }

    /// <summary>Results that contain most of the query's words (transliteration-aware), best first.</summary>
    public static IReadOnlyList<TrackMetadata> RankRelaxed(string query, IEnumerable<TrackMetadata> candidates, int limit)
    {
        var want = MusicText.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        var needed = Math.Max(1, (want.Length + 1) / 2);
        return candidates
            .DistinctBy(t => t.Ref)
            .Select((t, order) => (Track: t, Score: Overlap(t), Order: order))
            .Where(x => x.Score >= needed)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Order)
            .Select(x => x.Track)
            .Take(limit)
            .ToList();

        int Overlap(TrackMetadata t)
        {
            var have = MusicText.Fold($"{t.Artist} {t.Title} {t.Album}").Split(' ').ToHashSet();
            return want.Count(w => have.Contains(w) || have.Any(h => h.Length >= 4 && w.Length >= 4 && (h.StartsWith(w) || w.StartsWith(h))));
        }
    }

    private async Task<IReadOnlyList<TrackMetadata>> RelaxedSearchAsync(string query, CancellationToken ct)
    {
        try
        {
            return await cache.GetOrCreateAsync(
                $"search:25:{query.ToLowerInvariant()}",
                async token => await UpstreamAsync(() => provider.SearchAsync(query, 25, token), "search"),
                SearchTtl,
                cancellationToken: ct);
        }
        catch (QuefyException)
        {
            return [];
        }
    }

    /// <summary>Full metadata for a catalog reference like "deezer:953097".</summary>
    public async Task<TrackMetadata> GetTrackAsync(string trackRef, CancellationToken ct)
    {
        var id = ParseRef(trackRef);
        var meta = await cache.GetOrCreateAsync(
            $"track:{id}",
            async token => await UpstreamAsync(() => provider.GetTrackAsync(id, token), "track"),
            TrackTtl,
            cancellationToken: ct);

        return meta ?? throw new QuefyException(Errors.TrackNotFound);
    }

    public async Task<string?> GetPreviewUrlAsync(string trackRef, CancellationToken ct)
    {
        var id = ParseRef(trackRef);
        return await cache.GetOrCreateAsync(
            $"preview:{id}",
            async token => await UpstreamAsync(() => provider.GetPreviewUrlAsync(id, token), "preview"),
            PreviewTtl,
            cancellationToken: ct);
    }

    public Task<IReadOnlyList<TrackMetadata>> RelatedAsync(string artistId, int limit, CancellationToken ct) =>
        cache.GetOrCreateAsync(
            $"related:{artistId}:{limit}",
            async token => await UpstreamAsync(() => provider.GetRelatedTracksAsync(artistId, limit, token), "related"),
            TrackTtl,
            cancellationToken: ct).AsTask();

    /// <summary>Artist radio, cached briefly: the provider reshuffles it, and a party should get a fresh pool now and then.</summary>
    public Task<IReadOnlyList<TrackMetadata>> RadioAsync(string artistId, int limit, CancellationToken ct) =>
        cache.GetOrCreateAsync(
            $"radio:{artistId}:{limit}",
            async token => await UpstreamAsync(() => provider.GetArtistRadioAsync(artistId, limit, token), "radio"),
            RadioTtl,
            cancellationToken: ct).AsTask();

    public static string ParseRef(string trackRef)
    {
        var parts = (trackRef ?? "").Split(':', 2);
        if (parts.Length != 2 || parts[0] != "deezer" || !long.TryParse(parts[1], out var n) || n <= 0)
        {
            throw new QuefyException(Errors.ValidationFailed, "trackRef must look like \"deezer:123\".").With("field", "trackRef");
        }

        return parts[1];
    }

    private static string Normalize(string query) =>
        string.Join(' ', (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is var q && q.Length > 100 ? q[..100] : q;

    private async Task<T> UpstreamAsync<T>(Func<Task<T>> call, string operation)
    {
        try
        {
            var result = await call();
            Count(operation, "ok");
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException || ex.GetType().Name.Contains("BrokenCircuit"))
        {
            Count(operation, "error");
            log.LogWarning(ex, "Catalog {Operation} failed", operation);
            throw new QuefyException(Errors.UpstreamUnavailable);
        }
    }

    private static void Count(string operation, string outcome) =>
        QuefyTelemetry.CatalogRequests.Add(1,
            new KeyValuePair<string, object?>("provider", "deezer"),
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("outcome", outcome));
}

/// <summary>Insert-or-update of catalog tracks, outside room transactions so a unique race can be retried safely.</summary>
public sealed class TrackStore(IAppDbContext db, TimeProvider clock)
{
    public async Task<Track> UpsertAsync(TrackMetadata meta, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var now = clock.GetUtcNow();
            var track = await db.Tracks.FirstOrDefaultAsync(t => t.Provider == meta.Provider && t.ProviderTrackId == meta.ProviderTrackId, ct);
            if (track is null)
            {
                track = Track.Create(Ids.New(), meta, now);
                db.Tracks.Add(track);
            }
            else
            {
                track.Apply(meta, now);
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return track;
            }
            catch (DbUpdateException ex) when (attempt == 0 && db.IsUniqueViolation(ex))
            {
                // Another request inserted the same track first; detach and load theirs.
                if (db is DbContext context)
                {
                    context.Entry(track).State = EntityState.Detached;
                }
            }
        }
    }
}
