using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Quefy.Api.Hubs;
using Quefy.Api.Infrastructure;
using Quefy.Application;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Domain.Common;
using Quefy.Infrastructure;
using Quefy.Infrastructure.Persistence;
using Scalar.AspNetCore;

// Keys such as OPENROUTER_API_KEY may live in a gitignored .env (real environment variables win).
var dotEnvFile = DotEnv.Load();
var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrWhiteSpace(builder.Configuration[$"{AiOptions.Section}:ApiKey"])
    && Environment.GetEnvironmentVariable("OPENROUTER_API_KEY") is { Length: > 0 } openRouterKey)
{
    builder.Configuration[$"{AiOptions.Section}:ApiKey"] = openRouterKey;
}

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 256 * 1024);

builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);
builder.AddQuefyObservability();

// Ports implemented by the web host.
builder.Services.AddSingleton<PublicUrls>();
builder.Services.AddSingleton<IPublicUrls>(sp => sp.GetRequiredService<PublicUrls>());
builder.Services.AddSingleton<IAccessTokenIssuer, JwtTokenIssuer>();
builder.Services.AddSingleton<IRoomNotifier, SignalRRoomNotifier>();
builder.Services.AddSingleton<ISpeakerGateway, SignalRSpeakerGateway>();
builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();
builder.Services.AddSingleton<PairingGuard>();

static void ConfigureJson(JsonSerializerOptions o)
{
    o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
}

builder.Services.AddControllers()
    .AddJsonOptions(o => ConfigureJson(o.JsonSerializerOptions))
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = context =>
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = Errors.ValidationFailed.Title,
            Type = Problems.TypeBase + Errors.ValidationFailed.Code,
            Extensions = { ["code"] = Errors.ValidationFailed.Code },
        };
        Problems.Enrich(problem, context.HttpContext);
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    });

builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx => Problems.Enrich(ctx.ProblemDetails, ctx.HttpContext));
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddQuefyRateLimiting();
builder.Services.AddQuefyOpenApi();

builder.Services.AddSignalR(o =>
    {
        o.AddFilter<ErrorCodeHubFilter>();
        o.AddFilter<HubRateLimitFilter>();
        o.EnableDetailedErrors = builder.Environment.IsDevelopment();
        o.KeepAliveInterval = TimeSpan.FromSeconds(10);
        o.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
    })
    .AddJsonProtocol(o => ConfigureJson(o.PayloadSerializerOptions));

var auth = builder.Configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = auth.Issuer,
        ValidAudience = auth.Audience,
        IssuerSigningKey = JwtTokenIssuer.SigningKey(auth),
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "name",
    };
    o.Events = new JwtBearerEvents
    {
        // Browsers can't set headers on WebSockets: hubs take the token from the query string.
        OnMessageReceived = ctx =>
        {
            var token = ctx.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
            {
                ctx.Token = token;
            }

            return Task.CompletedTask;
        },
    };
});
builder.Services.AddAuthorizationBuilder()
    .SetDefaultPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser()
        .RequireClaim(QuefyClaims.Type, QuefyClaims.UserType)
        .Build())
    .AddPolicy(QuefyClaims.SpeakerPolicy, p => p.RequireAuthenticatedUser().RequireClaim(QuefyClaims.Type, QuefyClaims.SpeakerType));

var app = builder.Build();
var appOptions = builder.Configuration.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();

// Behind a tunnel (cloudflared / ngrok) or a load balancer, scheme and client IP arrive in X-Forwarded-* headers.
// Only loopback (where a tunnel agent on the same machine connects from) and the proxies listed in
// App:TrustedProxies are trusted: trusting every peer let any client spoof X-Forwarded-For and dodge the per-IP
// rate limits.
var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost };
foreach (var proxy in appOptions.TrustedProxies.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()))
{
    if (proxy.Contains('/'))
    {
        forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy));
    }
    else
    {
        var address = IPAddress.Parse(proxy);
        forwarded.KnownProxies.Add(address);
        forwarded.KnownProxies.Add(address.MapToIPv6());
    }
}

