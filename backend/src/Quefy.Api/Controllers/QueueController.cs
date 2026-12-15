using Microsoft.AspNetCore.Mvc;
using Quefy.Api.Infrastructure;
using Quefy.Application.Contracts;
using Quefy.Application.Queue;

namespace Quefy.Api.Controllers;

/// <summary>The shared queue with AI Fair-Play ordering.</summary>
[Route("api/v1/rooms/{roomId:guid}/queue")]
[Tags("Queue")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
public sealed class QueueController(QueueService queue) : ApiController
{
    /// <summary>Waiting tracks in Fair-Play order, plus tracks awaiting host approval.</summary>
    [HttpGet]
    [ProducesResponseType<QueueDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<QueueDto>> Get(Guid roomId, CancellationToken ct) => await queue.GetAsync(roomId, UserId, ct);

    /// <summary>Request a track.</summary>
    /// <remarks>
    /// Fair-Play rules apply: 422 queue_quota_exceeded / track_too_long / explicit_not_allowed,
    /// 409 track_already_queued (body has <c>queueItemId</c> to upvote instead) / track_recently_played,
    /// 429 add_cooldown with Retry-After. Send an <c>Idempotency-Key</c> header to make retries safe.
    /// </remarks>
    [HttpPost]
    [Idempotent]
    [ProducesResponseType<QueueItemDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway, "application/problem+json")]
    public async Task<ActionResult<QueueItemDto>> Add(Guid roomId, AddTrackRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await queue.AddAsync(roomId, UserId, request, ct));

    /// <summary>Remove a waiting track (your own, or any as host).</summary>
    [HttpDelete("{itemId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> Remove(Guid roomId, Guid itemId, CancellationToken ct)
    {
        await queue.RemoveAsync(roomId, UserId, itemId, ct);
        return NoContent();
    }

    /// <summary>Vote: 1 up, -1 down, 0 clear. One vote per member per track.</summary>
    [HttpPut("{itemId:guid}/vote")]
    [ProducesResponseType<QueueItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<QueueItemDto>> Vote(Guid roomId, Guid itemId, VoteRequest request, CancellationToken ct) =>
        await queue.VoteAsync(roomId, UserId, itemId, request.Value!.Value, ct);

    /// <summary>Approve an off-vibe track (host / co-host).</summary>
    [HttpPost("{itemId:guid}/approve")]
    [ProducesResponseType<QueueItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<QueueItemDto>> Approve(Guid roomId, Guid itemId, CancellationToken ct) =>
        await queue.ApproveAsync(roomId, UserId, itemId, true, ct);

    /// <summary>Reject an off-vibe track (host / co-host).</summary>
    [HttpPost("{itemId:guid}/reject")]
    [ProducesResponseType<QueueItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<QueueItemDto>> Reject(Guid roomId, Guid itemId, CancellationToken ct) =>
        await queue.ApproveAsync(roomId, UserId, itemId, false, ct);

    /// <summary>"Play next": pin a track above the Fair-Play ranking (host / co-host).</summary>
    [HttpPost("{itemId:guid}/pin")]
    [ProducesResponseType<QueueItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<QueueItemDto>> Pin(Guid roomId, Guid itemId, CancellationToken ct) =>
        await queue.PinAsync(roomId, UserId, itemId, true, ct);

    /// <summary>Unpin a track (host / co-host).</summary>
    [HttpDelete("{itemId:guid}/pin")]
    [ProducesResponseType<QueueItemDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<QueueItemDto>> Unpin(Guid roomId, Guid itemId, CancellationToken ct) =>
        await queue.PinAsync(roomId, UserId, itemId, false, ct);
}
