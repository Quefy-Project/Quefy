using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using Quefy.Application.Ai;
using Quefy.Application.Catalog;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Application.Vibes;
using Quefy.Domain.Catalog;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Vibes;

namespace Quefy.Application.Dj;

/// <summary>
/// Quefy DJ: LLM suggestions grounded in what this crowd requested and upvoted (<see cref="CrowdTaste"/>) and in the
/// catalog's related-artists graph, resolved against the real catalog and filtered by the room's rules. Without an
/// LLM it falls back to related artists' top tracks.
/// </summary>
public sealed partial class DjService(
    IAppDbContext db,
    RoomAccess access,
    ILanguageModel llm,
    CatalogService catalog,
    TrackStore tracks,
    RoomBroadcaster broadcaster,
    PlaybackOrchestrator orchestrator,
    TrackProcessingQueue processing,
    TimeProvider clock,
    ILogger<DjService> log)
{
    private const int AutofillCount = 2;

    /// <summary>How many of the last played songs' artists autofill won't play again right away.</summary>
    private const int FreshDepth = 4;

    /// <summary>Items looked at for the crowd's taste and for "don't repeat" (newest first).</summary>
    private const int HistoryDepth = 60;

    private sealed record Context(
        Room Room,
        Vibe? Vibe,
        string Language,
        CrowdTaste Taste,
        string? NowPlaying,
        List<string> RecentlyPlayed,
        List<string> Queued,
        HashSet<string> ExcludedRefs,
        IReadOnlyList<string> FreshArtists);

    private sealed record Candidate(CatalogTrackDto Track, string? Reason, string? Language = null, bool FromPool = false);

    public async Task<DjSuggestResponse> SuggestAsync(Guid roomId, Guid userId, string? prompt, string? intent, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct);
        var context = await LoadContextAsync(roomId, userId, ct);
        context.Room.EnsureActive();

        // Free text may ask for something outside the crowd's usual music ("some 80s English rock"): then the request wins.
        var freeText = string.IsNullOrWhiteSpace(prompt) ? null : prompt.Trim();
        var request = AiPrompts.DjIntent(intent) ?? freeText;
        var (source, candidates) = await FindAsync(context, 6, request, steerByCrowd: freeText is null || intent is not null, ct);
        return new DjSuggestResponse(source, candidates.Select(c => new DjSuggestionDto(c.Track, c.Reason)).ToList());
    }

    public async Task AutofillAsync(Guid roomId, CancellationToken ct)
    {
        var context = await LoadContextAsync(roomId, null, ct);
        if (!context.Room.IsActive || !context.Room.Settings.AutoFill)
        {
            return;
        }

        // A DJ never plays the same artist back to back: skip anyone just played or already lined up.
        var (source, candidates) = await FindAsync(context, 4, null, steerByCrowd: true, ct, avoidFreshArtists: true);
        var picked = new List<(Track Track, string? Reason)>();
        foreach (var candidate in candidates)
        {
            if (picked.Count == AutofillCount)
            {
                break;
            }

            try
            {
                var meta = await catalog.GetTrackAsync(candidate.Track.Ref, ct);
                picked.Add((await tracks.UpsertAsync(meta, ct), candidate.Reason));
            }
            catch (QuefyException)
            {
                // Catalog hiccup for one suggestion; try the next.
            }
        }

        var now = clock.GetUtcNow();
        var added = new List<QueueItem>();
        await using (var tx = await db.BeginTransactionAsync(ct))
        {
            await db.LockRoomAsync(roomId, ct);
            var room = await db.Rooms.FirstAsync(r => r.Id == roomId, ct);
            if (!room.IsActive)
            {
                return;
            }

            room.MarkAutofill(now);
            var stillEmpty = !await db.QueueItems.AnyAsync(i => i.RoomId == roomId && (i.Status == QueueItemStatus.Pending || i.Status == QueueItemStatus.Next), ct);
            if (stillEmpty)
            {
                foreach (var (track, reason) in picked)
                {
                    var item = QueueItem.Create(Ids.New(), roomId, track, Ids.DjUserId, QueueItemSource.AiDj, now, reason);
                    db.QueueItems.Add(item);
                    added.Add(item);
                }

                EventLog.Add(db, roomId, null, RoomEventTypes.DjAutofill, new { source, count = added.Count }, now);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (added.Count == 0)
        {
            return;
        }

        QuefyTelemetry.DjTracksAdded.Add(added.Count, new KeyValuePair<string, object?>("strategy", source));
        foreach (var item in added)
        {
            processing.Enqueue(new TrackJob(roomId, item.Id, item.TrackId, now));
        }

        broadcaster.Publish(roomId, RoomParts.Queue);
        await orchestrator.NudgeAsync(roomId);
    }

    private async Task<(string Source, List<Candidate> Items)> FindAsync(Context context, int count, string? request, bool steerByCrowd, CancellationToken ct, bool avoidFreshArtists = false)
    {
        bool Fresh(Candidate c) => avoidFreshArtists && IsFreshArtist(c.Track.Artist, context.FreshArtists);
        var settings = context.Room.Settings;
        // Retrieve, then rank: real tracks from the catalog's radio/related graph around the crowd's favourites are the
        // candidates; the LLM ranks and explains them (it knows artists far better than their exact song titles).
        var pool = await CandidatePoolAsync(context, ct);
        var dominant = steerByCrowd ? context.Taste.DominantScript : null;
        // Artists the DJ may pick in any script: the crowd's own, and pool artists that are themselves on-scene
        // (radio strays don't count).
        var known = context.Taste.FavouriteArtists
            .Concat(pool.Where(c => dominant is null || MusicText.ScriptOf(c.Track.Title, c.Track.Artist) == dominant).Select(c => c.Track.Artist))
            .Select(MusicText.Fold)
            .ToHashSet();

        var results = new List<Candidate>();
        var source = "related";
        if (llm.IsConfigured && await db.TryConsumeAiCallAsync(context.Room.Id, ct))
        {
            var shown = pool.Take(PoolInPrompt).ToList();
            // A couple of spares: free picks may not resolve, or repeat something.
            var response = await llm.CompleteJsonAsync<DjResponse>(
                new LlmRequest(
                    "dj_suggest",
                    AiPrompts.DjSystem(count + 2, context.Language, !settings.AllowExplicit, settings.MaxTrackMinutes),
                    AiPrompts.DjUser(
                        context.Vibe?.Profile,
                        context.Taste,
                        shown.Select((c, i) => new { id = CandidateId(i), c.Track.Artist, c.Track.Title }),
                        context.NowPlaying,
                        context.RecentlyPlayed,
                        context.Queued,
                        request),
                    "dj_suggestions",
                    AiPrompts.DjSchema,
                    1000,
                    0.7),
                ct);

            if (response?.Suggestions is not { Length: > 0 } picks)
            {
                log.LogInformation("DJ: the LLM returned no suggestions");
            }
            else
            {
                log.LogDebug("DJ LLM picks: {Picks}", string.Join(" | ", picks.Select(p => $"{p.Id ?? "free"}: {p.Artist} – {p.Title} [{p.Language}]")));
                var byId = shown.Select((c, i) => (Id: CandidateId(i), Candidate: c)).ToDictionary(x => x.Id, x => x.Candidate);
                foreach (var pick in picks.Take(count + 4))
                {
                    var candidate = pick.Id is { } id && byId.TryGetValue(id.Trim(), out var fromPool)
                        ? fromPool with { Reason = pick.Reason, Language = pick.Language }
                        : await ResolveFreeAsync(pick, context.ExcludedRefs, ct);
                    // Pool tracks come from the crowd's own neighbourhood; the DJ's own ideas must still fit the crowd.
                    if (candidate is not null && Allowed(candidate.Track, settings) && !context.ExcludedRefs.Contains(candidate.Track.Ref) && !Fresh(candidate)
                        && (candidate.FromPool || FitsCrowd(candidate, dominant, known)))
                    {
                        results.Add(candidate);
                    }
                    else if (candidate is not null)
                    {
                        log.LogDebug("DJ dropped {Artist} – {Title} (room rules, a repeat, or off the crowd's {Script} music)", candidate.Track.Artist, candidate.Track.Title, dominant);
                    }
                }

                results = results.DistinctBy(c => c.Track.Ref).DistinctBy(c => MusicText.Fold(c.Track.Artist)).ToList();
                source = results.Count > 0 ? "llm" : source;
            }
        }

        // Top up from the pool (no LLM, budget spent, or too few picks survived). Nobody judged these, and artist radio
        // strays off-scene now and then: keep to the crowd's script unless it's one of the crowd's own artists.
        var favourites = context.Taste.FavouriteArtists.Select(MusicText.Fold).ToHashSet();
        var artists = results.Select(c => MusicText.Fold(c.Track.Artist)).ToHashSet();
        foreach (var candidate in pool.Take(PoolInPrompt).OrderBy(_ => Random.Shared.Next()))
        {
            if (results.Count >= count)
            {
                break;
            }

            var onScene = dominant is null || MusicText.ScriptOf(candidate.Track.Title, candidate.Track.Artist) == dominant
                || favourites.Contains(MusicText.Fold(candidate.Track.Artist));
            if (onScene && !Fresh(candidate) && artists.Add(MusicText.Fold(candidate.Track.Artist)))
            {
                results.Add(candidate);
            }
        }

        return (source, results.Take(count).ToList());
    }

    private const int PoolInPrompt = 45;

    /// <summary>True when any artist of <paramref name="artist"/> (collaborations included) was just played or is lined up.</summary>
    public static bool IsFreshArtist(string artist, IReadOnlyList<string> freshArtists) =>
        ArtistSplit().Split(artist).Select(MusicText.Fold).Any(a => a.Length > 0 && freshArtists.Contains(a));

    private static string CandidateId(int index) => $"c{index + 1}";

    /// <summary>The room's add rules (explicit, max length): a suggestion the room would refuse is no suggestion.</summary>
    private static bool Allowed(CatalogTrackDto track, RoomSettings settings) =>
        (settings.AllowExplicit || !track.Explicit) && track.DurationMs <= settings.MaxTrackMinutes * 60_000;

    /// <summary>
    /// When the crowd clearly lives in one script (e.g. 80 % Cyrillic titles), a pick sung in another is off unless it is
    /// by an artist the crowd or the related-artists graph already knows (a Russian rapper with a Latin-script title).
    /// </summary>
    public static bool FitsCrowd(CatalogTrackDto track, string? language, MusicScript? dominant, IReadOnlySet<string> knownArtists)
    {
        if (dominant is null)
        {
            return true;
        }

        var script = MusicText.ScriptOfLanguage(language);
        if (script is null && language is not null && language.Contains("instrumental", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        script ??= MusicText.ScriptOf(track.Title, track.Artist);
        return script == dominant || knownArtists.Any(k => k.Length >= 3 && MusicText.Fold(track.Artist).Contains(k));
    }

    private static bool FitsCrowd(Candidate candidate, MusicScript? dominant, IReadOnlySet<string> knownArtists) =>
        FitsCrowd(candidate.Track, candidate.Language, dominant, knownArtists);

    /// <summary>
    /// Maps the DJ's own "artist – title" idea to a real catalog track. When the title doesn't exist (a typical LLM slip
    /// for less famous artists) but the artist does, it takes that artist's best-known track instead.
    /// </summary>
    private async Task<Candidate?> ResolveFreeAsync(DjPick pick, HashSet<string> excluded, CancellationToken ct)
    {
        try
        {
            var results = (await catalog.SearchAsync($"{pick.Artist} {pick.Title}", 10, ct)).Items;
            var match = results
                .Select((r, order) => (Track: r, Score: MatchScore(pick, r.Title, r.Artist), Order: order))
                .Where(m => m.Score > 0)
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.Order)
                .Select(m => m.Track)
                .FirstOrDefault();
            if (match is not null)
            {
                return new Candidate(match, pick.Reason, pick.Language);
            }

            var byArtist = results.Any(r => ArtistMatches(pick.Artist, r.Artist)) ? results : (await catalog.SearchAsync(pick.Artist, 10, ct)).Items;
            var fallback = byArtist.FirstOrDefault(r => ArtistMatches(pick.Artist, r.Artist) && !excluded.Contains(r.Ref) && !VersionMarker().IsMatch(r.Title));
            log.LogDebug("DJ pick not in the catalog: {Artist} – {Title} → {Fallback}", pick.Artist, pick.Title, fallback is null ? "dropped" : $"{fallback.Artist} – {fallback.Title}");
            return fallback is null ? null : new Candidate(fallback, pick.Reason, pick.Language);
        }
        catch (QuefyException)
        {
            return null;
        }
    }

    /// <summary>
    /// Real tracks around the crowd's three favourite artists: the catalog's artist radio plus related artists' top
    /// tracks, interleaved so no single seed dominates; no repeats or alternate versions, at most two per artist, nothing
    /// the room forbids.
    /// </summary>
    private async Task<List<Candidate>> CandidatePoolAsync(Context context, CancellationToken ct)
    {
        var seeds = context.Taste.SeedArtistIds.Take(3).ToList();
        var lookups = seeds.Select(id => SafeAsync(() => catalog.RadioAsync(id, 25, ct), id))
            .Concat(seeds.Select(id => SafeAsync(() => catalog.RelatedAsync(id, 6, ct), id)));
        var lists = await Task.WhenAll(lookups);

        var disliked = context.Taste.Disliked.Select(d => MusicText.Fold(d.Split(" – ")[0])).ToHashSet();
        var perArtist = new Dictionary<string, int>();
        var seen = new HashSet<string>();
        var pool = new List<Candidate>();
        var depth = lists.Length == 0 ? 0 : lists.Max(l => l.Count);
        foreach (var track in Enumerable.Range(0, depth).SelectMany(i => lists.Where(l => i < l.Count).Select(l => l[i])))
        {
            var dto = track.ToCatalogDto();
            var artist = MusicText.Fold(dto.Artist);
            // Originals only: radio and top lists mix in remixes, live takes and sped-up edits.
            if (context.ExcludedRefs.Contains(dto.Ref) || !Allowed(dto, context.Room.Settings) || disliked.Contains(artist) || VersionMarker().IsMatch(dto.Title)
                || !seen.Add($"{artist}|{MusicText.Fold(dto.Title)}") || perArtist.GetValueOrDefault(artist) >= 2)
            {
                continue;
            }

            perArtist[artist] = perArtist.GetValueOrDefault(artist) + 1;
            pool.Add(new Candidate(dto, null, FromPool: true));
        }

        return pool;

        async Task<IReadOnlyList<TrackMetadata>> SafeAsync(Func<Task<IReadOnlyList<TrackMetadata>>> load, string artistId)
        {
            try
            {
                return await load();
            }
            catch (QuefyException ex)
            {
                log.LogDebug(ex, "DJ candidates failed for artist {ArtistId}", artistId);
                return [];
            }
        }
    }

    /// <param name="readerId">Whose language the reasons are written in (the guest asking); null = the host's.</param>
    private async Task<Context> LoadContextAsync(Guid roomId, Guid? readerId, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, ct) ?? throw new QuefyException(Errors.RoomNotFound);
        var vibe = room.ActiveVibeId is { } id ? await db.Vibes.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct) : null;
        var readerLocale = readerId is { } reader ? await db.Users.AsNoTracking().Where(u => u.Id == reader).Select(u => u.Locale).FirstOrDefaultAsync(ct) : null;
        var locale = readerLocale ?? await db.Users.AsNoTracking().Where(u => u.Id == room.HostUserId).Select(u => u.Locale).FirstOrDefaultAsync(ct);

        var items = await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == roomId)
            .OrderByDescending(i => i.AddedAt)
            .Take(HistoryDepth)
            .Select(i => new
            {
                i.Track!.Title,
                i.Track.Artist,
                i.Track.ProviderArtistId,
                i.Track.Genres,
                i.Track.ReleaseYear,
                i.Track.Provider,
                i.Track.ProviderTrackId,
                i.Source,
                i.Status,
                i.EndReason,
                i.StartedAt,
                i.AddedAt,
                Up = i.Votes.Count(v => v.Value > 0),
                Down = i.Votes.Count(v => v.Value < 0),
            })
            .ToListAsync(ct);

        var taste = CrowdTaste.From(items
            .Select(i => new CrowdSong(i.Title, i.Artist, i.ProviderArtistId, i.Genres, i.ReleaseYear, i.Source, i.Status, i.EndReason, i.Up, i.Down, i.AddedAt))
            .ToList());

        static string Label(string artist, string title) => $"{artist} – {title}";
        var waiting = items.Where(i => i.Status is QueueItemStatus.Pending or QueueItemStatus.Next or QueueItemStatus.AwaitingApproval).ToList();
        return new Context(
            room,
            vibe,
            AiPrompts.LanguageName(locale),
            taste,
            items.Where(i => i.Status == QueueItemStatus.Playing).Select(i => Label(i.Artist, i.Title)).FirstOrDefault(),
            items.Where(i => i.StartedAt != null).OrderByDescending(i => i.StartedAt).Take(20).Select(i => Label(i.Artist, i.Title)).ToList(),
            waiting.Select(i => Label(i.Artist, i.Title)).ToList(),
            // Nothing this party already heard or has lined up (a DJ never repeats a song in one night).
            items.Where(i => i.Status is not QueueItemStatus.Removed || i.StartedAt != null).Select(i => $"{i.Provider}:{i.ProviderTrackId}").ToHashSet(),
            FreshArtistsOf(
                items.Where(i => i.StartedAt != null).OrderByDescending(i => i.StartedAt).Take(FreshDepth).Select(i => i.Artist)
                    .Concat(items.Where(i => i.Status is QueueItemStatus.Pending or QueueItemStatus.Next or QueueItemStatus.Playing).Select(i => i.Artist))));
    }

    /// <summary>
    /// How well a catalog result matches a suggested song (0 = not at all). The original recording beats
    /// live / acoustic / remix / extended versions unless the suggestion asked for one. Comparison is
    /// transliteration-aware ("Max Korzh" = "Макс Корж").
    /// </summary>
    public static int MatchScore(DjPick pick, string title, string artist)
    {
        var wantTitle = MusicText.Fold(pick.Title);
        var wantArtist = ArtistKey(pick.Artist);
        var gotTitle = MusicText.Fold(title);
        var gotArtist = ArtistKey(artist);
        if (wantTitle.Length == 0 || !ArtistMatches(pick.Artist, artist))
        {
            return 0;
        }

        var score = gotTitle == wantTitle ? 30 : gotTitle.StartsWith(wantTitle) ? 20 : gotTitle.Contains(wantTitle) ? 10 : 0;
        if (score == 0)
        {
            return 0;
        }

        if (gotArtist == wantArtist)
        {
            score += 5;
        }

        if (VersionMarker().IsMatch(title) && !VersionMarker().IsMatch(pick.Title))
        {
            score -= 15;
        }
        else if (title.Contains("remaster", StringComparison.OrdinalIgnoreCase))
        {
            score -= 2;
        }

        return Math.Max(score, 1);
    }

    /// <summary>"The Human League" vs "Human League", "Daft Punk" vs "Daft Punk, Pharrell Williams".</summary>
    private static bool ArtistMatches(string want, string got)
    {
        var w = ArtistKey(want);
        var g = ArtistKey(got);
        return w.Length > 0 && g.Length > 0 && (g.Contains(w) || (g.Length >= 4 && w.Contains(g)));
    }

    /// <summary>Every individual artist of the given credits ("KALUSH, Skofka" → kalush, skofka), folded.</summary>
    public static IReadOnlyList<string> FreshArtistsOf(IEnumerable<string> credits) =>
        credits.SelectMany(c => ArtistSplit().Split(c)).Select(MusicText.Fold).Where(a => a.Length > 0).Distinct().ToList();

    private static string ArtistKey(string value)
    {
        var folded = MusicText.Fold(value);
        return folded.StartsWith("the ", StringComparison.Ordinal) ? folded[4..] : folded;
    }

    [GeneratedRegex(@"\s*(?:,|&|\bfeat\.?|\bft\.?|\bx\b|\bwith\b)\s*", RegexOptions.IgnoreCase)]
    private static partial Regex ArtistSplit();

    [GeneratedRegex(@"\b(live|acoustic|unplugged|remix|re-?mix|mix|edit|version|karaoke|instrumental|demo|cover|sped up|slowed|reverb|rehearsal|orchestral|piano|alternate|outtake)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VersionMarker();
}
