using System.Security.Cryptography;
using System.Text;

namespace Quefy.Domain.Speakers;

public enum SpeakerKind
{
    /// <summary>Spotify desktop app driven by the Quefy Bridge Spicetify extension. Full tracks.</summary>
    SpotifyBridge = 0,

    /// <summary>A phone or browser playing 30-second previews.</summary>
    Preview = 1,
}

/// <summary>A device that plays a room's music. One room has at most one active speaker.</summary>
public sealed class Speaker
{
    public const int MaxNameLength = 48;

    private Speaker()
    {
    }

    public Guid Id { get; private set; }

    public Guid RoomId { get; private set; }

    public SpeakerKind Kind { get; private set; }

    public string Name { get; private set; } = "";

    public Guid PairedByUserId { get; private set; }

    public DateTimeOffset PairedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    /// <summary>True for speakers that accept a queued next track (gapless handover).</summary>
    public bool SupportsQueueing => Kind == SpeakerKind.SpotifyBridge;

    public static Speaker Pair(Guid id, Guid roomId, SpeakerKind kind, string? name, Guid pairedBy, DateTimeOffset now) => new()
    {
        Id = id,
        RoomId = roomId,
        Kind = kind,
        Name = string.IsNullOrWhiteSpace(name)
            ? (kind == SpeakerKind.SpotifyBridge ? "Spotify" : "Preview")
            : name.Trim() is var n && n.Length > MaxNameLength ? n[..MaxNameLength] : name.Trim(),
        PairedByUserId = pairedBy,
        PairedAt = now,
        LastSeenAt = now,
    };

    public void Touch(DateTimeOffset now) => LastSeenAt = now;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

/// <summary>A short-lived, single-use code that links a speaker device to a room (like pairing a TV).</summary>
public sealed class PairingCode
{
    public const int Length = 6;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private PairingCode()
    {
    }

    public Guid Id { get; private set; }

    public Guid RoomId { get; private set; }

    /// <summary>SHA-256 of the normalized code; the plain code is shown once to the host.</summary>
    public string CodeHash { get; private set; } = "";

    public SpeakerKind Kind { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public bool IsUsable(DateTimeOffset now) => ConsumedAt is null && ExpiresAt > now;

    public static (PairingCode Entity, string PlainCode) Create(Guid id, Guid roomId, SpeakerKind kind, Guid createdBy, DateTimeOffset now)
    {
        var plain = RandomNumberGenerator.GetString(Rooms.RoomCode.Alphabet, Length);
        var entity = new PairingCode
        {
            Id = id,
            RoomId = roomId,
            Kind = kind,
            CodeHash = Hash(plain),
            CreatedByUserId = createdBy,
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        };
        return (entity, plain);
    }

    public void Consume(DateTimeOffset now) => ConsumedAt = now;

    public static string Hash(string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Rooms.RoomCode.Normalize(code))));
}
