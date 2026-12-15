using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Quefy.Api.Infrastructure;
using Quefy.Application.Contracts;
using Quefy.Application.Dj;
using Quefy.Application.Rooms;
using Quefy.Application.Vibes;

namespace Quefy.Api.Controllers;

/// <summary>Vibe Match and the AI DJ.</summary>
[Tags("Vibe & AI")]
public sealed class VibesController(VibeService vibes, DjService dj, RoomReadModel read, RoomAccess access) : ApiController
{
    /// <summary>Built-in vibe presets.</summary>
    [HttpGet("api/v1/vibes/presets")]
    [ProducesResponseType<IReadOnlyList<VibePresetDto>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<VibePresetDto>> Presets() => Ok(vibes.Presets());

    /// <summary>The room's current vibe and policy.</summary>
    [HttpGet("api/v1/rooms/{roomId:guid}/vibe")]
    [ProducesResponseType<VibeStateDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<VibeStateDto>> Get(Guid roomId, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, UserId, ct);
        return await read.GetVibeStateAsync(roomId, ct);
    }

    /// <summary>Set the vibe from a preset or a description (host / co-host). Both null clears it.</summary>
    /// <remarks>Free text is compiled into a measurable profile by the LLM (keyword fallback without AI). All waiting tracks are re-judged.</remarks>
    [HttpPut("api/v1/rooms/{roomId:guid}/vibe")]
    [EnableRateLimiting(RateLimits.Ai)]
    [ProducesResponseType<VibeStateDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<VibeStateDto>> Set(Guid roomId, SetVibeRequest request, CancellationToken ct) =>
        await vibes.SetAsync(roomId, UserId, request, ct);

    /// <summary>Check how well a track fits the vibe before adding it.</summary>
    [HttpPost("api/v1/rooms/{roomId:guid}/vibe/check")]
    [EnableRateLimiting(RateLimits.Ai)]
    [ProducesResponseType<VibeMatchDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<VibeMatchDto>> Check(Guid roomId, VibeCheckRequest request, CancellationToken ct) =>
        await vibes.CheckAsync(roomId, UserId, request.TrackRef, ct);

    /// <summary>Ask the AI DJ for suggestions (optionally with a request like "something like Daft Punk but chill").</summary>
    [HttpPost("api/v1/rooms/{roomId:guid}/dj/suggest")]
    [EnableRateLimiting(RateLimits.Ai)]
    [ProducesResponseType<DjSuggestResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<DjSuggestResponse>> Suggest(Guid roomId, DjSuggestRequest request, CancellationToken ct) =>
        await dj.SuggestAsync(roomId, UserId, request.Prompt, request.Intent, ct);
}
