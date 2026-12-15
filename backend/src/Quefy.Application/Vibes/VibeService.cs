using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using Quefy.Application.Ai;
using Quefy.Application.Catalog;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Vibes;

namespace Quefy.Application.Vibes;

public sealed record CompiledVibe(string? PresetKey, string? Prompt, VibeProfile Profile, string CompiledBy);

public sealed class VibeService(
    IAppDbContext db,
    RoomAccess access,
    ILanguageModel llm,
    CatalogService catalog,
    TrackStore tracks,
    VibePipeline pipeline,
    RoomBroadcaster broadcaster,
    TrackProcessingQueue processing,
    TimeProvider clock,
    ILogger<VibeService> log)
{
    private static readonly QueueItemStatus[] Waiting = [QueueItemStatus.Pending, QueueItemStatus.Next, QueueItemStatus.AwaitingApproval];

    public IReadOnlyList<VibePresetDto> Presets() =>
        VibePresets.All.Select(p => new VibePresetDto(p.Key, p.Value.Sanitized())).ToList();

    /// <summary>Preset → profile directly; free text → LLM (structured output) with a keyword fallback.</summary>
    public async Task<CompiledVibe?> CompileAsync(string? presetKey, string? prompt, string? locale, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(presetKey))
        {
            if (!VibePresets.TryGet(presetKey, out var preset))
            {
                throw new QuefyException(Errors.VibePromptRejected, "Unknown vibe preset.").With("field", "presetKey");
            }

            return new CompiledVibe(presetKey.ToLowerInvariant(), null, preset, "preset");
        }

        if (string.IsNullOrWhiteSpace(prompt))
        {
            return null;
        }

        var text = prompt.Trim();
        if (text.Length > Vibe.MaxPromptLength)
        {
            text = text[..Vibe.MaxPromptLength];
        }

        if (llm.IsConfigured)
        {
            var language = AiPrompts.LanguageName(locale ?? GuessLocale(text));
            var response = await llm.CompleteJsonAsync<CompiledVibeResponse>(
                new LlmRequest("vibe_compile", AiPrompts.CompileSystem, AiPrompts.CompileUser(text, language), "vibe_profile", AiPrompts.CompileSchema, 600, 0.2),
                ct);

            if (response is { Valid: false })
            {
                throw new QuefyException(Errors.VibePromptRejected);
            }

            if (response is not null)
            {
                return new CompiledVibe(null, text, response.ToProfile(), "llm");
            }

            log.LogInformation("Vibe compile fell back to heuristics");
        }

        return new CompiledVibe(null, text, Heuristic(text), "heuristic");
    }

    public Vibe CreateEntity(Guid roomId, CompiledVibe compiled, Guid userId, DateTimeOffset now) =>
        Vibe.Create(Ids.New(), roomId, compiled.PresetKey, compiled.Prompt, compiled.Profile, compiled.CompiledBy, userId, now);

    public async Task<VibeStateDto> SetAsync(Guid roomId, Guid userId, SetVibeRequest request, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct, RoomRole.CoHost);
        var locale = await db.Users.Where(u => u.Id == userId).Select(u => u.Locale).FirstOrDefaultAsync(ct);
        var compiled = await CompileAsync(request.PresetKey, request.Prompt, locale, ct);

        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, _) = await access.RequireActiveRoomAsync(roomId, userId, ct, RoomRole.CoHost);
        var now = clock.GetUtcNow();

        if (compiled is null)
        {
            room.SetVibe(null);
        }
        else
        {
            var vibe = CreateEntity(roomId, compiled, userId, now);
            db.Vibes.Add(vibe);
            room.SetVibe(vibe.Id);
        }

        if (request.Policy is { } policy && policy != room.Settings.VibePolicy)
        {
            room.UpdateSettings(room.Settings with { VibePolicy = policy }, room.SettingsRevision);
        }

        // Re-judging starts from scratch for every waiting track and the one playing; held tracks get another chance.
        var waiting = await db.QueueItems.Where(i => i.RoomId == roomId && (Waiting.Contains(i.Status) || i.Status == QueueItemStatus.Playing)).ToListAsync(ct);
        var hash = compiled is null ? null : db.Vibes.Local.First(v => v.Id == room.ActiveVibeId).ProfileHash;
        foreach (var item in waiting)
        {
            if (item.Status == QueueItemStatus.AwaitingApproval)
            {
                item.Approve();
            }

            if (hash is null || room.Settings.VibePolicy == VibePolicy.Off)
            {
                item.ClearVibe();
            }
            else
            {
                item.MarkVibeChecking(hash);
            }
        }

        EventLog.Add(db, roomId, userId, RoomEventTypes.VibeSet, new { compiled?.PresetKey, compiled?.CompiledBy, name = compiled?.Profile.Name, room.Settings.VibePolicy }, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (hash is not null && room.Settings.VibePolicy != VibePolicy.Off)
        {
            foreach (var item in waiting)
            {
                processing.Enqueue(new TrackJob(roomId, item.Id, item.TrackId, now));
            }
        }

        broadcaster.Publish(roomId, RoomParts.Vibe | RoomParts.Room | RoomParts.Queue);
        return new VibeStateDto(room.Version, compiled is null ? null : db.Vibes.Local.First(v => v.Id == room.ActiveVibeId).ToDto(), room.Settings.VibePolicy);
    }

    /// <summary>Queues every waiting track for re-judgement (after a policy change).</summary>
    public async Task ReevaluateRoomAsync(Guid roomId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var items = await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == roomId && Waiting.Contains(i.Status))
            .Select(i => new { i.Id, i.TrackId })
            .ToListAsync(ct);
        foreach (var i in items)
        {
            processing.Enqueue(new TrackJob(roomId, i.Id, i.TrackId, now));
        }
    }

    /// <summary>"Does this fit?" before adding — synchronous, cached, budgeted.</summary>
    public async Task<VibeMatchDto> CheckAsync(Guid roomId, Guid userId, string trackRef, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct);
        var room = await db.Rooms.AsNoTracking().FirstAsync(r => r.Id == roomId, ct);
        if (room.ActiveVibeId is null)
        {
            return new VibeMatchDto(null, VibeVerdict.Unknown, null);
        }

        var vibe = await db.Vibes.AsNoTracking().FirstAsync(v => v.Id == room.ActiveVibeId, ct);
        var meta = await catalog.GetTrackAsync(trackRef, ct);
        var track = await tracks.UpsertAsync(meta, ct);
        await pipeline.EnrichAsync([track.Id], ct);
        var language = await pipeline.RoomLanguageAsync(room.HostUserId, ct);
        var enriched = await db.Tracks.AsNoTracking().FirstAsync(t => t.Id == track.Id, ct);
        var results = await pipeline.JudgeAsync(roomId, vibe, language, [enriched], ct);
        return results.TryGetValue(track.Id, out var r)
            ? new VibeMatchDto(r.Score, r.Verdict, r.Reason)
            : new VibeMatchDto(null, VibeVerdict.Unknown, null);
    }

    private static string? GuessLocale(string text) =>
        text.Any(c => c is >= 'а' and <= 'я' or 'і' or 'ї' or 'є' or 'ґ' || c is >= 'А' and <= 'Я') ? "uk" : null;

    /// <summary>Keyword fallback when no LLM is available (English + Ukrainian).</summary>
    public static VibeProfile Heuristic(string text)
    {
        var t = text.ToLowerInvariant();
        (string Preset, string[] Words)[] map =
        [
            ("workout", ["gym", "workout", "run", "training", "спорт", "трен", "біг"]),
            ("focus", ["focus", "work", "study", "concentr", "робот", "навчан", "фокус"]),
            ("chill", ["chill", "relax", "lofi", "lo-fi", "calm", "mellow", "чіл", "спокій", "розслаб"]),
            ("dinner", ["dinner", "jazz", "bossa", "вечеря", "джаз"]),
            ("drive", ["drive", "road", "car", "дорог", "авто", "поїздк"]),
            ("throwback", ["80s", "90s", "2000s", "throwback", "classic", "oldies", "ретро", "класик"]),
            ("indie", ["indie", "alternative", "rock", "інді", "рок"]),
            ("party", ["party", "dance", "club", "banger", "hype", "вечірк", "танц", "туса", "драйв"]),
        ];

        foreach (var (preset, words) in map)
        {
            if (words.Any(t.Contains))
            {
                return VibePresets.All[preset] with { Name = Clip(text, 40), Summary = Clip(text, 200) };
            }
        }

        return new VibeProfile { Name = Clip(text, 40), Summary = Clip(text, 200) };
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
