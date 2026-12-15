using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Domain.Common;
using Quefy.Domain.Users;

namespace Quefy.Application.Auth;

/// <summary>
/// Anonymous device identity with rotating refresh tokens. Reusing an already-rotated refresh token
/// is treated as theft and revokes every token of that device login (the token family).
/// </summary>
public sealed class AuthService(
    IAppDbContext db,
    IAccessTokenIssuer tokens,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    ILogger<AuthService> log)
{
    public async Task<AuthResponse> RegisterDeviceAsync(DeviceAuthRequest request, string? userAgent, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = User.CreateAnonymous(Ids.New(), request.DisplayName, request.AvatarColor, request.Locale, now);
        db.Users.Add(user);
        var response = Issue(user, Ids.New(), userAgent, now, out _);
        await db.SaveChangesAsync(ct);
        return response;
    }

    public async Task<AuthResponse> RefreshAsync(string refreshToken, string? userAgent, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = Hash(refreshToken);
        var existing = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
            ?? throw new QuefyException(Errors.RefreshTokenInvalid);

        if (existing.WasRotated)
        {
            // Reuse detection: someone replayed an old token. Kill the whole family.
            var family = await db.RefreshTokens.Where(t => t.FamilyId == existing.FamilyId && t.RevokedAt == null).ToListAsync(ct);
            family.ForEach(t => t.Revoke(now));
            await db.SaveChangesAsync(ct);
            log.LogWarning("Refresh token reuse detected for user {UserId}; family {FamilyId} revoked", existing.UserId, existing.FamilyId);
            throw new QuefyException(Errors.RefreshTokenReused);
        }

        if (!existing.IsActive(now))
        {
            throw new QuefyException(Errors.RefreshTokenInvalid);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == existing.UserId, ct)
            ?? throw new QuefyException(Errors.RefreshTokenInvalid);

        user.Touch(now);
        var response = Issue(user, existing.FamilyId, userAgent, now, out var replacement);
        existing.RotateTo(replacement.Id, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Two refreshes raced with the same token: the loser must re-authenticate with the winner's token.
            throw new QuefyException(Errors.RefreshTokenInvalid);
        }

        return response;
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var family = await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null).ToListAsync(ct);
        family.ForEach(t => t.Revoke(now));
        await db.SaveChangesAsync(ct);
    }

    private AuthResponse Issue(User user, Guid familyId, string? userAgent, DateTimeOffset now, out RefreshToken refresh)
    {
        var plain = Base64Url(RandomNumberGenerator.GetBytes(32));
        refresh = RefreshToken.Issue(Ids.New(), user.Id, familyId, Hash(plain), now, TimeSpan.FromDays(options.Value.RefreshTokenDays), userAgent);
        db.RefreshTokens.Add(refresh);
        var (access, expires) = tokens.IssueUserToken(user, familyId);
        return new AuthResponse(access, expires, plain, refresh.ExpiresAt, user.ToDto());
    }

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public sealed class MeService(IAppDbContext db, TimeProvider clock)
{
    public async Task<UserDto> GetAsync(Guid userId, CancellationToken ct) =>
        (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new QuefyException(Errors.UserNotFound)).ToDto();

    public async Task<UserDto> UpdateAsync(Guid userId, UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new QuefyException(Errors.UserNotFound);
        user.UpdateProfile(request.DisplayName, request.AvatarColor, request.Locale);
        user.Touch(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return user.ToDto();
    }

    public async Task<IReadOnlyList<MyRoomDto>> RoomsAsync(Guid userId, CancellationToken ct) =>
        await db.RoomMembers.AsNoTracking()
            .Where(m => m.UserId == userId && !m.IsBanned)
            .OrderByDescending(m => m.LastActiveAt)
            .Take(20)
            .Join(db.Rooms, m => m.RoomId, r => r.Id, (m, r) => new MyRoomDto(
                r.Id,
                r.Code,
                r.Name,
                m.Role,
                r.Status == Domain.Rooms.RoomStatus.Active,
                r.Members.Count(x => x.LeftAt == null && !x.IsBanned),
                m.JoinedAt,
                m.LastActiveAt))
            .ToListAsync(ct);
}
