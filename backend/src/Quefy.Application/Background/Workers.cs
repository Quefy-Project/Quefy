using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Playback;
using Quefy.Application.Queue;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Background;

/// <summary>Drives <see cref="PlaybackOrchestrator.TickAsync"/> on a fixed cadence.</summary>
public sealed class PlaybackTicker(PlaybackOrchestrator orchestrator, IOptions<PlaybackOptions> options, ILogger<PlaybackTicker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(250, options.Value.TickMilliseconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await orchestrator.TickAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Playback tick failed");
            }
        }
    }
}

/// <summary>Persists presence leases: members with a live connection get last_active_at refreshed every minute.</summary>
public sealed class PresenceFlusher(PresenceTracker presence, IServiceScopeFactory scopes, TimeProvider clock, ILogger<PresenceFlusher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var online = presence.AllOnline().GroupBy(p => p.RoomId).ToList();
                if (online.Count == 0)
                {
                    continue;
                }

                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var now = clock.GetUtcNow();
                foreach (var room in online)
                {
                    var users = room.Select(r => r.UserId).ToList();
                    await db.RoomMembers
                        .Where(m => m.RoomId == room.Key && users.Contains(m.UserId))
                        .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastActiveAt, now), stoppingToken);
                    await db.Rooms
                        .Where(r => r.Id == room.Key)
                        .ExecuteUpdateAsync(s => s.SetProperty(r => r.LastActivityAt, now), stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(ex, "Presence flush failed");
            }
        }
    }
}

/// <summary>
/// Data retention policy and room expiry, hourly:
/// idempotency records 24 h · pairing codes 1 day · refresh tokens 7 days after expiry/revocation ·
/// room events 90 days · vibe evaluations 90 days · unused catalog tracks 90 days · ended rooms 30 days ·
/// anonymous users inactive 180 days · active rooms idle for <see cref="PlaybackOptions.RoomIdleHours"/> are ended.
/// </summary>
public sealed class RetentionWorker(IServiceScopeFactory scopes, AddThrottle throttle, IOptions<PlaybackOptions> options, TimeProvider clock, ILogger<RetentionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Retention run failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var rooms = scope.ServiceProvider.GetRequiredService<RoomService>();
        var now = clock.GetUtcNow();

        // Expire idle rooms through the normal path so speakers stop and clients are told.
        var idleSince = now.AddHours(-options.Value.RoomIdleHours);
        var idle = await db.Rooms.Where(r => r.Status == RoomStatus.Active && r.LastActivityAt < idleSince).Select(r => r.Id).Take(50).ToListAsync(ct);
        foreach (var roomId in idle)
        {
            await using (var tx = await db.BeginTransactionAsync(ct))
            {
                await db.LockRoomAsync(roomId, ct);
                var room = await db.Rooms.FirstAsync(r => r.Id == roomId, ct);
                if (room.IsActive)
                {
                    await rooms.EndInternalAsync(room, null, ct);
                }

                await tx.CommitAsync(ct);
            }

            await rooms.AfterEndAsync(roomId);
        }

        var deleted = 0;
        deleted += await db.IdempotencyRecords.Where(r => r.ExpiresAt < now).ExecuteDeleteAsync(ct);
        deleted += await db.PairingCodes.Where(c => c.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        deleted += await db.RefreshTokens.Where(t => t.ExpiresAt < now.AddDays(-7) || t.RevokedAt < now.AddDays(-7)).ExecuteDeleteAsync(ct);
        deleted += await db.RoomEvents.Where(e => e.CreatedAt < now.AddDays(-90)).ExecuteDeleteAsync(ct);
        deleted += await db.VibeEvaluations.Where(e => e.CreatedAt < now.AddDays(-90)).ExecuteDeleteAsync(ct);
        deleted += await db.Rooms.Where(r => r.Status == RoomStatus.Ended && r.EndedAt < now.AddDays(-30)).ExecuteDeleteAsync(ct);
        deleted += await db.Tracks.Where(t => t.LastUsedAt < now.AddDays(-90) && !db.QueueItems.Any(i => i.TrackId == t.Id)).ExecuteDeleteAsync(ct);
        deleted += await db.Users.Where(u => !u.IsSystem && u.LastSeenAt < now.AddDays(-180) &&
                !db.RoomMembers.Any(m => m.UserId == u.Id) && !db.QueueItems.Any(i => i.AddedByUserId == u.Id))
            .ExecuteDeleteAsync(ct);

        throttle.Prune(TimeSpan.FromHours(1));
        if (deleted > 0 || idle.Count > 0)
        {
            log.LogInformation("Retention: ended {Rooms} idle rooms, deleted {Rows} expired rows", idle.Count, deleted);
        }
    }
}
