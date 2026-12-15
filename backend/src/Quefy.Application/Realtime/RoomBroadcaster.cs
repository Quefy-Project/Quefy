using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Rooms;

namespace Quefy.Application.Realtime;

[Flags]
public enum RoomParts
{
    None = 0,
    Queue = 1,
    Playback = 2,
    Members = 4,
    Room = 8,
    Vibe = 16,
    All = Queue | Playback | Members | Room | Vibe,
}

/// <summary>
/// Coalescing fan-out. Commands only mark which parts of a room changed; a short debounce merges bursts
/// (ten votes in 50 ms → one queue event), and one flush per room at a time builds fresh read models
/// labelled with the room version. Clients drop events older than what they already have.
/// </summary>
public sealed class RoomBroadcaster(IServiceScopeFactory scopes, IRoomNotifier notifier, ILogger<RoomBroadcaster> log)
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(60);

    private sealed class Pending
    {
        public RoomParts Parts;
        public bool Scheduled;
        public readonly SemaphoreSlim Gate = new(1, 1);
    }

    private readonly ConcurrentDictionary<Guid, Pending> _pending = new();

    public void Publish(Guid roomId, RoomParts parts)
    {
        if (parts == RoomParts.None)
        {
            return;
        }

        var p = _pending.GetOrAdd(roomId, _ => new Pending());
        lock (p)
        {
            p.Parts |= parts;
            if (p.Scheduled)
            {
                return;
            }

            p.Scheduled = true;
        }

        _ = FlushAsync(roomId, p);
    }

    private async Task FlushAsync(Guid roomId, Pending p)
    {
        await Task.Delay(Debounce);
        await p.Gate.WaitAsync();
        try
        {
            RoomParts parts;
            lock (p)
            {
                parts = p.Parts;
                p.Parts = RoomParts.None;
                p.Scheduled = false;
            }

            if (parts == RoomParts.None)
            {
                return;
            }

            using var scope = scopes.CreateScope();
            var read = scope.ServiceProvider.GetRequiredService<RoomReadModel>();

            if (parts.HasFlag(RoomParts.Room))
            {
                await notifier.RoomChangedAsync(roomId, await read.GetRoomAsync(roomId));
                Count("room");
            }

            if (parts.HasFlag(RoomParts.Vibe))
            {
                await notifier.VibeChangedAsync(roomId, await read.GetVibeStateAsync(roomId));
                Count("vibe");
            }

            if (parts.HasFlag(RoomParts.Members))
            {
                await notifier.MembersChangedAsync(roomId, await read.GetMembersAsync(roomId));
                Count("members");
            }

            if (parts.HasFlag(RoomParts.Queue))
            {
                await notifier.QueueChangedAsync(roomId, await read.GetQueueAsync(roomId));
                Count("queue");
            }

            if (parts.HasFlag(RoomParts.Playback))
            {
                await notifier.PlaybackChangedAsync(roomId, await read.GetPlaybackAsync(roomId));
                Count("playback");
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Realtime flush failed for room {RoomId}", roomId);
        }
        finally
        {
            p.Gate.Release();
        }
    }

    private static void Count(string kind) =>
        QuefyTelemetry.RealtimeBroadcasts.Add(1, new KeyValuePair<string, object?>("kind", kind));
}
