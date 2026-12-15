using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Quefy.Api.Infrastructure;
using Quefy.Application.Auth;
using Quefy.Application.Contracts;

namespace Quefy.Api.Controllers;

/// <summary>Anonymous device identity: no e-mail, no password.</summary>
[Route("api/v1/auth")]
[Tags("Identity")]
public sealed class AuthController(AuthService auth) : ApiController
{
    /// <summary>Create a device account and get tokens.</summary>
    /// <remarks>Call once per install; store the refresh token in secure storage.</remarks>
    [HttpPost("device")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> RegisterDevice(DeviceAuthRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await auth.RegisterDeviceAsync(request, UserAgent, ct));

    /// <summary>Rotate the refresh token and get a new access token.</summary>
    /// <remarks>Each refresh token works once. Replaying an old one revokes the whole session (401 refresh_token_reused).</remarks>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request, CancellationToken ct) =>
        await auth.RefreshAsync(request.RefreshToken, UserAgent, ct);

    /// <summary>Revoke this device's session.</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await auth.LogoutAsync(request.RefreshToken, ct);
        return NoContent();
    }
}

[Route("api/v1/me")]
[Tags("Identity")]
public sealed class MeController(MeService me) : ApiController
{
    /// <summary>The current user.</summary>
    [HttpGet]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserDto>> Get(CancellationToken ct) => await me.GetAsync(UserId, ct);

    /// <summary>Change name, avatar colour or language.</summary>
    [HttpPatch]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<UserDto>> Update(UpdateProfileRequest request, CancellationToken ct) => await me.UpdateAsync(UserId, request, ct);

    /// <summary>Parties I host or joined recently.</summary>
    [HttpGet("rooms")]
    [ProducesResponseType<IReadOnlyList<MyRoomDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<MyRoomDto>>> Rooms(CancellationToken ct) => Ok(await me.RoomsAsync(UserId, ct));
}
