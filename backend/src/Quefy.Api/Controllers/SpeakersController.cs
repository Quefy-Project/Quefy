using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Quefy.Api.Infrastructure;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Speakers;
using Quefy.Domain.Common;

namespace Quefy.Api.Controllers;

/// <summary>Speakers: Spotify desktop via the Quefy Bridge, or a preview player.</summary>
[Tags("Speakers")]
public sealed class SpeakersController(SpeakerService speakers, PairingGuard guard) : ApiController
{
    /// <summary>Create a 6-character pairing code for a speaker device (host / co-host). Valid 5 minutes.</summary>
    [HttpPost("api/v1/rooms/{roomId:guid}/speakers/pairing-code")]
    [ProducesResponseType<PairingCodeDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<PairingCodeDto>> CreatePairingCode(Guid roomId, CreatePairingCodeRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await speakers.CreatePairingCodeAsync(roomId, UserId, request.Kind!.Value, ct));

    /// <summary>
    /// Exchange a pairing code for a speaker token (called by the speaker device). After 10 wrong codes from one
    /// address it answers 429 for up to 15 minutes.
    /// </summary>
    [HttpPost("api/v1/speakers/pair")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Pair)]
    [ProducesResponseType<PairSpeakerResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<PairSpeakerResponse>> Pair(PairSpeakerRequest request, CancellationToken ct)
    {
        var client = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (guard.LockedFor(client) is { } wait)
        {
            QuefyTelemetry.RateLimitRejections.Add(1, new KeyValuePair<string, object?>("policy", "pair_lockout"));
            throw new QuefyException(Errors.RateLimited)
                .With("retryAfterSeconds", (int)Math.Ceiling(wait.TotalSeconds))
                .With("policy", "pair_lockout");
        }

        try
        {
            var paired = await speakers.PairAsync(request, ct);
            guard.Succeeded(client);
            return paired;
        }
        catch (QuefyException ex) when (ex.Error == Errors.PairingCodeInvalid)
        {
            guard.Failed(client);
            QuefyTelemetry.PairingFailures.Add(1);
            throw;
        }
    }

    /// <summary>Use the calling phone/browser as the speaker (30-second previews).</summary>
    [HttpPost("api/v1/rooms/{roomId:guid}/speakers/this-device")]
    [ProducesResponseType<PairSpeakerResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<PairSpeakerResponse>> ThisDevice(Guid roomId, [FromQuery] string? name, CancellationToken ct) =>
        await speakers.UseThisDeviceAsync(roomId, UserId, name, ct);

    /// <summary>Paired speakers and whether they are online.</summary>
    [HttpGet("api/v1/rooms/{roomId:guid}/speakers")]
    [ProducesResponseType<IReadOnlyList<SpeakerDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<SpeakerDto>>> List(Guid roomId, CancellationToken ct) => Ok(await speakers.ListAsync(roomId, UserId, ct));

    /// <summary>Unpair a speaker (host / co-host).</summary>
    [HttpDelete("api/v1/rooms/{roomId:guid}/speakers/{speakerId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Revoke(Guid roomId, Guid speakerId, CancellationToken ct)
    {
        await speakers.RevokeAsync(roomId, UserId, speakerId, ct);
        return NoContent();
    }
}

/// <summary>Public service metadata for clients (feature flags).</summary>
[Route("api/v1/meta")]
[Tags("Meta")]
public sealed class MetaController(Application.Abstractions.ILanguageModel llm, Application.Common.IPublicUrls urls) : ApiController
{
    public sealed record MetaDto(string Name, string Version, bool AiEnabled, string PublicBaseUrl, DateTimeOffset ServerTime);

    /// <summary>Server version, public URL and whether AI features are enabled.</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType<MetaDto>(StatusCodes.Status200OK)]
    public ActionResult<MetaDto> Get() =>
        new MetaDto("Quefy", typeof(MetaController).Assembly.GetName().Version?.ToString(3) ?? "1.0.0", llm.IsConfigured, urls.BaseUrl, DateTimeOffset.UtcNow);
}
