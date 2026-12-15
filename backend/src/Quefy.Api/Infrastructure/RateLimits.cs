using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Quefy.Application.Common;
using Quefy.Domain.Common;

namespace Quefy.Api.Infrastructure;

/// <summary>
/// Token-bucket / fixed-window limits partitioned per user (JWT sub) or per IP for anonymous calls.
/// Rejections are RFC 9457 problems (429 rate_limited) with Retry-After.
/// </summary>
public static class RateLimits
{
    public const string Auth = "auth";
    public const string Join = "join";
    public const string Pair = "pair";
    public const string Search = "search";
    public const string Ai = "ai";

    public static IServiceCollection AddQuefyRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                RateLimitPartition.GetTokenBucketLimiter(PartitionKey(http), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 120,
                    TokensPerPeriod = 40,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                    QueueLimit = 0,
                }));

            o.AddPolicy(Auth, http => Fixed($"auth:{Ip(http)}", 20, TimeSpan.FromMinutes(1)));
            o.AddPolicy(Join, http => Fixed($"join:{Ip(http)}", 30, TimeSpan.FromMinutes(1)));
            o.AddPolicy(Pair, http => Fixed($"pair:{Ip(http)}", 10, TimeSpan.FromMinutes(1)));
            o.AddPolicy(Search, http => RateLimitPartition.GetSlidingWindowLimiter($"search:{PartitionKey(http)}", _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 90,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
            }));
            o.AddPolicy(Ai, http => Fixed($"ai:{PartitionKey(http)}", 12, TimeSpan.FromMinutes(1)));

            o.OnRejected = async (context, ct) =>
            {
                var http = context.HttpContext;
                var policy = http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "global";
                QuefyTelemetry.RateLimitRejections.Add(1, new KeyValuePair<string, object?>("policy", policy));

                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? (int)Math.Ceiling(wait.TotalSeconds) : 10;
                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);

                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = Errors.RateLimited.Title,
                    Type = Problems.TypeBase + Errors.RateLimited.Code,
                    Extensions = { ["code"] = Errors.RateLimited.Code, ["retryAfterSeconds"] = retryAfter, ["policy"] = policy },
                };
                var writer = http.RequestServices.GetRequiredService<IProblemDetailsService>();
                await writer.WriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem });
            };
        });

        return services;
    }

    private static RateLimitPartition<string> Fixed(string key, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });

    private static string PartitionKey(HttpContext http) =>
        http.User.FindFirstValue(QuefyClaims.Subject) is { } sub ? $"u:{sub}" : $"ip:{Ip(http)}";

    private static string Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
