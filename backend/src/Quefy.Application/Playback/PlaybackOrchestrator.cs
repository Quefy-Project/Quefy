using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Speakers;

namespace Quefy.Application.Playback;

/// <summary>
/// Server-authoritative playback engine. Per room it decides what plays next (Fair-Play), primes the
/// speaker for gapless transitions, reconciles what the speaker reports, and recovers from autoplay,
/// reconnects and errors.
///
/// Concurrency: every operation on a room runs under an in-process per-room gate, and every state
/// change additionally takes the database room lock, so transitions happen exactly once even when
/// skip votes, speaker reports and host commands race. Speaker commands are sent while the gate is
/// still held, so a report can never observe a committed transition without its command.
/// </summary>
public sealed class PlaybackOrchestrator(
    IServiceScopeFactory scopes,
    SpeakerRegistry speakers,
    ISpeakerGateway gateway,
    RoomBroadcaster broadcaster,
    IRoomNotifier notifier,
    IOptions<PlaybackOptions> options,
    TimeProvider clock,
    ILogger<PlaybackOrchestrator> log)
{
    private static readonly TimeSpan PlayGrace = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan StaleReport = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _nextHousekeeping = new();
    private readonly ConcurrentDictionary<Guid, byte> _autofillInFlight = new();

    private PlaybackOptions Options => options.Value;

    /// <summary>Side effects collected inside a unit of work and applied after commit.</summary>
    private sealed class Effects
    {
        public readonly List<SpeakerCommand> Commands = [];
        public readonly List<(Guid UserId, NoticeDto Notice)> Notices = [];
        public RoomParts Parts;
    }

    /// <summary>Unit of work for one room; the DB room lock is taken lazily on the first write.</summary>
    private sealed class Work(Guid roomId, IServiceProvider services, Effects fx) : IAsyncDisposable
    {
        private IDbContextTransaction? _tx;

        public Guid RoomId { get; } = roomId;

        public IAppDbContext Db { get; } = services.GetRequiredService<IAppDbContext>();

        public RoomReadModel Read { get; } = services.GetRequiredService<RoomReadModel>();

        public Effects Fx { get; } = fx;

        public bool Locked => _tx is not null;

        public async Task LockAsync()
        {
            if (_tx is null)
            {
                _tx = await Db.BeginTransactionAsync();
                await Db.LockRoomAsync(RoomId);
            }
        }

        public async Task CommitAsync()
        {
            if (_tx is not null)
            {
                await Db.SaveChangesAsync();
                await _tx.CommitAsync();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_tx is not null)
            {
                await _tx.DisposeAsync();
            }
        }
    }

    // ─────────────────────────── Public entry points ───────────────────────────

    public async Task OnSpeakerConnectedAsync(SpeakerSession session)
    {
        var previous = speakers.Register(session);
        if (previous is not null)
        {
            await gateway.SendAsync(previous.ConnectionId, new SpeakerCommand(SpeakerCommand.Types.Stop));
            if (previous.SpeakerId != session.SpeakerId)
            {
                // A newly paired speaker replaced it (its pairing is already revoked); a reconnect of the same one isn't.
                await gateway.RevokedAsync(previous.ConnectionId, SpeakerRevokeReasons.Replaced);
            }
        }

        broadcaster.Publish(session.RoomId, RoomParts.Playback);
    }

    public Task OnSpeakerDisconnectedAsync(string connectionId)
    {
        var session = speakers.Unregister(connectionId);
        if (session is not null)
        {
            broadcaster.Publish(session.RoomId, RoomParts.Playback);
        }

        return Task.CompletedTask;
    }

    public Task OnSpeakerStateAsync(string connectionId, SpeakerStateReport report)
    {
        var session = speakers.ForConnection(connectionId);
        if (session is null)
        {
            return Task.CompletedTask;
        }

        return RunAsync(session.RoomId, work => ReconcileAsync(work, session, report));
    }

    public Task OnSpeakerEndedAsync(string connectionId, Guid itemId)
    {
        var session = speakers.ForConnection(connectionId);
        return session is null
            ? Task.CompletedTask
            : RunAsync(session.RoomId, async work =>
            {
                await work.LockAsync();
                var playing = await PlayingAsync(work);
                if (playing?.Id == itemId)
                {
                    await AdvanceAsync(work, playing, EndReason.Completed);
                }
            });
    }

    public Task OnSpeakerErrorAsync(string connectionId, Guid? itemId, string code)
    {
        QuefyTelemetry.SpeakerErrors.Add(1, new KeyValuePair<string, object?>("code", code));
        var session = speakers.ForConnection(connectionId);
        if (session is null || itemId is null)
        {
            return Task.CompletedTask;
        }

        log.LogInformation("Speaker in room {RoomId} could not play {ItemId}: {Code}", session.RoomId, itemId, code);
        return RunAsync(session.RoomId, async work =>
        {
            await work.LockAsync();
            var item = await work.Db.QueueItems.Include(i => i.Track).FirstOrDefaultAsync(i => i.Id == itemId && i.RoomId == work.RoomId);
            if (item is null)
            {
                return;
            }

            if (item.Status == QueueItemStatus.Playing)
            {
                await AdvanceAsync(work, item, EndReason.SpeakerError);
            }
            else if (item.Status == QueueItemStatus.Next)
            {
                item.Finish(clock.GetUtcNow(), EndReason.SpeakerError);
                session.PrimedItemId = null;
                work.Fx.Notices.Add((item.AddedByUserId, new NoticeDto(NoticeKinds.TrackSkipped, work.RoomId, item.Id, item.Track?.Title, "unavailable")));
                work.Fx.Parts |= RoomParts.Queue;
            }
        });
    }

    /// <summary>Starts playback when the room is idle, and swaps a primed track when a pin outranks it.</summary>
    public Task NudgeAsync(Guid roomId, bool repriming = false)
    {
        var session = speakers.ForRoom(roomId);
        if (session is null)
        {
            return Task.CompletedTask;
        }

        return RunAsync(roomId, async work =>
        {
            var now = clock.GetUtcNow();
            var playing = await PlayingAsync(work, tracking: false);
            if (playing is null)
            {
                if (!session.PlayInFlight(now, PlayGrace))
                {
                    await work.LockAsync();
                    await AdvanceAsync(work, null, EndReason.Completed);
                }

                return;
            }

            if (!repriming || !session.SupportsQueueing)
            {
                return;
            }

            await work.LockAsync();
            var next = await work.Db.QueueItems.FirstOrDefaultAsync(i => i.RoomId == roomId && i.Status == QueueItemStatus.Next);
            var settings = await work.Db.Rooms.Where(r => r.Id == roomId).Select(r => r.Settings).FirstAsync();
            var top = await work.Read.TopPendingAsync(roomId, settings);
            var remaining = session.RemainingMs(now) ?? long.MaxValue;
            if (next is not null && top is not null && remaining > Options.SwapCutoffSeconds * 1000)
            {
                var pinnedTop = await work.Db.QueueItems.AnyAsync(i => i.Id == top && i.PinnedAt != null);
                if (pinnedTop && next.PinnedAt is null)
                {
                    next.Unprime();
                    work.Fx.Commands.Add(new SpeakerCommand(SpeakerCommand.Types.ClearNext));
                    work.Fx.Parts |= RoomParts.Queue;
                }
            }
        });
    }

    /// <summary>The primed track was removed: tell the speaker to forget it.</summary>
    public async Task ClearPrimedAsync(Guid roomId)
    {
        var session = speakers.ForRoom(roomId);
        if (session is null)
        {
            return;
        }

        await RunAsync(roomId, work =>
        {
            work.Fx.Commands.Add(new SpeakerCommand(SpeakerCommand.Types.ClearNext));
            return Task.CompletedTask;
        });
    }

    /// <summary>Skips the current track exactly once (no-op if it already changed).</summary>
    public async Task<bool> SkipAsync(Guid roomId, Guid? expectedItemId, EndReason reason)
    {
        var skipped = false;
        await RunAsync(roomId, async work =>
        {
            await work.LockAsync();
            var playing = await PlayingAsync(work);
            if (playing is null || (expectedItemId is not null && playing.Id != expectedItemId))
            {
                return;
            }

            await AdvanceAsync(work, playing, reason);
            skipped = true;
        }, rethrow: true);
        return skipped;
    }

    public async Task PauseAsync(Guid roomId) => await SendDirectAsync(roomId, new SpeakerCommand(SpeakerCommand.Types.Pause));

    public async Task ResumeAsync(Guid roomId)
    {
        var session = speakers.ForRoom(roomId) ?? throw new QuefyException(Errors.SpeakerOffline);
        var hasCurrent = await RunScopedAsync(work => work.Db.QueueItems.AnyAsync(i => i.RoomId == roomId && i.Status == QueueItemStatus.Playing));
        if (hasCurrent && session.State?.Uri is not null)
        {
            await SendDirectAsync(roomId, new SpeakerCommand(SpeakerCommand.Types.Resume));
        }
        else
        {
            await NudgeAsync(roomId);
        }
    }

    /// <summary>The host revoked a speaker: stop it if it is the room's live one and tell it to forget the pairing.</summary>
    public async Task RevokeSpeakerAsync(Guid roomId, Guid speakerId)
    {
        if (speakers.ForRoom(roomId)?.SpeakerId == speakerId)
        {
            await StopRoomAsync(roomId, SpeakerRevokeReasons.Removed);
        }
    }

    /// <summary>Stops the room's live speaker and tells it its pairing ended (callers have revoked it).</summary>
    public async Task StopRoomAsync(Guid roomId, string reason)
    {
        var session = speakers.ForRoom(roomId);
        if (session is not null)
        {
            await gateway.SendAsync(session.ConnectionId, new SpeakerCommand(SpeakerCommand.Types.Stop));
            await gateway.RevokedAsync(session.ConnectionId, reason);
            speakers.RemoveRoom(roomId);
        }
    }

    /// <summary>Called every second: priming, stale-speaker recovery, idle start and AI DJ autofill.</summary>
    public async Task TickAsync(CancellationToken ct)
    {
        foreach (var session in speakers.All)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await TickRoomAsync(session);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Playback tick failed for room {RoomId}", session.RoomId);
            }
        }
    }

    // ─────────────────────────── Core logic ───────────────────────────

    private async Task TickRoomAsync(SpeakerSession session)
    {
        var now = clock.GetUtcNow();
        var remaining = session.RemainingMs(now);
        var playingNow = session.State?.IsPlaying == true;

        // 1. Gapless priming for queue-capable speakers.
        if (session.SupportsQueueing && playingNow && session.PrimedItemId is null && !session.PlayInFlight(now, PlayGrace) &&
            remaining is { } r && r <= Options.PrimeSecondsBeforeEnd * 1000 && r > 1500 && session.External is null)
        {
            await RunAsync(session.RoomId, work => PrimeAsync(work, session));
        }

        // 2. A speaker that stopped reporting mid-track (crashed tab, sleeping phone) at the end of its track.
        if (playingNow && now - session.StateAt > StaleReport && remaining is <= 0)
        {
            await RunAsync(session.RoomId, async work =>
            {
                await work.LockAsync();
                var playing = await PlayingAsync(work);
                if (playing is not null)
                {
                    await AdvanceAsync(work, playing, EndReason.Completed);
                }
            });
        }

        // 3. Housekeeping every few seconds: start idle rooms that have tracks, AI DJ autofill.
        if (_nextHousekeeping.GetValueOrDefault(session.RoomId) > now)
        {
            return;
        }

        _nextHousekeeping[session.RoomId] = now.AddSeconds(5);
        var idle = session.State is null || session.State.Uri is null || (!playingNow && session.External is null && session.State.PositionMs == 0);
        if (idle && !session.PlayInFlight(now, PlayGrace))
        {
            var hasWork = await RunScopedAsync(work => work.Db.QueueItems.AnyAsync(i => i.RoomId == session.RoomId &&
                (i.Status == QueueItemStatus.Pending || i.Status == QueueItemStatus.Next) &&
                !work.Db.QueueItems.Any(p => p.RoomId == session.RoomId && p.Status == QueueItemStatus.Playing)));
            if (hasWork)
            {
                await NudgeAsync(session.RoomId);
            }
        }

        await MaybeAutofillAsync(session, now, remaining);
    }

    private async Task MaybeAutofillAsync(SpeakerSession session, DateTimeOffset now, long? remaining)
    {
        if (_autofillInFlight.ContainsKey(session.RoomId))
        {
            return;
        }

        var nearEnd = remaining is null || remaining < Options.AutofillLeadSeconds * 1000 || session.External is not null || session.State?.IsPlaying != true;
        if (!nearEnd)
        {
            return;
        }

        var due = await RunScopedAsync(async work =>
        {
            var room = await work.Db.Rooms.AsNoTracking()
                .Where(r => r.Id == session.RoomId)
                .Select(r => new { r.Settings, r.LastAutofillAt, r.Status })
                .FirstOrDefaultAsync();
            if (room is null || room.Status != Domain.Rooms.RoomStatus.Active || !room.Settings.AutoFill)
            {
                return false;
            }

            if (room.LastAutofillAt is { } last && now - last < TimeSpan.FromSeconds(Options.AutofillCooldownSeconds))
            {
                return false;
            }

            var waiting = await work.Db.QueueItems.CountAsync(i => i.RoomId == session.RoomId && (i.Status == QueueItemStatus.Pending || i.Status == QueueItemStatus.Next));
            var played = await work.Db.QueueItems.AnyAsync(i => i.RoomId == session.RoomId && i.StartedAt != null);
            return waiting == 0 && played; // only keep a party going; never start one on its own
        });

        if (!due || !_autofillInFlight.TryAdd(session.RoomId, 0))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                var dj = scope.ServiceProvider.GetRequiredService<Dj.DjService>();
                await dj.AutofillAsync(session.RoomId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "AI DJ autofill failed for room {RoomId}", session.RoomId);
            }
            finally
            {
                _autofillInFlight.TryRemove(session.RoomId, out _);
            }
        });
    }

    /// <summary>Hands the top-ranked waiting track to the speaker's queue (Pending → Next).</summary>
    private async Task PrimeAsync(Work work, SpeakerSession session)
    {
        await work.LockAsync();
        var next = await work.Db.QueueItems.Include(i => i.Track).FirstOrDefaultAsync(i => i.RoomId == work.RoomId && i.Status == QueueItemStatus.Next);
        if (next is null)
        {
            var settings = await work.Db.Rooms.Where(r => r.Id == work.RoomId).Select(r => r.Settings).FirstAsync();
            var topId = await work.Read.TopPendingAsync(work.RoomId, settings);
            if (topId is null)
            {
                return;
            }

            next = await work.Db.QueueItems.Include(i => i.Track).FirstAsync(i => i.Id == topId);
            next.Prime(clock.GetUtcNow());
            work.Fx.Parts |= RoomParts.Queue;
        }

        work.Fx.Commands.Add(BuildCommand(SpeakerCommand.Types.QueueNext, next, session));
    }

    /// <summary>
    /// Writes the finished item before another one starts playing. <c>ux_queue_one_playing</c> is checked per
    /// statement and EF Core orders a batch's UPDATEs by key, so an older item starting in the same batch would
    /// collide with the one still marked playing. Runs inside the room-lock transaction.
    /// </summary>
    private static Task FlushFinishedAsync(Work work) => work.Db.SaveChangesAsync();

    /// <summary>
    /// Finishes <paramref name="finishing"/> (if any) and starts the next track: the primed one, else the
    /// Fair-Play winner. Requires the room lock.
    /// </summary>
    private async Task AdvanceAsync(Work work, QueueItem? finishing, EndReason reason)
    {
        var now = clock.GetUtcNow();
        var fx = work.Fx;
        fx.Parts |= RoomParts.Queue | RoomParts.Playback;

        if (finishing is not null)
        {
            finishing.Finish(now, reason);
            var type = finishing.Status == QueueItemStatus.Skipped ? RoomEventTypes.TrackSkipped : RoomEventTypes.TrackFinished;
            EventLog.Add(work.Db, work.RoomId, null, type, new { finishing.Id, reason }, now);
            QuefyTelemetry.TracksEnded.Add(1, new KeyValuePair<string, object?>("reason", reason.ToString()));
            if (reason is EndReason.SkippedByVote or EndReason.SkippedByHost or EndReason.SpeakerError)
            {
                fx.Notices.Add((finishing.AddedByUserId, new NoticeDto(NoticeKinds.TrackSkipped, work.RoomId, finishing.Id, finishing.Track?.Title,
                    reason == EndReason.SpeakerError ? "unavailable" : reason == EndReason.SkippedByVote ? "vote" : "host")));
            }

            await FlushFinishedAsync(work);
        }

        var session = speakers.ForRoom(work.RoomId);
        if (session is null)
        {
            return; // Nothing can play; the next speaker to connect starts the queue.
        }

        var candidate = await work.Db.QueueItems.Include(i => i.Track).FirstOrDefaultAsync(i => i.RoomId == work.RoomId && i.Status == QueueItemStatus.Next);
        if (candidate is null)
        {
            var settings = await work.Db.Rooms.Where(r => r.Id == work.RoomId).Select(r => r.Settings).FirstAsync();
            var topId = await work.Read.TopPendingAsync(work.RoomId, settings);
            candidate = topId is null ? null : await work.Db.QueueItems.Include(i => i.Track).FirstAsync(i => i.Id == topId);
        }

        if (candidate is null)
        {
            if (reason is not (EndReason.Completed or EndReason.ReplacedOnSpeaker) && finishing is not null)
            {
                // Skipped with nothing queued: silence the skipped track (autoplay may keep going otherwise).
                fx.Commands.Add(new SpeakerCommand(session.Kind == SpeakerKind.Preview ? SpeakerCommand.Types.Stop : SpeakerCommand.Types.Pause));
            }

            return;
        }

        candidate.StartPlaying(now);
        EventLog.Add(work.Db, work.RoomId, candidate.AddedByUserId, RoomEventTypes.TrackStarted, new { candidate.Id, track = candidate.Track!.Ref }, now);
        fx.Commands.Add(BuildCommand(SpeakerCommand.Types.Play, candidate, session));
        if (candidate.Source != QueueItemSource.AiDj)
        {
            fx.Notices.Add((candidate.AddedByUserId, new NoticeDto(NoticeKinds.TrackPlaying, work.RoomId, candidate.Id, candidate.Track.Title)));
        }

        QuefyTelemetry.Transitions.Add(1, new KeyValuePair<string, object?>("gapless", false));
    }

    /// <summary>Interprets a speaker report against Quefy's view of the room.</summary>
    private async Task ReconcileAsync(Work work, SpeakerSession session, SpeakerStateReport report)
    {
        var now = clock.GetUtcNow();
        var previous = session.State;
        var firstReport = previous is null;
        session.Report(report, now);

        var playing = await PlayingAsync(work, tracking: false);
        var next = await work.Db.QueueItems.AsNoTracking().Include(i => i.Track)
            .FirstOrDefaultAsync(i => i.RoomId == work.RoomId && i.Status == QueueItemStatus.Next);

        bool Is(QueueItem? item) => item is not null &&
            (report.ItemId == item.Id || (report.ItemId is null && report.Uri is not null && report.Uri == item.Track!.SpotifyUri));

        await CaptureSpotifyIdAsync(work, report, playing, next);

        var idle = report.Uri is null && report.ItemId is null;
        if (Is(playing))
        {
            session.PendingPlayItemId = null;
            session.PlaySentAt = null; // confirmed: the in-flight guard no longer applies
            session.External = null;
            var ended = !report.IsPlaying && report.DurationMs > 0 && report.PositionMs >= report.DurationMs - 1500;
            if (ended && !session.PlayInFlight(now, PlayGrace))
            {
                await work.LockAsync();
                await AdvanceAsync(work, await PlayingAsync(work), EndReason.Completed);
                return;
            }

            var toggled = previous?.IsPlaying != report.IsPlaying;
            var expected = previous is null ? report.PositionMs : previous.PositionMs + (previous.IsPlaying ? (long)(now - session.StateAt).TotalMilliseconds : 0);
            var seeked = Math.Abs(report.PositionMs - expected) > 4000;
            if (toggled || seeked || firstReport)
            {
                work.Fx.Parts |= RoomParts.Playback;
            }

            return;
        }

        if (Is(next))
        {
            // Gapless handover completed on the speaker.
            await work.LockAsync();
            var finishing = await PlayingAsync(work);
            var tracked = await work.Db.QueueItems.Include(i => i.Track).FirstAsync(i => i.Id == next!.Id);
            if (finishing is not null)
            {
                finishing.Finish(now, EndReason.Completed);
                EventLog.Add(work.Db, work.RoomId, null, RoomEventTypes.TrackFinished, new { finishing.Id, reason = EndReason.Completed }, now);
                QuefyTelemetry.TracksEnded.Add(1, new KeyValuePair<string, object?>("reason", EndReason.Completed.ToString()));
                await FlushFinishedAsync(work);
            }

            tracked.StartPlaying(now - TimeSpan.FromMilliseconds(Math.Max(0, report.PositionMs)));
            EventLog.Add(work.Db, work.RoomId, tracked.AddedByUserId, RoomEventTypes.TrackStarted, new { tracked.Id, track = tracked.Track!.Ref, gapless = true }, now);
            session.PrimedItemId = null;
            session.PendingPlayItemId = null;
            session.PlaySentAt = null;
            session.External = null;
            work.Fx.Parts |= RoomParts.Queue | RoomParts.Playback;
            if (tracked.Source != QueueItemSource.AiDj)
            {
                work.Fx.Notices.Add((tracked.AddedByUserId, new NoticeDto(NoticeKinds.TrackPlaying, work.RoomId, tracked.Id, tracked.Track.Title)));
            }

            QuefyTelemetry.Transitions.Add(1, new KeyValuePair<string, object?>("gapless", true));
            return;
        }

        if (session.PlayInFlight(now, PlayGrace))
        {
            return; // Our play command hasn't landed yet.
        }

        if (idle)
        {
            if (playing is not null && firstReport)
            {
                // Speaker (re)connected with nothing loaded: resume the current track.
                var item = await work.Db.QueueItems.AsNoTracking().Include(i => i.Track).FirstAsync(i => i.Id == playing.Id);
                work.Fx.Commands.Add(BuildCommand(SpeakerCommand.Types.Play, item, session));
                return;
            }

            await work.LockAsync();
            await AdvanceAsync(work, await PlayingAsync(work), EndReason.Completed);
            return;
        }

        // The speaker plays something Quefy didn't queue (Spotify autoplay or a manual pick).
        if (!report.IsPlaying && playing is null)
        {
            return;
        }

        var hasWaiting = await work.Db.QueueItems.AnyAsync(i => i.RoomId == work.RoomId && (i.Status == QueueItemStatus.Pending || i.Status == QueueItemStatus.Next));
        if (playing is not null || hasWaiting)
        {
            await work.LockAsync();
            await AdvanceAsync(work, await PlayingAsync(work), EndReason.ReplacedOnSpeaker);
            if (work.Fx.Commands.Count > 0)
            {
                return;
            }
        }

        var external = new ExternalTrackDto(report.Title ?? "", report.Artist ?? "", report.ArtworkUrl);
        if (session.External != external)
        {
            session.External = external;
            work.Fx.Parts |= RoomParts.Playback;
        }
    }

    /// <summary>The bridge resolved a Spotify id for our track: remember it for next time.</summary>
    private static async Task CaptureSpotifyIdAsync(Work work, SpeakerStateReport report, QueueItem? playing, QueueItem? next)
    {
        if (report.ItemId is null || report.Uri is null || !report.Uri.StartsWith("spotify:track:", StringComparison.Ordinal))
        {
            return;
        }

        var item = report.ItemId == playing?.Id ? playing : report.ItemId == next?.Id ? next : null;
        if (item?.Track is null || item.Track.SpotifyId is not null)
        {
            return;
        }

        var track = await work.Db.Tracks.FirstAsync(t => t.Id == item.TrackId);
        track.SetSpotifyId(report.Uri["spotify:track:".Length..]);
        if (!work.Locked)
        {
            await work.Db.SaveChangesAsync();
        }
    }

    private SpeakerCommand BuildCommand(string type, QueueItem item, SpeakerSession session)
    {
        var t = item.Track!;
        return new SpeakerCommand(
            type,
            item.Id,
            Uri: session.Kind == SpeakerKind.SpotifyBridge ? t.SpotifyUri : null,
            PreviewUrl: session.Kind == SpeakerKind.Preview ? $"/api/v1/catalog/tracks/{t.Ref}/preview" : null,
            Title: t.Title,
            Artist: t.Artist,
            ArtworkUrl: t.ArtworkUrl,
            DurationMs: t.DurationMs,
            PositionMs: 0,
            Isrc: t.Isrc);
    }

    private static Task<QueueItem?> PlayingAsync(Work work, bool tracking = true)
    {
        var query = work.Db.QueueItems.Include(i => i.Track).Where(i => i.RoomId == work.RoomId && i.Status == QueueItemStatus.Playing);
        return (tracking ? query : query.AsNoTracking()).FirstOrDefaultAsync();
    }

    // ─────────────────────────── Plumbing ───────────────────────────

    private async Task RunAsync(Guid roomId, Func<Work, Task> body, bool rethrow = false)
    {
        var gate = _gates.GetOrAdd(roomId, _ => new SemaphoreSlim(1, 1));
        var fx = new Effects();
        await gate.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            await using (var work = new Work(roomId, scope.ServiceProvider, fx))
            {
                await body(work);
                await work.CommitAsync();
            }

            // Still inside the gate: speaker state flags and commands stay consistent with the commit.
            var session = speakers.ForRoom(roomId);
            if (session is not null)
            {
                foreach (var command in fx.Commands)
                {
                    Track(session, command);
                    await gateway.SendAsync(session.ConnectionId, command);
                }
            }
        }
        catch (Exception ex) when (!rethrow)
        {
            log.LogWarning(ex, "Playback operation failed for room {RoomId}", roomId);
            return;
        }
        finally
        {
            gate.Release();
        }

        foreach (var (userId, notice) in fx.Notices)
        {
            await notifier.NoticeAsync(userId, notice);
        }

        broadcaster.Publish(roomId, fx.Parts);
    }

    private async Task<T> RunScopedAsync<T>(Func<Work, Task<T>> query)
    {
        using var scope = scopes.CreateScope();
        await using var work = new Work(Guid.Empty, scope.ServiceProvider, new Effects());
        return await query(work);
    }

    private async Task SendDirectAsync(Guid roomId, SpeakerCommand command)
    {
        var session = speakers.ForRoom(roomId) ?? throw new QuefyException(Errors.SpeakerOffline);
        await gateway.SendAsync(session.ConnectionId, command);
    }

    private void Track(SpeakerSession session, SpeakerCommand command)
    {
        var now = clock.GetUtcNow();
        switch (command.Type)
        {
            case SpeakerCommand.Types.Play:
                session.PendingPlayItemId = command.ItemId;
                session.PlaySentAt = now;
                session.PrimedItemId = null;
                session.External = null;
                break;
            case SpeakerCommand.Types.QueueNext:
                session.PrimedItemId = command.ItemId;
                session.PrimedAt = now;
                break;
            case SpeakerCommand.Types.ClearNext:
            case SpeakerCommand.Types.Stop:
                session.PrimedItemId = null;
                break;
        }
    }
}
