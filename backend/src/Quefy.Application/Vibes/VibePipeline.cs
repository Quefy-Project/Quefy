using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using Quefy.Application.Ai;
using Quefy.Application.Catalog;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Realtime;
using Quefy.Domain.Catalog;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Vibes;

namespace Quefy.Application.Vibes;

public sealed record VibeResult(int Score, VibeVerdict Verdict, string? Reason, string Source);

/// <summary>
/// Enrichment (Deezer detail + ReccoBeats audio features + artwork colour) and Vibe Match judgement
/// (feature fit blended with a batched LLM judge, cached per track × vibe × language).
/// </summary>
public sealed class VibePipeline(
    IAppDbContext db,
    CatalogService catalog,
    IAudioFeaturesProvider features,
    IArtworkColorExtractor colors,
    ILanguageModel llm,
    RoomBroadcaster broadcaster,
    IRoomNotifier notifier,
    TimeProvider clock,
    ILogger<VibePipeline> log)
{
    private static readonly TimeSpan EnrichmentTtl = TimeSpan.FromDays(30);
    private static readonly TimeSpan FeaturesOnlyRetryAfter = TimeSpan.FromHours(1);

    public async Task ProcessAsync(IReadOnlyList<TrackJob> batch, CancellationToken ct)
    {
        await EnrichAsync(batch.Select(j => j.TrackId).Distinct().ToList(), ct);

        foreach (var room in batch.Where(j => j.RoomId is not null && j.ItemId is not null).GroupBy(j => j.RoomId!.Value))
        {
            await EvaluateRoomItemsAsync(room.Key, room.Select(j => j.ItemId!.Value).ToHashSet(), room.Min(j => j.EnqueuedAt), ct);
        }
    }

    /// <summary>Fills in ISRC/genres/BPM, audio features, Spotify id and artwork colour. Network calls run in parallel.</summary>
    public async Task EnrichAsync(IReadOnlyCollection<Guid> trackIds, CancellationToken ct)
    {
        var stale = clock.GetUtcNow() - EnrichmentTtl;
        var todo = await db.Tracks.Where(t => trackIds.Contains(t.Id) && (t.EnrichedAt == null || t.EnrichedAt < stale)).ToListAsync(ct);
        if (todo.Count == 0)
        {
            return;
        }

        var fetched = await Task.WhenAll(todo.Select(async t =>
        {
            TrackMetadata? detail = null;
            (AudioFeatures? Features, string? SpotifyId) audio = (null, null);
            string? color = null;
            try
            {
                detail = await catalog.GetTrackAsync(t.Ref, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogDebug(ex, "Track detail failed for {Ref}", t.Ref);
            }

            var isrc = detail?.Isrc ?? t.Isrc;
            if (isrc is not null)
            {
                try
                {
                    audio = await features.GetByIsrcAsync(isrc, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogDebug(ex, "Audio features failed for {Isrc}", isrc);
                }
            }

            if (t.ArtworkColor is null && (t.ArtworkSmallUrl ?? t.ArtworkUrl) is { } art)
            {
                color = await colors.ExtractAsync(art, ct);
            }

            return (Track: t, Detail: detail, Audio: audio, Color: color);
        }));

        var now = clock.GetUtcNow();
        foreach (var (track, detail, audio, color) in fetched)
        {
            if (detail is not null)
            {
                track.Apply(detail, now);
            }

            track.SetSpotifyId(audio.SpotifyId);
            track.SetArtworkColor(color);
            track.Enrich(audio.Features, now);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<string> RoomLanguageAsync(Guid hostUserId, CancellationToken ct)
    {
        var locale = await db.Users.AsNoTracking().Where(u => u.Id == hostUserId).Select(u => u.Locale).FirstOrDefaultAsync(ct);
        return AiPrompts.LanguageName(locale);
    }

    /// <summary>Judges tracks against a vibe. Cached evaluations are reused; the rest go to one LLM call.</summary>
    public async Task<IReadOnlyDictionary<Guid, VibeResult>> JudgeAsync(Guid? roomId, Vibe vibe, string language, IReadOnlyList<Track> trackList, CancellationToken ct)
    {
        var key = $"{vibe.ProfileHash}:{(language == "Ukrainian" ? "uk" : "en")}";
        var ids = trackList.Select(t => t.Id).ToList();
        var cached = await db.VibeEvaluations
            .Where(e => ids.Contains(e.TrackId) && e.ProfileHash == key)
            .ToDictionaryAsync(e => e.TrackId, ct);

        // A features-only verdict (no key, AI paused or out of budget) is re-judged once the LLM can help.
        var now = clock.GetUtcNow();
        bool Reusable(VibeEvaluation e) => e.Source != "features" || !llm.IsConfigured || now - e.CreatedAt < FeaturesOnlyRetryAfter;
        var results = cached.Where(c => Reusable(c.Value))
            .ToDictionary(c => c.Key, c => new VibeResult(c.Value.Score, c.Value.Verdict, c.Value.Reason, c.Value.Source));
        var todo = trackList.Where(t => !results.ContainsKey(t.Id)).ToList();
        if (todo.Count == 0)
        {
            return results;
        }

        Dictionary<string, JudgedTrack> llmScores = [];
        if (llm.IsConfigured && (roomId is null || await db.TryConsumeAiCallAsync(roomId.Value, ct)))
        {
            var payload = todo.Select((t, i) => (object)new
            {
                id = $"t{i}",
                t.Title,
                t.Artist,
                t.Album,
                year = t.ReleaseYear,
                genres = t.Genres,
                features = t.Features is null ? null : new { t.Features.Energy, t.Features.Valence, t.Features.Danceability, t.Features.Acousticness, tempo = t.Features.Tempo ?? t.Bpm },
            });
            var response = await llm.CompleteJsonAsync<JudgeResponse>(
                new LlmRequest("vibe_judge", AiPrompts.JudgeSystem(language), AiPrompts.JudgeUser(vibe.Profile, payload), "vibe_judgement", AiPrompts.JudgeSchema, 120 + (todo.Count * 60), 0.2),
                ct);
            llmScores = response?.Results?.Where(r => r.Id is not null).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First()) ?? [];
        }

        for (var i = 0; i < todo.Count; i++)
        {
            var track = todo[i];
            var fit = VibeScorer.FeatureFit(vibe.Profile, track);
            llmScores.TryGetValue($"t{i}", out var judged);
            var blended = VibeScorer.Blend(fit, judged?.Score is { } s ? Math.Clamp(s, 0, 100) : null);
            if (blended.Verdict == VibeVerdict.Unknown)
            {
                results[track.Id] = new VibeResult(0, VibeVerdict.Unknown, null, "none");
                continue;
            }

            var reason = judged?.Reason?.Trim();
            results[track.Id] = new VibeResult(blended.Score, blended.Verdict, reason, blended.Source);
            if (cached.TryGetValue(track.Id, out var stale))
            {
                stale.Refresh(blended.Score, blended.Verdict, reason, blended.Source, now);
            }
            else
            {
                db.VibeEvaluations.Add(VibeEvaluation.Create(track.Id, key, blended.Score, blended.Verdict, reason, blended.Source, now));
            }

            QuefyTelemetry.VibeEvaluations.Add(1,
                new KeyValuePair<string, object?>("source", blended.Source),
                new KeyValuePair<string, object?>("verdict", blended.Verdict.ToString()));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            // A concurrent judgement cached the same pair first; ours is equivalent.
            if (db is DbContext context)
            {
                foreach (var entry in context.ChangeTracker.Entries<VibeEvaluation>().ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }

        return results;
    }

    private async Task EvaluateRoomItemsAsync(Guid roomId, IReadOnlySet<Guid> itemIds, DateTimeOffset enqueuedAt, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, ct);
        if (room is null || !room.IsActive)
        {
            return;
        }

        var vibe = room.ActiveVibeId is { } vibeId ? await db.Vibes.AsNoTracking().FirstOrDefaultAsync(v => v.Id == vibeId, ct) : null;
        var items = await db.QueueItems.AsNoTracking().Include(i => i.Track)
            .Where(i => itemIds.Contains(i.Id))
            .ToListAsync(ct);
        // Not only waiting items: a track added to an idle room is already playing when its verdict arrives.
        items = items.Where(i => !i.IsFinished).ToList();
        if (items.Count == 0)
        {
            return;
        }

        IReadOnlyDictionary<Guid, VibeResult> results = new Dictionary<Guid, VibeResult>();
        var policy = room.Settings.VibePolicy;
        if (vibe is not null && policy != VibePolicy.Off)
        {
            var language = await RoomLanguageAsync(room.HostUserId, ct);
            var distinctTracks = items.Select(i => i.Track!).DistinctBy(t => t.Id).ToList();
            results = await JudgeAsync(roomId, vibe, language, distinctTracks, ct);
        }

        var notices = new List<(Guid UserId, NoticeDto Notice)>();
        await using (var tx = await db.BeginTransactionAsync(ct))
        {
            await db.LockRoomAsync(roomId, ct);
            var tracked = await db.QueueItems.Include(i => i.Track).Where(i => itemIds.Contains(i.Id)).ToListAsync(ct);
            foreach (var item in tracked.Where(i => !i.IsFinished))
            {
                if (vibe is null || policy == VibePolicy.Off)
                {
                    item.ClearVibe();
                    continue;
                }

                if (item.VibeProfileHash != vibe.ProfileHash || !results.TryGetValue(item.TrackId, out var r))
                {
                    continue; // Vibe changed meanwhile; a newer job will handle it.
                }

                if (r.Verdict == VibeVerdict.Unknown)
                {
                    item.ClearVibe();
                    continue;
                }

                item.ApplyVibe(vibe.ProfileHash, r.Score, r.Verdict, r.Reason);
                if (r.Verdict != VibeVerdict.Off || item.Source != QueueItemSource.Guest)
                {
                    continue;
                }

                if (policy == VibePolicy.Approve && item.Status == QueueItemStatus.Pending)
                {
                    item.HoldForApproval();
                    notices.Add((item.AddedByUserId, new NoticeDto(NoticeKinds.TrackHeld, roomId, item.Id, item.Track?.Title, r.Reason)));
                }
                else if (policy == VibePolicy.Warn)
                {
                    notices.Add((item.AddedByUserId, new NoticeDto(NoticeKinds.TrackOffVibe, roomId, item.Id, item.Track?.Title, r.Reason)));
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        QuefyTelemetry.VibeLatency.Record((clock.GetUtcNow() - enqueuedAt).TotalMilliseconds);
        foreach (var (userId, notice) in notices)
        {
            await notifier.NoticeAsync(userId, notice);
        }

        broadcaster.Publish(roomId, RoomParts.Queue);
    }
}
