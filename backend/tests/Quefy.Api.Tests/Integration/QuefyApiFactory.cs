using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Quefy.Application.Abstractions;
using Quefy.Domain.Catalog;

namespace Quefy.Api.Tests.Integration;

/// <summary>
/// Postgres for the integration tests: <c>QUEFY_TEST_DB</c> (a server connection string), else the developer cluster
/// from <c>scripts/setup.ps1</c> (port 5433, password in <c>.data/pg-password.txt</c>). Without one they are skipped.
/// </summary>
internal static class TestDatabase
{
    public static readonly string? ServerConnectionString = Resolve();

    public static readonly bool Available = ServerConnectionString is not null && CanConnect(ServerConnectionString);

    private static string? Resolve()
    {
        if (Environment.GetEnvironmentVariable("QUEFY_TEST_DB") is { Length: > 0 } fromEnv)
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, ".data", "pg-password.txt");
            if (File.Exists(file))
            {
                return $"Host=localhost;Port=5433;Database=postgres;Username=quefy;Password={File.ReadAllText(file).Trim()}";
            }
        }

        return null;
    }

    private static bool CanConnect(string connectionString)
    {
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 3 }.ConnectionString);
            connection.Open();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>A test that needs Postgres; skipped (not failed) when none is reachable.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (!TestDatabase.Available)
        {
            Skip = "Needs Postgres: run scripts/db-start.ps1 or set QUEFY_TEST_DB.";
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<QuefyApiFactory>
{
    public const string Name = "api";
}

/// <summary>
/// The real API in-process (controllers, filters, EF Core, workers) on a throwaway database, with deterministic
/// fakes for the outside world: Deezer, OpenRouter, ReccoBeats and artwork colours.
/// </summary>
public sealed class QuefyApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string database = $"quefy_it_{Guid.NewGuid():N}"[..24];
    private readonly SemaphoreSlim usersLock = new(1, 1);
    private readonly Dictionary<string, ApiUser> users = [];
    private bool started;

    public FakeCatalog Catalog { get; } = new();

    public FakeLanguageModel Llm { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        started = true;
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Quefy", new NpgsqlConnectionStringBuilder(TestDatabase.ServerConnectionString) { Database = database }.ConnectionString);
        builder.UseSetting("Auth:SigningKey", "quefy-integration-tests-signing-key-0123456789");
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICatalogProvider>();
            services.AddSingleton<ICatalogProvider>(Catalog);
            services.RemoveAll<ILanguageModel>();
            services.AddSingleton<ILanguageModel>(Llm);
            services.RemoveAll<IAudioFeaturesProvider>();
            services.AddSingleton<IAudioFeaturesProvider, NoAudioFeatures>();
            services.RemoveAll<IArtworkColorExtractor>();
            services.AddSingleton<IArtworkColorExtractor, NoArtworkColor>();
        });
    }

    /// <summary>
    /// A registered device user, shared across tests: device registration is limited to 20 a minute per IP, and the
    /// in-process server has none. Tests stay independent by creating their own rooms.
    /// </summary>
    public async Task<ApiUser> UserAsync(string name, string locale = "en")
    {
        await usersLock.WaitAsync();
        try
        {
            if (users.TryGetValue(name, out var existing))
            {
                return existing;
            }

            var http = CreateClient();
            var response = await http.PostAsJsonAsync("/api/v1/auth/device", new { displayName = name, locale });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var token = body.GetProperty("accessToken").GetString()!;
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var user = new ApiUser(http, body.GetProperty("user").GetProperty("id").GetGuid(), name);
            users[name] = user;
            return user;
        }
        finally
        {
            usersLock.Release();
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (!started)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(TestDatabase.ServerConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    private sealed class NoAudioFeatures : IAudioFeaturesProvider
    {
        public Task<(AudioFeatures? Features, string? SpotifyId)> GetByIsrcAsync(string isrc, CancellationToken ct) => Task.FromResult<(AudioFeatures?, string?)>((null, null));
    }

    private sealed class NoArtworkColor : IArtworkColorExtractor
    {
        public Task<string?> ExtractAsync(string imageUrl, CancellationToken ct) => Task.FromResult<string?>(null);
    }
}

/// <summary>An authenticated client for one device user; JSON in, (status, JSON) out.</summary>
public sealed class ApiUser(HttpClient http, Guid id, string name)
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;

    public async Task<(int Status, JsonElement Body)> SendAsync(HttpMethod method, string path, object? body = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    public async Task<JsonElement> GetAsync(string path) => Ok(await SendAsync(HttpMethod.Get, path), 200, path);

    public async Task<JsonElement> PostAsync(string path, object? body = null, int expected = 200) => Ok(await SendAsync(HttpMethod.Post, path, body), expected, path);

    /// <summary>A party with test-friendly rules (no add cooldown, no autofill, no vibe checks) unless overridden.</summary>
    public async Task<(Guid Id, string Code)> CreateRoomAsync(string name = "Test party", bool allowExplicit = true, bool autoFill = false)
    {
        var room = await PostAsync("/rooms", new
        {
            name,
            settings = new
            {
                maxPendingPerGuest = 20,
                addCooldownSeconds = 0,
                skipRatio = 0.5,
                allowExplicit,
                maxTrackMinutes = 10,
                recentRepeatMinutes = 60,
                vibePolicy = "off",
                autoFill,
                guestsCanAdd = true,
                maxMembers = 150,
                aiBudget = 400,
            },
        }, 201);
        return (room.GetProperty("id").GetGuid(), room.GetProperty("code").GetString()!);
    }

    public Task JoinAsync(string code) => PostAsync($"/rooms/by-code/{code}/join");

    /// <summary>Adds a catalog track; returns the new queue item id.</summary>
    public async Task<Guid> AddAsync(Guid roomId, FakeCatalog.Song song) =>
        (await PostAsync($"/rooms/{roomId}/queue", new { trackRef = song.Ref }, 201)).GetProperty("id").GetGuid();

    private static JsonElement Ok((int Status, JsonElement Body) result, int expected, string path)
    {
        Assert.True(result.Status == expected, $"{path} → {result.Status}, expected {expected}: {result.Body}");
        return result.Body;
    }
}
