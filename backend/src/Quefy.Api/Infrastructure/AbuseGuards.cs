using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Quefy.Application.Common;
using Quefy.Domain.Common;

namespace Quefy.Api.Infrastructure;

/// <summary>
/// Locks a client IP out of speaker pairing after <see cref="MaxFailures"/> wrong codes within <see cref="Window"/>.
/// The per-IP rate limit alone allows 10 guesses a minute (14,400 a day); with the lockout it is 10 per 15 minutes.
/// In memory, like the other limits: one API node.
/// </summary>
public sealed class PairingGuard(TimeProvider clock)
{
    public const int MaxFailures = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset Since)> failures = new();

    /// <summary>How long the client must wait, or null when it may try a code.</summary>
    public TimeSpan? LockedFor(string client)
    {
        if (!failures.TryGetValue(client, out var entry))
        {
            return null;
        }

        var left = entry.Since + Window - clock.GetUtcNow();
        if (left <= TimeSpan.Zero)
        {
            failures.TryRemove(client, out _);
            return null;
        }

        return entry.Failures >= MaxFailures ? left : null;
    }

    public void Failed(string client)
    {
        var now = clock.GetUtcNow();
        if (failures.Count > 10_000)
        {
            foreach (var (key, value) in failures)
            {
                if (value.Since + Window <= now)
                {
                    failures.TryRemove(key, out _);
                }
            }
        }

        failures.AddOrUpdate(client, (1, now), (_, e) => e.Since + Window <= now ? (1, now) : (e.Failures + 1, e.Since));
    }

    public void Succeeded(string client) => failures.TryRemove(client, out _);
}

/// <summary>
/// Token bucket per hub connection (30 calls, refilled at 10 a second), so one socket can't flood the room or
/// speaker hub. A rejected call fails with the <c>rate_limited</c> code.
/// </summary>
public sealed class HubRateLimitFilter : IHubFilter
{
    private const string Key = "rateLimiter";

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var items = context.Context.Items;
        if (!items.TryGetValue(Key, out var stored) || stored is not RateLimiter limiter)
        {
            limiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
            {
                TokenLimit = 30,
                TokensPerPeriod = 10,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = 0,
            });
            items[Key] = limiter;
        }

        using var lease = limiter.AttemptAcquire();
        if (!lease.IsAcquired)
        {
            QuefyTelemetry.RateLimitRejections.Add(1, new KeyValuePair<string, object?>("policy", "hub"));
            throw new HubException(Errors.RateLimited.Code);
        }

        return await next(context);
    }

    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        try
        {
            await next(context, exception);
        }
        finally
        {
            if (context.Context.Items.TryGetValue(Key, out var stored) && stored is RateLimiter limiter)
            {
                await limiter.DisposeAsync();
            }
        }
    }
}
