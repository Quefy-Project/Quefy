using Microsoft.EntityFrameworkCore;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;
using Quefy.Application.Realtime;
using Quefy.Application.Rooms;
using Quefy.Domain.Common;
using Quefy.Domain.Rooms;
using Quefy.Domain.Speakers;

namespace Quefy.Application.Speakers;

/// <summary>Pairing speaker devices to rooms (TV-style codes) and managing them.</summary>
public sealed class SpeakerService(
    IAppDbContext db,
    RoomAccess access,
    IAccessTokenIssuer tokens,
    SpeakerRegistry registry,
    PlaybackOrchestrator orchestrator,
    RoomBroadcaster broadcaster,
    IPublicUrls urls,
    TimeProvider clock)
{
    public const string HubPath = "/hubs/speaker";

    public async Task<PairingCodeDto> CreatePairingCodeAsync(Guid roomId, Guid userId, SpeakerKind kind, CancellationToken ct)
    {
        var (room, _) = await LoadActiveAsync(roomId, userId, ct);
        var now = clock.GetUtcNow();
        var (entity, plain) = PairingCode.Create(Ids.New(), room.Id, kind, userId, now);
        db.PairingCodes.Add(entity);
        await db.SaveChangesAsync(ct);
        return new PairingCodeDto(plain, entity.ExpiresAt, kind, urls.BaseUrl);
    }

    /// <summary>Consumes a pairing code and returns a room-bound speaker token.</summary>
    public async Task<PairSpeakerResponse> PairAsync(PairSpeakerRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = PairingCode.Hash(request.Code);
        var code = await db.PairingCodes.FirstOrDefaultAsync(c => c.CodeHash == hash && c.ConsumedAt == null && c.ExpiresAt > now, ct)
            ?? throw new QuefyException(Errors.PairingCodeInvalid);

        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(code.RoomId, ct);
        var room = await db.Rooms.FirstAsync(r => r.Id == code.RoomId, ct);
        room.EnsureActive();

        // Re-check under the lock (fresh read, READ COMMITTED): a code is single-use even if two devices race.
        if (!await db.PairingCodes.AsNoTracking().AnyAsync(c => c.Id == code.Id && c.ConsumedAt == null, ct))
        {
            throw new QuefyException(Errors.PairingCodeInvalid);
        }

        code.Consume(now);
        var speaker = await ReplaceSpeakerAsync(room.Id, code.Kind, request.Name, code.CreatedByUserId, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        broadcaster.Publish(room.Id, RoomParts.Playback);
        var (token, expires) = tokens.IssueSpeakerToken(speaker);
        return new PairSpeakerResponse(speaker.Id, room.Id, room.Name, speaker.Kind, token, expires, HubPath);
    }

    /// <summary>The host's own phone/browser becomes the speaker (preview playback), no code needed.</summary>
    public async Task<PairSpeakerResponse> UseThisDeviceAsync(Guid roomId, Guid userId, string? name, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, _) = await access.RequireActiveRoomAsync(roomId, userId, ct, RoomRole.CoHost);
        var now = clock.GetUtcNow();
        var speaker = await ReplaceSpeakerAsync(roomId, SpeakerKind.Preview, name, userId, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        broadcaster.Publish(roomId, RoomParts.Playback);
        var (token, expires) = tokens.IssueSpeakerToken(speaker);
        return new PairSpeakerResponse(speaker.Id, room.Id, room.Name, speaker.Kind, token, expires, HubPath);
    }

    public async Task<IReadOnlyList<SpeakerDto>> ListAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct);
        var live = registry.ForRoom(roomId);
        var list = await db.Speakers.AsNoTracking()
            .Where(s => s.RoomId == roomId && s.RevokedAt == null)
            .OrderByDescending(s => s.PairedAt)
            .ToListAsync(ct);
        return list.Select(s => new SpeakerDto(s.Id, s.Kind, s.Name, s.PairedAt, s.LastSeenAt, live?.SpeakerId == s.Id)).ToList();
    }

    public async Task RevokeAsync(Guid roomId, Guid userId, Guid speakerId, CancellationToken ct)
    {
        await access.RequireMemberAsync(roomId, userId, ct, RoomRole.CoHost);
        var speaker = await db.Speakers.FirstOrDefaultAsync(s => s.Id == speakerId && s.RoomId == roomId, ct)
            ?? throw new QuefyException(Errors.SpeakerNotFound);
        speaker.Revoke(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);

        await orchestrator.RevokeSpeakerAsync(roomId, speakerId);

        broadcaster.Publish(roomId, RoomParts.Playback);
    }

    /// <summary>Validates a speaker connecting to the hub (token claims are re-checked against the DB).</summary>
    public async Task<Speaker?> ValidateAsync(Guid speakerId, Guid roomId, CancellationToken ct)
    {
        var speaker = await db.Speakers.FirstOrDefaultAsync(s => s.Id == speakerId && s.RoomId == roomId && s.RevokedAt == null, ct);
        if (speaker is null || !await db.Rooms.AnyAsync(r => r.Id == roomId && r.Status == RoomStatus.Active, ct))
        {
            return null;
        }

        speaker.Touch(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return speaker;
    }

    private async Task<Speaker> ReplaceSpeakerAsync(Guid roomId, SpeakerKind kind, string? name, Guid pairedBy, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Speakers.Where(s => s.RoomId == roomId && s.RevokedAt == null).ToListAsync(ct);
        existing.ForEach(s => s.Revoke(now));
        var speaker = Speaker.Pair(Ids.New(), roomId, kind, name, pairedBy, now);
        db.Speakers.Add(speaker);
        EventLog.Add(db, roomId, pairedBy, RoomEventTypes.SpeakerPaired, new { speaker.Id, kind }, now);
        return speaker;
    }

    private async Task<(Room Room, RoomMember Member)> LoadActiveAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        var member = await access.RequireMemberAsync(roomId, userId, ct, RoomRole.CoHost);
        var room = await db.Rooms.FirstAsync(r => r.Id == roomId, ct);
        room.EnsureActive();
        return (room, member);
    }
}
