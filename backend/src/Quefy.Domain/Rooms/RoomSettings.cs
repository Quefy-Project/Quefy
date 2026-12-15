using Quefy.Domain.Common;

namespace Quefy.Domain.Rooms;

/// <summary>How strictly the room's vibe is enforced.</summary>
public enum VibePolicy
{
    /// <summary>No vibe checks.</summary>
    Off = 0,

    /// <summary>Off-vibe tracks get a badge and a small ranking penalty.</summary>
    Warn = 1,

    /// <summary>Off-vibe tracks wait for host approval.</summary>
    Approve = 2,
}

/// <summary>Per-room rules. Stored as jsonb; validated on every change.</summary>
public sealed record RoomSettings
{
    public static readonly RoomSettings Default = new();

    /// <summary>Max tracks a guest may have waiting at once (hosts are exempt).</summary>
    public int MaxPendingPerGuest { get; init; } = 3;

    /// <summary>Seconds to refill one add token; a guest can burst two adds.</summary>
    public int AddCooldownSeconds { get; init; } = 20;

    /// <summary>Fraction of active listeners whose skip votes skip the track (strict majority at 0.5).</summary>
    public double SkipRatio { get; init; } = 0.5;

    public bool AllowExplicit { get; init; } = true;

    public int MaxTrackMinutes { get; init; } = 10;

    /// <summary>A track can't be re-added within this many minutes of being played.</summary>
    public int RecentRepeatMinutes { get; init; } = 60;

    public VibePolicy VibePolicy { get; init; } = VibePolicy.Warn;

    /// <summary>Let the AI DJ fill the queue when it runs dry.</summary>
    public bool AutoFill { get; init; } = true;

    /// <summary>When false only hosts can add tracks.</summary>
    public bool GuestsCanAdd { get; init; } = true;

    public int MaxMembers { get; init; } = 150;

    /// <summary>Maximum LLM calls for the lifetime of the room.</summary>
    public int AiBudget { get; init; } = 400;

    public void Validate()
    {
        Require(MaxPendingPerGuest is >= 1 and <= 20, nameof(MaxPendingPerGuest), "1-20");
        Require(AddCooldownSeconds is >= 0 and <= 600, nameof(AddCooldownSeconds), "0-600");
        Require(SkipRatio is >= 0.3 and <= 0.9, nameof(SkipRatio), "0.3-0.9");
        Require(MaxTrackMinutes is >= 3 and <= 30, nameof(MaxTrackMinutes), "3-30");
        Require(RecentRepeatMinutes is >= 0 and <= 720, nameof(RecentRepeatMinutes), "0-720");
        Require(MaxMembers is >= 2 and <= 500, nameof(MaxMembers), "2-500");
        Require(AiBudget is >= 0 and <= 5000, nameof(AiBudget), "0-5000");
        Require(Enum.IsDefined(VibePolicy), nameof(VibePolicy), "off, warn or approve");
    }

    private static void Require(bool condition, string field, string range)
    {
        if (!condition)
        {
            throw new QuefyException(Errors.InvalidSetting, $"{field} must be {range}.")
                .With("field", char.ToLowerInvariant(field[0]) + field[1..]);
        }
    }
}