app.UseForwardedHeaders(forwarded);

app.UseExceptionHandler();
app.UseStatusCodePages();

app.Use(async (http, next) =>
{
    http.RequestServices.GetRequiredService<PublicUrls>().Observe(http.Request);
    var headers = http.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers.XFrameOptions = "DENY";
    // The Spotify bridge runs on an https origin inside Spotify's Chromium and calls a localhost API:
    // answer Private Network Access preflights.
    if (http.Request.Headers["Access-Control-Request-Private-Network"] == "true")
    {
        headers["Access-Control-Allow-Private-Network"] = "true";
    }

    await next();
});

// Metrics expose internals (routes, pool sizes, AI usage): with App:MetricsPort set they are served only on that
// unpublished port, where Prometheus scrapes them from inside the network.
if (appOptions.MetricsPort is int metricsPort)
{
    app.Use(async (http, next) =>
    {
        if (http.Request.Path.StartsWithSegments("/metrics") != (http.Connection.LocalPort == metricsPort))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next();
    });
}

app.UseCors(cors =>
{
    cors.AllowAnyHeader().AllowAnyMethod().AllowCredentials().WithExposedHeaders("Retry-After", "Idempotent-Replayed");
    if (app.Environment.IsDevelopment())
    {
        cors.SetIsOriginAllowed(_ => true);
    }
    else
    {
        cors.WithOrigins(appOptions.CorsOrigins);
    }
});

// The web app loads only its own scripts; covers and previews come from the Deezer CDN over https.
const string WebAppCsp = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' https: data: blob:; " +
    "media-src 'self' https: blob:; font-src 'self' data:; connect-src 'self' https: wss:; worker-src 'self' blob:; " +
    "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.ContentSecurityPolicy = WebAppCsp;
        }
    },
});
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
app.MapScalarApiReference("/docs", o => o
    .WithTitle("Quefy API")
    .WithOpenApiRoutePattern("/openapi/{documentName}.json")
    .AddPreferredSecuritySchemes("Bearer")).AllowAnonymous();

app.MapControllers();
app.MapHub<RoomHub>("/hubs/room");
app.MapHub<SpeakerHub>("/hubs/speaker");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous().DisableRateLimiting();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous().DisableRateLimiting();
app.MapPrometheusScrapingEndpoint("/metrics").DisableRateLimiting();

// Single-page web app (guests who scan the QR code with their camera) with API-aware fallback.
app.MapFallback(async http =>
{
    var path = http.Request.Path;
    if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs"))
    {
        http.Response.StatusCode = StatusCodes.Status404NotFound;
        await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails { Status = 404, Title = "No such endpoint." },
        });
        return;
    }

    var index = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
    if (index.Exists)
    {
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers.CacheControl = "no-cache";
        http.Response.Headers.ContentSecurityPolicy = WebAppCsp;
        await http.Response.SendFileAsync(index);
        return;
    }

    http.Response.ContentType = "text/html; charset=utf-8";
    await http.Response.WriteAsync("""
        <!doctype html><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Quefy</title><body style="font:17px -apple-system,system-ui,sans-serif;padding:24px;max-width:560px">
        <h1>Quefy API is running</h1><p>The web app isn't built yet — run <code>scripts/build-web.ps1</code>.</p>
        <p><a href="/docs">API reference</a></p></body>
        """);
}).AllowAnonymous();

Observability.RegisterGauges(app.Services);

var ai = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
app.Logger.LogInformation("Environment file: {File}. AI: {State} (model {Model})",
    dotEnvFile ?? "none", string.IsNullOrWhiteSpace(ai.ApiKey) ? "off (no OpenRouter key; deterministic fallbacks)" : "on", ai.Model);

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<QuefyDbContext>().Database.MigrateAsync();
}

app.Run();

public partial class Program;
