namespace Quefy.Domain.Users;

/// <summary>
/// One link in a rotating refresh-token chain. Only a SHA-256 hash is stored. Presenting a token that
/// was already rotated means it leaked, so the whole <see cref="FamilyId"/> is revoked.
/// </summary>
public sealed class RefreshToken
{
    private RefreshToken()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = "";

    /// <summary>All tokens issued from one device login share a family.</summary>
    public Guid FamilyId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? ReplacedById { get; private set; }

    public string? UserAgent { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public bool WasRotated => ReplacedById is not null;

    public static RefreshToken Issue(Guid id, Guid userId, Guid familyId, string tokenHash, DateTimeOffset now, TimeSpan lifetime, string? userAgent) => new()
    {
        Id = id,
        UserId = userId,
        FamilyId = familyId,
        TokenHash = tokenHash,
        CreatedAt = now,
        ExpiresAt = now + lifetime,
        UserAgent = userAgent is { Length: > 256 } ? userAgent[..256] : userAgent,
    };

    public void RotateTo(Guid replacementId, DateTimeOffset now)
    {
        ReplacedById = replacementId;
        RevokedAt = now;
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
