namespace Quefy.Domain.Vibes;

/// <summary>Built-in vibes that need no LLM. Keys are stable; names are localized on the client.</summary>
public static class VibePresets
{
    public static readonly IReadOnlyDictionary<string, VibeProfile> All = new Dictionary<string, VibeProfile>
    {
        ["party"] = new()
        {
            Name = "Party",
            Summary = "High-energy, danceable crowd-pleasers people sing along to.",
            Energy = new(0.65, 1), Danceability = new(0.6, 1), Valence = new(0.4, 1), Tempo = new(100, 140),
            IncludeGenres = ["pop", "dance", "hip-hop", "house", "electro", "r&b", "reggaeton"],
            ExcludeGenres = ["ambient", "classical", "sleep"],
        },
        ["chill"] = new()
        {
            Name = "Chill",
            Summary = "Relaxed, warm and mellow — lo-fi, soul, soft indie and downtempo.",
            Energy = new(0, 0.55), Valence = new(0.25, 0.85), Tempo = new(60, 112),
            IncludeGenres = ["lo-fi", "soul", "indie", "downtempo", "jazz", "acoustic", "r&b"],
            ExcludeGenres = ["metal", "hardcore", "drum and bass", "hardstyle"],
        },
        ["focus"] = new()
        {
            Name = "Focus",
            Summary = "Steady, low-distraction music with few or no vocals for working.",
            Energy = new(0.1, 0.55), Acousticness = new(0.2, 1), Tempo = new(60, 120),
            IncludeGenres = ["ambient", "lo-fi", "classical", "electronic", "post-rock", "instrumental"],
            ExcludeGenres = ["metal", "rap", "hardcore"],
            Keywords = ["instrumental", "minimal vocals"],
        },
        ["workout"] = new()
        {
            Name = "Workout",
            Summary = "Driving, intense tracks with a strong beat that keep the pace up.",
            Energy = new(0.75, 1), Tempo = new(118, 180), Danceability = new(0.5, 1),
            IncludeGenres = ["edm", "hip-hop", "rock", "drum and bass", "trap", "metal"],
            ExcludeGenres = ["ambient", "acoustic", "classical", "sleep"],
        },
        ["drive"] = new()
        {
            Name = "Drive",
            Summary = "Open-road anthems — upbeat rock, synthwave and feel-good pop.",
            Energy = new(0.55, 0.95), Valence = new(0.4, 1), Tempo = new(95, 150),
            IncludeGenres = ["rock", "synthwave", "pop", "indie", "alternative"],
            ExcludeGenres = ["sleep", "ambient"],
        },
        ["dinner"] = new()
        {
            Name = "Dinner",
            Summary = "Elegant background music for conversation: jazz, bossa nova, soft soul.",
            Energy = new(0, 0.5), Acousticness = new(0.3, 1), Tempo = new(60, 115),
            IncludeGenres = ["jazz", "bossa nova", "soul", "acoustic", "chanson", "classical"],
            ExcludeGenres = ["metal", "trap", "hardstyle", "drill"],
        },
        ["throwback"] = new()
        {
            Name = "Throwback",
            Summary = "Classic hits from the 70s to the 2000s everyone knows.",
            Energy = new(0.45, 1), Valence = new(0.4, 1), YearTo = 2009,
            IncludeGenres = ["disco", "classic rock", "pop", "funk", "80s", "90s", "2000s"],
        },
        ["indie"] = new()
        {
            Name = "Indie Night",
            Summary = "Guitar-driven indie and alternative, from catchy to moody.",
            Energy = new(0.35, 0.9), Tempo = new(85, 160),
            IncludeGenres = ["indie", "alternative", "indie rock", "post-punk", "shoegaze", "britpop"],
            ExcludeGenres = ["edm", "reggaeton", "trap"],
        },
    };

    public static bool TryGet(string key, out VibeProfile profile) =>
        All.TryGetValue((key ?? "").ToLowerInvariant(), out profile!);
}
