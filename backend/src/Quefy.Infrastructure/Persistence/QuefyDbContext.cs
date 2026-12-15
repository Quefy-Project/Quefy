using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Domain.Catalog;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;
using Quefy.Domain.Speakers;
using Quefy.Domain.Users;
using Quefy.Domain.Vibes;

namespace Quefy.Infrastructure.Persistence;

public sealed class QuefyDbContext(DbContextOptions<QuefyDbContext> options) : DbContext(options), IAppDbContext
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<RoomMember> RoomMembers => Set<RoomMember>();

    public DbSet<Track> Tracks => Set<Track>();

    public DbSet<QueueItem> QueueItems => Set<QueueItem>();

    public DbSet<Vote> Votes => Set<Vote>();

    public DbSet<SkipVote> SkipVotes => Set<SkipVote>();

    public DbSet<Vibe> Vibes => Set<Vibe>();

    public DbSet<VibeEvaluation> VibeEvaluations => Set<VibeEvaluation>();

    public DbSet<Speaker> Speakers => Set<Speaker>();

    public DbSet<PairingCode> PairingCodes => Set<PairingCode>();

    public DbSet<RoomEvent> RoomEvents => Set<RoomEvent>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    Task<int> IAppDbContext.SaveChangesAsync(CancellationToken ct) => SaveChangesAsync(ct);

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default) => Database.BeginTransactionAsync(ct);

    public async Task<long> LockRoomAsync(Guid roomId, CancellationToken ct = default)
    {
        var versions = await Database
            .SqlQuery<long>($"""UPDATE rooms SET version = version + 1 WHERE id = {roomId} RETURNING version AS "Value" """)
            .ToListAsync(ct);
        return versions.Count == 0 ? throw new QuefyException(Errors.RoomNotFound) : versions[0];
    }

    public async Task<bool> TryConsumeAiCallAsync(Guid roomId, CancellationToken ct = default) =>
        await Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE rooms SET ai_calls_used = ai_calls_used + 1
             WHERE id = {roomId} AND ai_calls_used < COALESCE((settings ->> 'aiBudget')::int, 400)
             """,
            ct) == 1;

    public bool IsUniqueViolation(Exception exception) =>
        exception is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
        || exception is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.DisplayName).HasMaxLength(User.MaxDisplayNameLength);
            e.Property(x => x.AvatarColor).HasMaxLength(7);
            e.Property(x => x.Locale).HasMaxLength(16);
            e.HasIndex(x => x.LastSeenAt);
            e.HasData(new
            {
                Id = Ids.DjUserId,
                DisplayName = "Quefy DJ",
                AvatarColor = "#5856D6",
                CreatedAt = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
                LastSeenAt = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
                IsSystem = true,
            });
        });

        b.Entity<RefreshToken>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.Property(x => x.UserAgent).HasMaxLength(256);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property<uint>("xmin").HasColumnName("xmin").HasColumnType("xid").IsRowVersion(); // concurrent refreshes with one token: one wins
        });

        b.Entity<Room>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(RoomCode.Length);
            e.Property(x => x.Name).HasMaxLength(Room.MaxNameLength);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Settings).HasColumnType("jsonb").HasConversion(JsonConverter<RoomSettings>(), JsonComparer<RoomSettings>());
            e.HasIndex(x => x.Code, "ux_rooms_active_code").IsUnique().HasFilter("status = 'Active'").HasDatabaseName("ux_rooms_active_code");
            e.HasIndex(x => new { x.Status, x.LastActivityAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.HostUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.RoomId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RoomMember>(e =>
        {
            e.HasKey(x => new { x.RoomId, x.UserId });
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.LastActiveAt });
        });

        b.Entity<Track>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Provider).HasMaxLength(16);
            e.Property(x => x.ProviderTrackId).HasMaxLength(32);
            e.Property(x => x.ProviderArtistId).HasMaxLength(32);
            e.Property(x => x.Isrc).HasMaxLength(16);
            e.Property(x => x.SpotifyId).HasMaxLength(32);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.Artist).HasMaxLength(300);
            e.Property(x => x.Album).HasMaxLength(300);
            e.Property(x => x.ArtworkUrl).HasMaxLength(512);
            e.Property(x => x.ArtworkSmallUrl).HasMaxLength(512);
            e.Property(x => x.ArtworkColor).HasMaxLength(7);
            e.Property(x => x.Features).HasColumnType("jsonb").HasConversion(JsonConverter<AudioFeatures?>(), JsonComparer<AudioFeatures?>());
            e.HasIndex(x => new { x.Provider, x.ProviderTrackId }).IsUnique();
            e.HasIndex(x => x.Isrc);
            e.Ignore(x => x.SpotifyUri);
            e.Ignore(x => x.Ref);
        });

        b.Entity<QueueItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.EndReason).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.VibeVerdict).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.VibeReason).HasMaxLength(140);
            e.Property(x => x.VibeProfileHash).HasMaxLength(32);
            e.Property(x => x.AiNote).HasMaxLength(200);
            e.Property(x => x.RowVersion).HasColumnName("xmin").HasColumnType("xid").IsRowVersion(); // optimistic concurrency
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AddedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Votes).WithOne().HasForeignKey(v => v.QueueItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.SkipVotes).WithOne().HasForeignKey(v => v.QueueItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.RoomId, x.Status });
            e.HasIndex(x => new { x.RoomId, x.AddedByUserId });
            e.HasIndex(x => x.TrackId);
            // Database-enforced invariants (concurrency guards):
            e.HasIndex(x => x.RoomId, "ux_queue_one_playing").IsUnique().HasFilter("status = 'Playing'").HasDatabaseName("ux_queue_one_playing");
            e.HasIndex(x => x.RoomId, "ux_queue_one_next").IsUnique().HasFilter("status = 'Next'").HasDatabaseName("ux_queue_one_next");
            e.HasIndex(x => new { x.RoomId, x.TrackId }, "ux_queue_unique_waiting_track").IsUnique()
                .HasFilter("status IN ('Pending', 'Next', 'AwaitingApproval')").HasDatabaseName("ux_queue_unique_waiting_track");
        });

        b.Entity<Vote>(e =>
        {
            e.HasKey(x => new { x.QueueItemId, x.UserId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SkipVote>(e =>
        {
            e.HasKey(x => new { x.QueueItemId, x.UserId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Vibe>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PresetKey).HasMaxLength(32);
            e.Property(x => x.Prompt).HasMaxLength(Vibe.MaxPromptLength);
            e.Property(x => x.ProfileHash).HasMaxLength(32);
            e.Property(x => x.CompiledBy).HasMaxLength(16);
            e.Property(x => x.Profile).HasColumnType("jsonb").HasConversion(JsonConverter<VibeProfile>(), JsonComparer<VibeProfile>());
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.RoomId);
        });

        b.Entity<VibeEvaluation>(e =>
        {
            e.HasKey(x => new { x.TrackId, x.ProfileHash });
            e.Property(x => x.ProfileHash).HasMaxLength(40);
            e.Property(x => x.Verdict).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Reason).HasMaxLength(140);
            e.Property(x => x.Source).HasMaxLength(16);
            e.HasOne<Track>().WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.CreatedAt);
        });

        b.Entity<Speaker>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Name).HasMaxLength(Speaker.MaxNameLength);
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.RoomId, x.RevokedAt });
        });

        b.Entity<PairingCode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CodeHash).HasMaxLength(64);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.CodeHash);
        });

        b.Entity<RoomEvent>(e =>
        {
            // No FK: analytics outlive purged rooms (90 vs 30 days).
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasMaxLength(32);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.RoomId, x.CreatedAt });
            e.HasIndex(x => new { x.Type, x.CreatedAt });
        });

        b.Entity<IdempotencyRecord>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Key });
            e.Property(x => x.Key).HasMaxLength(64);
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.HasIndex(x => x.ExpiresAt);
        });
    }

    private static ValueConverter<T, string> JsonConverter<T>() => new(
        v => JsonSerializer.Serialize(v, Json),
        s => JsonSerializer.Deserialize<T>(s, Json)!);

    private static ValueComparer<T> JsonComparer<T>() => new(
        (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
        v => JsonSerializer.Serialize(v, Json).GetHashCode(),
        v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, Json), Json)!);
}
