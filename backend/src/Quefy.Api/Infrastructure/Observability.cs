using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Quefy.Application.Common;
using Quefy.Application.Playback;
using Quefy.Application.Realtime;
using Quefy.Application.Vibes;
using Quefy.Infrastructure.Persistence;

namespace Quefy.Api.Infrastructure;

/// <summary>
/// OpenTelemetry traces, metrics and logs. Metrics are scraped at /metrics (Prometheus) and, when
/// OTEL_EXPORTER_OTLP_ENDPOINT is set, everything is exported over OTLP (Aspire Dashboard, Grafana LGTM…).
/// </summary>
public static class Observability
{
    public static WebApplicationBuilder AddQuefyObservability(this WebApplicationBuilder builder)
    {
        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService("quefy-api", serviceVersion: "1.0.0"))
            .WithTracing(t => t
                .AddSource(QuefyTelemetry.Name)
                .AddSource("Microsoft.AspNetCore.SignalR.Server")
                .AddAspNetCoreInstrumentation(o => o.Filter = http => !http.Request.Path.StartsWithSegments("/metrics") && !http.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                .AddNpgsql())
            .WithMetrics(m => m
                .AddMeter(QuefyTelemetry.Name)
                .AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel", "Microsoft.AspNetCore.Http.Connections",
                    "Microsoft.AspNetCore.RateLimiting", "Microsoft.AspNetCore.Diagnostics", "System.Net.Http", "Npgsql", "System.Runtime")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddPrometheusExporter());

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }

        builder.Logging.AddOpenTelemetry(o =>
        {
            o.IncludeFormattedMessage = true;
            o.IncludeScopes = true;
        });

        builder.Services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"]);

        return builder;
    }

    /// <summary>Gauges backed by in-memory state (registered once the container exists).</summary>
    public static void RegisterGauges(IServiceProvider services)
    {
        var presence = services.GetRequiredService<PresenceTracker>();
        var speakers = services.GetRequiredService<SpeakerRegistry>();
        var pipeline = services.GetRequiredService<TrackProcessingQueue>();
        QuefyTelemetry.Meter.CreateObservableGauge("quefy.realtime.connections", () => presence.OnlineCount, description: "Open room-hub connections");
        QuefyTelemetry.Meter.CreateObservableGauge("quefy.rooms.with_presence", () => presence.RoomsWithPresence, description: "Rooms with at least one connected member");
        QuefyTelemetry.Meter.CreateObservableGauge("quefy.speakers.connected", () => speakers.Count, description: "Speakers connected to this node");
        QuefyTelemetry.Meter.CreateObservableGauge("quefy.pipeline.backlog", () => pipeline.Backlog, description: "Track enrichment/vibe jobs waiting");
    }

    private sealed class DatabaseHealthCheck(QuefyDbContext db) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
            await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("PostgreSQL unreachable");
    }
}
