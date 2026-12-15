using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Vibes;

/// <summary>Work for the enrichment + vibe pipeline. <see cref="ItemId"/> is null for enrichment-only jobs.</summary>
public sealed record TrackJob(Guid? RoomId, Guid? ItemId, Guid TrackId, DateTimeOffset EnqueuedAt);

/// <summary>
/// Bounded producer–consumer channel. Producers (API requests) never block: when the pipeline is
/// saturated the oldest job is dropped (a later re-evaluation will catch up). Backpressure protects the
/// LLM and upstream APIs from bursts.
/// </summary>
public sealed class TrackProcessingQueue
{
    private readonly Channel<TrackJob> _channel = Channel.CreateBounded<TrackJob>(new BoundedChannelOptions(2_000)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    });

    public void Enqueue(TrackJob job) => _channel.Writer.TryWrite(job);

    public ChannelReader<TrackJob> Reader => _channel.Reader;

    public int Backlog => _channel.Reader.Count;
}

/// <summary>
/// Single consumer with micro-batching: waits for the first job, then gathers up to
/// <see cref="BatchSize"/> jobs or <see cref="BatchWindow"/>, so one LLM call judges several tracks.
/// </summary>
public sealed class TrackProcessingWorker(TrackProcessingQueue queue, IServiceScopeFactory scopes, ILogger<TrackProcessingWorker> log) : BackgroundService
{
    public const int BatchSize = 8;
    public static readonly TimeSpan BatchWindow = TimeSpan.FromMilliseconds(400);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RequeueUnfinishedAsync(stoppingToken);
        var reader = queue.Reader;
        while (await reader.WaitToReadAsync(stoppingToken))
        {
            var batch = new List<TrackJob>(BatchSize);
            using (var window = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
            {
                window.CancelAfter(BatchWindow);
                try
                {
                    while (batch.Count < BatchSize)
                    {
                        if (reader.TryRead(out var job))
                        {
                            batch.Add(job);
                            continue;
                        }

                        if (batch.Count == 0 || !await reader.WaitToReadAsync(window.Token))
                        {
                            break;
                        }
                    }
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // Batch window elapsed.
                }
            }

            if (batch.Count == 0)
            {
                continue;
            }

            try
            {
                using var scope = scopes.CreateScope();
                var pipeline = scope.ServiceProvider.GetRequiredService<VibePipeline>();
                await pipeline.ProcessAsync(batch, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Track processing batch of {Count} failed", batch.Count);
            }
        }
    }

    /// <summary>
    /// Jobs live only in memory, so a restart loses them and their items would say "checking" for ever. The database
    /// still marks those items as Checking: queue them again before taking new work.
    /// </summary>
    public async Task RequeueUnfinishedAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
            QueueItemStatus[] open = [QueueItemStatus.Pending, QueueItemStatus.AwaitingApproval, QueueItemStatus.Next, QueueItemStatus.Playing];
            var unfinished = await db.QueueItems.AsNoTracking()
                .Where(i => i.VibeVerdict == VibeVerdict.Checking && open.Contains(i.Status))
                .Where(i => db.Rooms.Any(r => r.Id == i.RoomId && r.Status == RoomStatus.Active))
                .OrderBy(i => i.Id)
                .Select(i => new { i.RoomId, i.Id, i.TrackId })
                .Take(1_000)
                .ToListAsync(ct);
            foreach (var item in unfinished)
            {
                queue.Enqueue(new TrackJob(item.RoomId, item.Id, item.TrackId, now));
            }

            if (unfinished.Count > 0)
            {
                log.LogInformation("Re-queued {Count} vibe checks left unfinished by the previous run", unfinished.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Could not re-queue unfinished vibe checks");
        }
    }
}
