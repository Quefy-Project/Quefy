using Quefy.Domain.Common;

namespace Quefy.Domain.Rooms;

public enum RoomStatus
{
    Active = 0,
    Ended = 1,
}

/// <summary>
/// A party. The aggregate root for members, queue, votes, vibe and speakers. Every mutating command
/// takes the room lock (an atomic bump of <see cref="Version"/>), which serializes changes per room
/// across all API instances and gives realtime events a monotonic order.
/// </summary>
public sealed class Room
{
    public const int MaxNameLength = 48;

    private Room()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>6-character join code; unique among active rooms.</summary>
    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    /// <summary>The creator. Owner rights (end party, promote co-hosts) can't be transferred.</summary>
    public Guid HostUserId { get; private set; }

    public RoomStatus Status { get; private set; }

    public RoomSettings Settings { get; private set; } = RoomSettings.Default;

    /// <summary>Incremented on every settings change; clients send it back for optimistic concurrency.</summary>
    public int SettingsRevision { get; private set; }

    public Guid? ActiveVibeId { get; private set; }

    /// <summary>Monotonic room state version. Bumped atomically in SQL by the room lock.</summary>
    public long Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastActivityAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>When the AI DJ last added tracks; throttles autofill.</summary>
    public DateTimeOffset? LastAutofillAt { get; private set; }

    /// <summary>LLM calls consumed in this room; bounded by <see cref="RoomSettings.AiBudget"/>.</summary>
    public int AiCallsUsed { get; private set; }

    public List<RoomMember> Members { get; private set; } = [];

    public bool IsActive => Status == RoomStatus.Active;

    public static Room Create(Guid id, string code, string name, Guid hostUserId, RoomSettings settings, DateTimeOffset now)
    {
        settings.Validate();
        var room = new Room
        {
            Id = id,
            Code = code,
            Name = NormalizeName(name),
            HostUserId = hostUserId,
            Status = RoomStatus.Active,
            Settings = settings,
            CreatedAt = now,
            LastActivityAt = now,
        };
        room.Members.Add(RoomMember.Create(id, hostUserId, RoomRole.Host, now));
        return room;
    }

    public static string NormalizeName(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxNameLength || trimmed.Any(char.IsControl))
        {
            throw new QuefyException(Errors.InvalidSetting, $"The party name must be 1-{MaxNameLength} characters.")
                .With("field", "name");
        }

        return trimmed;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new QuefyException(Errors.RoomNotActive);
        }
    }

    public void Rename(string name)
    {
        EnsureActive();
        Name = NormalizeName(name);
        SettingsRevision++;
    }

    public void UpdateSettings(RoomSettings settings, int expectedRevision)
    {
        EnsureActive();
        if (expectedRevision != SettingsRevision)
        {
            throw new QuefyException(Errors.ConcurrencyConflict, "Room settings were changed by someone else.")
                .With("currentRevision", SettingsRevision);
        }

        settings.Validate();
        Settings = settings;
        SettingsRevision++;
    }

    public void SetVibe(Guid? vibeId)
    {
        EnsureActive();
        ActiveVibeId = vibeId;
    }

    public void End(DateTimeOffset now)
    {
        EnsureActive();
        Status = RoomStatus.Ended;
        EndedAt = now;
    }

    public void MarkAutofill(DateTimeOffset now) => LastAutofillAt = now;
}
