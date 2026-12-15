namespace Quefy.Domain.Vibes;

/// <summary>A vibe the host set for a room. Kept as history so the recap can show how the night evolved.</summary>
public sealed class Vibe
{
    public const int MaxPromptLength = 280;

    private Vibe()
    {
    }

    public Guid Id { get; private set; }

    public Guid RoomId { get; private set; }

    public string? PresetKey { get; private set; }

    public string? Prompt { get; private set; }

    public VibeProfile Profile { get; private set; } = new();

    public string ProfileHash { get; private set; } = "";

    /// <summary>"preset", "llm" or "heuristic".</summary>
    public string CompiledBy { get; private set; } = "preset";

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Vibe Create(Guid id, Guid roomId, string? presetKey, string? prompt, VibeProfile profile, string compiledBy, Guid createdBy, DateTimeOffset now)
    {
        var clean = profile.Sanitized();
        return new Vibe
        {
            Id = id,
            RoomId = roomId,
            PresetKey = presetKey,
            Prompt = prompt is { Length: > MaxPromptLength } ? prompt[..MaxPromptLength] : prompt,
            Profile = clean,
            ProfileHash = clean.ComputeHash(),
            CompiledBy = compiledBy,
            CreatedByUserId = createdBy,
            CreatedAt = now,
        };
    }
}

/// <summary>Cached judgement of one track against one vibe profile.</summary>
public sealed class VibeEvaluation
{
    private VibeEvaluation()
    {
    }

    public Guid TrackId { get; private set; }

    public string ProfileHash { get; private set; } = "";

    public int Score { get; private set; }

    public Queue.VibeVerdict Verdict { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>"features", "llm" or "blend".</summary>
    public string Source { get; private set; } = "";

    public DateTimeOffset CreatedAt { get; private set; }

    public static VibeEvaluation Create(Guid trackId, string profileHash, int score, Queue.VibeVerdict verdict, string? reason, string source, DateTimeOffset now) => new()
    {
        TrackId = trackId,
        ProfileHash = profileHash,
        Score = Math.Clamp(score, 0, 100),
        Verdict = verdict,
        Reason = reason is { Length: > 140 } ? reason[..140] : reason,
        Source = source,
        CreatedAt = now,
    };

    /// <summary>Replaces a features-only verdict once the LLM judge is available.</summary>
    public void Refresh(int score, Queue.VibeVerdict verdict, string? reason, string source, DateTimeOffset now)
    {
        Score = Math.Clamp(score, 0, 100);
        Verdict = verdict;
        Reason = reason is { Length: > 140 } ? reason[..140] : reason;
        Source = source;
        CreatedAt = now;
    }
}
