using Microsoft.AspNetCore.Mvc;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;

namespace Quefy.Api.Controllers;

/// <summary>Now playing, Fair Skip and host transport controls.</summary>
[Route("api/v1/rooms/{roomId:guid}")]
[Tags("Playback")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
public sealed class PlaybackController(PlaybackService playback, Quefy.Application.Rooms.RecapService recap) : ApiController
{
    /// <summary>Current track, progress (extrapolate from serverTime), skip votes and speaker status.</summary>
    [HttpGet("playback")]
    [ProducesResponseType<PlaybackDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PlaybackDto>> Get(Guid roomId, CancellationToken ct) => await playback.GetAsync(roomId, UserId, ct);

    /// <summary>Vote to skip the current track (Fair Skip).</summary>
    /// <remarks>Skips once a strict majority (by default) of active listeners agrees; the requester's own vote skips immediately.</remarks>
    [HttpPost("playback/skip-vote")]
    [ProducesResponseType<SkipStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<SkipStatusDto>> SkipVote(Guid roomId, CancellationToken ct) => await playback.CastSkipVoteAsync(roomId, UserId, ct);

    /// <summary>Take back a skip vote.</summary>
    [HttpDelete("playback/skip-vote")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RetractSkipVote(Guid roomId, CancellationToken ct)
    {
        await playback.RetractSkipVoteAsync(roomId, UserId, ct);
        return NoContent();
    }

    /// <summary>Host transport: play, pause or skip.</summary>
    [HttpPost("playback/{command}")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> Command(Guid roomId, PlaybackCommand command, CancellationToken ct)
    {
        await playback.CommandAsync(roomId, UserId, command, ct);
        return Accepted();
    }

    /// <summary>What has played tonight, newest first.</summary>
    [HttpGet("history")]
    [ProducesResponseType<IReadOnlyList<QueueItemDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<QueueItemDto>>> History(Guid roomId, [FromQuery] int limit = 50, CancellationToken ct = default) =>
        Ok(await playback.HistoryAsync(roomId, UserId, limit, ct));

    /// <summary>The party in numbers; also for members who left and after the party ended.</summary>
    [HttpGet("recap")]
    [ProducesResponseType<RecapDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RecapDto>> Recap(Guid roomId, CancellationToken ct) => await recap.GetAsync(roomId, UserId, ct);
}
