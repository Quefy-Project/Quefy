using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Quefy.Api.Infrastructure;
using Quefy.Application.Abstractions;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;
using Quefy.Application.Speakers;

namespace Quefy.Api.Hubs;

/// <summary>
/// Speaker protocol (/hubs/speaker), used by the Quefy Bridge (Spotify) and by preview players.
/// Server → speaker: <c>hello</c>, <c>command</c> (play · queueNext · clearNext · pause · resume · stop).
/// Server → speaker: <c>revoked</c> when the pairing ends (another speaker took over, or the host disconnected it).
/// Speaker → server: <see cref="ReportState"/>, <see cref="ReportEnded"/>, <see cref="ReportError"/>.
/// </summary>
[Authorize(Policy = QuefyClaims.SpeakerPolicy)]
public sealed class SpeakerHub(SpeakerService speakers, PlaybackOrchestrator orchestrator, TimeProvider clock, ILogger<SpeakerHub> log) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        if (!Guid.TryParse(user.FindFirstValue(QuefyClaims.Subject), out var speakerId) ||
            !Guid.TryParse(user.FindFirstValue(QuefyClaims.RoomId), out var roomId))
        {
            Context.Abort();
            return;
        }

        var speaker = await speakers.ValidateAsync(speakerId, roomId, Context.ConnectionAborted);
        if (speaker is null)
        {
            log.LogInformation("Rejected revoked or unknown speaker {SpeakerId}", speakerId);
            await Clients.Caller.SendAsync("command", new SpeakerCommand(SpeakerCommand.Types.Stop));
            // So clients forget the pairing instead of retrying forever.
            await Clients.Caller.SendAsync("revoked", new { reason = SpeakerRevokeReasons.Invalid });
            Context.Abort();
            return;
        }

        var session = new SpeakerSession(roomId, speaker.Id, speaker.Kind, speaker.Name, Context.ConnectionId, clock.GetUtcNow());
        await orchestrator.OnSpeakerConnectedAsync(session);
        await Clients.Caller.SendAsync("hello", new { roomId, speakerId = speaker.Id, kind = speaker.Kind, name = speaker.Name });
        await base.OnConnectedAsync();
    }

    public Task ReportState(SpeakerStateReport state) => orchestrator.OnSpeakerStateAsync(Context.ConnectionId, state);

    public Task ReportEnded(Guid itemId) => orchestrator.OnSpeakerEndedAsync(Context.ConnectionId, itemId);

    public Task ReportError(Guid? itemId, string code, string? message)
    {
        log.LogInformation("Speaker error {Code} for {ItemId}: {Message}", code, itemId, message);
        return orchestrator.OnSpeakerErrorAsync(Context.ConnectionId, itemId, code.Length > 40 ? code[..40] : code);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await orchestrator.OnSpeakerDisconnectedAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}

public sealed class SignalRSpeakerGateway(IHubContext<SpeakerHub> hub) : ISpeakerGateway
{
    public Task SendAsync(string connectionId, SpeakerCommand command) => hub.Clients.Client(connectionId).SendAsync("command", command);

    public Task RevokedAsync(string connectionId, string reason) => hub.Clients.Client(connectionId).SendAsync("revoked", new { reason });
}

/// <summary>Turns domain errors inside hub methods into <see cref="HubException"/>s carrying the stable error code.</summary>
public sealed class ErrorCodeHubFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try
        {
            return await next(context);
        }
        catch (Domain.Common.QuefyException ex)
        {
            throw new HubException(ex.Error.Code);
        }
    }
}
