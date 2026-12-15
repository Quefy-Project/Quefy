using Quefy.Domain.Common;

namespace Quefy.Domain.Users;

/// <summary>An anonymous device account. No e-mail, no password: a name and a colour are enough to party.</summary>
public sealed class User
{
    public const int MaxDisplayNameLength = 32;

    /// <summary>Avatar colours (iOS system hues) a user can pick from.</summary>
    public static readonly string[] AvatarPalette =
    [
        "#FF3B30", "#FF9500", "#FFCC00", "#34C759", "#00C7BE",
        "#30B0C7", "#007AFF", "#5856D6", "#AF52DE", "#FF2D55",
    ];

    private User()
    {
    }

    public Guid Id { get; private set; }

    public string DisplayName { get; private set; } = "";

    public string AvatarColor { get; private set; } = AvatarPalette[0];

    /// <summary>BCP-47 tag, e.g. "uk-UA"; used for AI-written reasons.</summary>
    public string? Locale { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>System users (the AI DJ) never authenticate.</summary>
    public bool IsSystem { get; private set; }

    public static User CreateAnonymous(Guid id, string displayName, string? avatarColor, string? locale, DateTimeOffset now) => new()
    {
        Id = id,
        DisplayName = NormalizeDisplayName(displayName),
        AvatarColor = NormalizeColor(avatarColor) ?? AvatarPalette[Random.Shared.Next(AvatarPalette.Length)],
        Locale = NormalizeLocale(locale),
        CreatedAt = now,
        LastSeenAt = now,
    };

    public static User CreateSystem(Guid id, string displayName, string avatarColor, DateTimeOffset now) => new()
    {
        Id = id,
        DisplayName = displayName,
        AvatarColor = avatarColor,
        CreatedAt = now,
        LastSeenAt = now,
        IsSystem = true,
    };

    public void UpdateProfile(string? displayName, string? avatarColor, string? locale)
    {
        if (displayName is not null)
        {
            DisplayName = NormalizeDisplayName(displayName);
        }

        if (avatarColor is not null)
        {
            AvatarColor = NormalizeColor(avatarColor)
                ?? throw new QuefyException(Errors.ValidationFailed, "Unknown avatar colour.").With("field", "avatarColor");
        }

        if (locale is not null)
        {
            Locale = NormalizeLocale(locale);
        }
    }

    public void Touch(DateTimeOffset now) => LastSeenAt = now;

    public static string NormalizeDisplayName(string name)
    {
        var trimmed = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (trimmed.Length is 0 or > MaxDisplayNameLength || trimmed.Any(char.IsControl))
        {
            throw new QuefyException(Errors.InvalidDisplayName).With("field", "displayName");
        }

        return trimmed;
    }

    private static string? NormalizeColor(string? color) =>
        color is null ? null : AvatarPalette.FirstOrDefault(c => c.Equals(color, StringComparison.OrdinalIgnoreCase));

    private static string? NormalizeLocale(string? locale) =>
        string.IsNullOrWhiteSpace(locale) || locale.Length > 16 ? null : locale.Trim();
}
