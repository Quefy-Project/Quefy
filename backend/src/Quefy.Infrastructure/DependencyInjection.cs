using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Infrastructure.External;
using Quefy.Infrastructure.Persistence;

namespace Quefy.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Quefy")
            ?? throw new InvalidOperationException("Connection string 'Quefy' is missing. Run scripts/db.ps1 or set ConnectionStrings:Quefy.");

        services.AddDbContext<QuefyDbContext>(o => o
            .UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable("__ef_migrations")
                // Metrics and traces name the pool "quefy" instead of the connection string (host, database, user).
                .ConfigureDataSource(ds => ds.Name = "quefy"))
            .UseSnakeCaseNamingConvention());
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<QuefyDbContext>());

        const string userAgent = "Quefy/1.0 (+https://github.com/Quefy-Project/Quefy)";

        // Retry with jitter + circuit breaker + per-attempt and total timeouts (Polly v8 pipeline).
        services.AddHttpClient<ICatalogProvider, DeezerCatalogProvider>(c =>
            {
                c.BaseAddress = new Uri("https://api.deezer.com/");
                c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            })
            .AddStandardResilienceHandler(o => Configure(o, attempt: 5, total: 12, retries: 2));

        services.AddHttpClient<IAudioFeaturesProvider, ReccoBeatsFeaturesProvider>(c =>
            {
                c.BaseAddress = new Uri("https://api.reccobeats.com/");
                c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            })
            .AddStandardResilienceHandler(o => Configure(o, attempt: 6, total: 10, retries: 1));

        services.AddHttpClient<IArtworkColorExtractor, ArtworkColorExtractor>(c => c.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent))
            .AddStandardResilienceHandler(o => Configure(o, attempt: 5, total: 8, retries: 1));

        services.AddSingleton<OpenRouterRuntime>();
        services.AddHttpClient<ILanguageModel, OpenRouterLanguageModel>((sp, c) =>
            {
                var ai = sp.GetRequiredService<IOptions<AiOptions>>().Value;
                c.BaseAddress = new Uri(ai.BaseUrl.EndsWith('/') ? ai.BaseUrl : ai.BaseUrl + "/");
                c.Timeout = Timeout.InfiniteTimeSpan; // the resilience pipeline owns timeouts
            })
            .AddStandardResilienceHandler(o => Configure(o, attempt: 30, total: 45, retries: 1));

        return services;
    }

    private static void Configure(HttpStandardResilienceOptions o, int attempt, int total, int retries)
    {
        o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(attempt);
        o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(total);
        o.Retry.MaxRetryAttempts = retries;
        o.Retry.UseJitter = true;
        o.Retry.Delay = TimeSpan.FromMilliseconds(300);
        o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(attempt * 2, 30));
        o.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(15);
    }
}
