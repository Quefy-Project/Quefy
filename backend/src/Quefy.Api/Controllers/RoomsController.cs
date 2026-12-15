using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Quefy.Api.Infrastructure;
using Quefy.Application.Contracts;
using Quefy.Application.Rooms;

namespace Quefy.Api.Controllers;

/// <summary>Parties: anyone can host, anyone with the code can join.</summary>
[Route("api/v1/rooms")]
[Tags("Rooms")]
public sealed class RoomsController(RoomService rooms, MemberService members, RoomReadModel read, RoomAccess access) : ApiController
{
    /// <summary>Host a new party.</summary>
    /// <remarks>The caller becomes the host. Optional vibe: a preset key or a free-text prompt (compiled by AI).</remarks>
    [HttpPost]
    [ProducesResponseType<RoomDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<RoomDto>> Create(CreateRoomRequest request, CancellationToken ct)
    {
        var room = await rooms.CreateAsync(UserId, request, ct);
        return CreatedAtAction(nameof(Snapshot), new { roomId = room.Id }, room);
    }

    /// <summary>Preview a party by its join code (before joining).</summary>
    [HttpGet("by-code/{code}")]
    [EnableRateLimiting(RateLimits.Join)]
    [ProducesResponseType<RoomPreviewDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<RoomPreviewDto>> Preview(string code, CancellationToken ct) => await rooms.PreviewAsync(code, UserId, ct);

    /// <summary>Join a party by its code.</summary>
    [HttpPost("by-code/{code}/join")]
    [EnableRateLimiting(RateLimits.Join)]
    [ProducesResponseType<JoinRoomResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<JoinRoomResponse>> Join(string code, CancellationToken ct) => await rooms.JoinAsync(code, UserId, ct);

    /// <summary>Full room snapshot (room, members, queue, playback, vibe) with one version.</summary>
    [HttpGet("{roomId:guid}")]
    [ProducesResponseType<RoomSnapshotDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<RoomSnapshotDto>> Snapshot(Guid roomId, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, UserId, ct);
        return await read.GetSnapshotAsync(roomId, UserId, ct);
    }

    /// <summary>Rename the party or change its rules (host / co-host).</summary>
    /// <remarks>Send the <c>settingsRevision</c> you last saw as <c>expectedRevision</c>; a stale one returns 409 concurrency_conflict.</remarks>
    [HttpPatch("{roomId:guid}")]
    [ProducesResponseType<RoomDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<RoomDto>> Update(Guid roomId, UpdateRoomRequest request, CancellationToken ct) =>
        await rooms.UpdateAsync(roomId, UserId, request, ct);

    /// <summary>Leave the party.</summary>
    [HttpPost("{roomId:guid}/leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Leave(Guid roomId, CancellationToken ct)
    {
        await rooms.LeaveAsync(roomId, UserId, ct);
        return NoContent();
    }

    /// <summary>End the party for everyone (owner only).</summary>
    [HttpPost("{roomId:guid}/end")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> End(Guid roomId, CancellationToken ct)
    {
        await rooms.EndAsync(roomId, UserId, ct);
        return NoContent();
    }

    /// <summary>Members with roles and presence.</summary>
    [HttpGet("{roomId:guid}/members")]
    [ProducesResponseType<MembersDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<MembersDto>> Members(Guid roomId, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, UserId, ct);
        return await read.GetMembersAsync(roomId, ct);
    }

    /// <summary>Promote a guest to co-host or demote a co-host (owner only).</summary>
    [HttpPatch("{roomId:guid}/members/{userId:guid}")]
    [ProducesResponseType<MemberDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<MemberDto>> UpdateMember(Guid roomId, Guid userId, UpdateMemberRequest request, CancellationToken ct) =>
        await members.ChangeRoleAsync(roomId, UserId, userId, request.Role!.Value, ct);

    /// <summary>Remove a member; <c>ban=true</c> keeps them out and drops their waiting tracks.</summary>
    [HttpDelete("{roomId:guid}/members/{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> RemoveMember(Guid roomId, Guid userId, [FromQuery] bool ban, CancellationToken ct)
    {
        await members.RemoveAsync(roomId, UserId, userId, ban, ct);
        return NoContent();
    }
}
