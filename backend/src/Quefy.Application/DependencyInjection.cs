using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Quefy.Application.Auth;
using Quefy.Application.Background;
using Quefy.Application.Catalog;
using Quefy.Application.Common;
using Quefy.Application.Dj;
using Quefy.Application.Playback;
using Quefy.Application.Queue;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Application.Speakers;
using Quefy.Application.Vibes;

namespace Quefy.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.Section));
        services.Configure<AppOptions>(configuration.GetSection(AppOptions.Section));
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.Section));
        services.Configure<PlaybackOptions>(configuration.GetSection(PlaybackOptions.Section));

        services.AddSingleton(TimeProvider.System);
        services.AddHybridCache();

        // Process-wide state (one instance per API node).
        services.AddSingleton<PresenceTracker>();
        services.AddSingleton<SpeakerRegistry>();
        services.AddSingleton<RoomBroadcaster>();
        services.AddSingleton<PlaybackOrchestrator>();
        services.AddSingleton<AddThrottle>();
        services.AddSingleton<TrackProcessingQueue>();

        // Per-request use cases.
        services.AddScoped<RoomAccess>();
        services.AddScoped<ListenerCounter>();
        services.AddScoped<RoomReadModel>();
        services.AddScoped<AuthService>();
        services.AddScoped<MeService>();
        services.AddScoped<RoomService>();
        services.AddScoped<RecapService>();
        services.AddScoped<MemberService>();
        services.AddScoped<CatalogService>();
        services.AddScoped<TrackStore>();
        services.AddScoped<QueueService>();
        services.AddScoped<PlaybackService>();
        services.AddScoped<VibeService>();
        services.AddScoped<VibePipeline>();
        services.AddScoped<SpeakerService>();
        services.AddScoped<DjService>();

        services.AddHostedService<TrackProcessingWorker>();
        services.AddHostedService<PlaybackTicker>();
        services.AddHostedService<PresenceFlusher>();
        services.AddSingleton<RetentionWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<RetentionWorker>());

        return services;
    }
}
