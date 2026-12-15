using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Domain.Common;
using Quefy.Domain.Speakers;
using Quefy.Domain.Users;

namespace Quefy.Api.Infrastructure;

public static class QuefyClaims
{
    public const string Subject = "sub";
    public const string Type = "typ";
    public const string Session = "sid";
    public const string RoomId = "room_id";
    public const string Kind = "kind";

    public const string UserType = "user";
    public const string SpeakerType = "speaker";

    public const string SpeakerPolicy = "Speaker";
}

/// <summary>HMAC-SHA256 JWTs for users (30 min) and speakers (24 h, room-bound).</summary>
public sealed class JwtTokenIssuer(IOptions<AuthOptions> options, TimeProvider clock) : IAccessTokenIssuer
{
    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, DateTimeOffset ExpiresAt) IssueUserToken(User user, Guid sessionId) =>
        Issue(TimeSpan.FromMinutes(options.Value.AccessTokenMinutes), new Dictionary<string, object>
        {
            [QuefyClaims.Subject] = user.Id.ToString(),
            [QuefyClaims.Type] = QuefyClaims.UserType,
            [QuefyClaims.Session] = sessionId.ToString(),
            ["name"] = user.DisplayName,
        });

    public (string Token, DateTimeOffset ExpiresAt) IssueSpeakerToken(Speaker speaker) =>
        Issue(TimeSpan.FromHours(options.Value.SpeakerTokenHours), new Dictionary<string, object>
        {
            [QuefyClaims.Subject] = speaker.Id.ToString(),
            [QuefyClaims.Type] = QuefyClaims.SpeakerType,
            [QuefyClaims.RoomId] = speaker.RoomId.ToString(),
            [QuefyClaims.Kind] = speaker.Kind.ToString(),
        });

    private (string, DateTimeOffset) Issue(TimeSpan lifetime, Dictionary<string, object> claims)
    {
        var now = clock.GetUtcNow();
        var expires = now + lifetime;
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Value.Issuer,
            Audience = options.Value.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(SigningKey(options.Value), SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }

    public static SymmetricSecurityKey SigningKey(AuthOptions options)
    {
        var bytes = Encoding.UTF8.GetBytes(options.SigningKey);
        if (bytes.Length < 32)
        {
            throw new InvalidOperationException("Auth:SigningKey must be at least 32 bytes. Run scripts/setup.ps1 or set it with dotnet user-secrets.");
        }

        return new SymmetricSecurityKey(bytes);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid UserId(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(QuefyClaims.Type) == QuefyClaims.UserType && Guid.TryParse(principal.FindFirstValue(QuefyClaims.Subject), out var id)
            ? id
            : throw new QuefyException(Errors.Unauthorized);
}

/// <summary>SignalR addresses users by the JWT "sub" claim (inbound claim mapping is off).</summary>
public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User?.FindFirstValue(QuefyClaims.Type) == QuefyClaims.UserType ? connection.User.FindFirstValue(QuefyClaims.Subject) : null;
}
