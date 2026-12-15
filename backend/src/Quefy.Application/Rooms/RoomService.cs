using Microsoft.EntityFrameworkCore;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;
using Quefy.Application.Contracts;
using Quefy.Application.Playback;
using Quefy.Application.Realtime;
using Quefy.Application.Vibes;
using Quefy.Domain.Common;
using Quefy.Domain.Queue;
using Quefy.Domain.Rooms;

namespace Quefy.Application.Rooms;

public sealed class RoomService(
    IAppDbContext db,
    RoomAccess access,
    VibeService vibes,
    RoomBroadcaster broadcaster,
    IRoomNotifier notifier,
    PlaybackOrchestrator orchestrator,
    PresenceTracker presence,
    IPublicUrls urls,
    TimeProvider clock)
{
    private const int CodeAttempts = 6;

    public async Task<RoomDto> CreateAsync(Guid userId, CreateRoomRequest request, CancellationToken ct)
    {
        var settings = request.Settings ?? RoomSettings.Default;
        settings.Validate();
        var name = Room.NormalizeName(request.Name);

        // Compile the vibe first (may call the LLM) so the room insert stays short.
        var compiled = await vibes.CompileAsync(request.VibePreset, request.VibePrompt, null, ct);

        for (var attempt = 1; ; attempt++)
        {
            var now = clock.GetUtcNow();
            var room = Room.Create(Ids.New(), RoomCode.Generate(), name, userId, settings, now);
            db.Rooms.Add(room);

            if (compiled is not null)
            {
                var vibe = vibes.CreateEntity(room.Id, compiled, userId, now);
                db.Vibes.Add(vibe);
                room.SetVibe(vibe.Id);
            }

            EventLog.Add(db, room.Id, userId, RoomEventTypes.RoomCreated, new { settings.VibePolicy, vibe = compiled?.PresetKey ?? (compiled is null ? null : "custom") }, now);

            try
            {
                await db.SaveChangesAsync(ct);
                QuefyTelemetry.RoomsCreated.Add(1);
                return room.ToDto(urls);
            }
            catch (DbUpdateException ex) when (attempt < CodeAttempts && db.IsUniqueViolation(ex))
            {
                // Join-code collision among active rooms: detach and retry with a fresh code.
                if (db is DbContext context)
                {
                    foreach (var entry in context.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            }
        }
    }

    public async Task<RoomPreviewDto> PreviewAsync(string code, Guid userId, CancellationToken ct)
    {
        var normalized = RoomCode.Normalize(code);
        if (!RoomCode.IsWellFormed(normalized))
        {
            throw new QuefyException(Errors.RoomNotFound);
        }

        var room = await db.Rooms.AsNoTracking()
            .Where(r => r.Code == normalized)
            .OrderBy(r => r.Status)
            .ThenByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(ct) ?? throw new QuefyException(Errors.RoomNotFound);

        var host = await db.Users.AsNoTracking().Where(u => u.Id == room.HostUserId).Select(u => new PersonDto(u.Id, u.DisplayName, u.AvatarColor)).FirstAsync(ct);
        var memberCount = await db.RoomMembers.CountAsync(m => m.RoomId == room.Id && m.LeftAt == null && !m.IsBanned, ct);
        var me = await db.RoomMembers.AsNoTracking().FirstOrDefaultAsync(m => m.RoomId == room.Id && m.UserId == userId, ct);
        var nowPlaying = await db.QueueItems.AsNoTracking()
            .Where(i => i.RoomId == room.Id && i.Status == QueueItemStatus.Playing)
            .Select(i => i.Track)
            .FirstOrDefaultAsync(ct);
        var vibeName = room.ActiveVibeId is { } vibeId
            ? (await db.Vibes.AsNoTracking().Where(v => v.Id == vibeId).Select(v => v.Profile).FirstOrDefaultAsync(ct))?.Name
            : null;

        return new RoomPreviewDto(
            room.Id,
            room.Code,
            room.Name,
            host,
            memberCount,
            room.IsActive,
            nowPlaying?.ToDto(),
            vibeName,
            me is { IsBanned: false, LeftAt: null } ? me.Role : null,
            me?.IsBanned ?? false);
    }

    public async Task<JoinRoomResponse> JoinAsync(string code, Guid userId, CancellationToken ct)
    {
        var normalized = RoomCode.Normalize(code);
        var roomId = await db.Rooms.Where(r => r.Code == normalized && r.Status == RoomStatus.Active).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct)
            ?? throw new QuefyException(Errors.RoomNotFound);

        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var room = await db.Rooms.FirstAsync(r => r.Id == roomId, ct);
        room.EnsureActive();
        var now = clock.GetUtcNow();

        var member = await db.RoomMembers.FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == userId, ct);
        var rejoined = member is not null;
        if (member is { IsBanned: true })
        {
            throw new QuefyException(Errors.BannedFromRoom);
        }

        if (member is null)
        {
            var count = await db.RoomMembers.CountAsync(m => m.RoomId == roomId && m.LeftAt == null && !m.IsBanned, ct);
            if (count >= room.Settings.MaxMembers)
            {
                throw new QuefyException(Errors.RoomFull).With("limit", room.Settings.MaxMembers);
            }

            member = RoomMember.Create(roomId, userId, RoomRole.Guest, now);
            db.RoomMembers.Add(member);
        }
        else
        {
            member.Rejoin(now);
        }

        EventLog.Add(db, roomId, userId, RoomEventTypes.MemberJoined, new { rejoined }, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        QuefyTelemetry.MembersJoined.Add(1, new KeyValuePair<string, object?>("rejoin", rejoined));
        broadcaster.Publish(roomId, RoomParts.Members | RoomParts.Playback);
        return new JoinRoomResponse(roomId, member.Role, rejoined);
    }

    public async Task LeaveAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var member = await access.RequireMemberAsync(roomId, userId, ct);
        var now = clock.GetUtcNow();
        member.Leave(now);
        EventLog.Add(db, roomId, userId, RoomEventTypes.MemberLeft, null, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await notifier.RemoveFromRoomAsync(roomId, presence.Forget(roomId, userId));
        broadcaster.Publish(roomId, RoomParts.Members | RoomParts.Playback);
    }

    public async Task<RoomDto> UpdateAsync(Guid roomId, Guid userId, UpdateRoomRequest request, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, _) = await access.RequireActiveRoomAsync(roomId, userId, ct, RoomRole.CoHost);
        var revision = request.ExpectedRevision!.Value;
        var policyBefore = room.Settings.VibePolicy;

        if (request.Settings is not null)
        {
            room.UpdateSettings(request.Settings, revision);
            revision = room.SettingsRevision;
        }

        if (request.Name is not null)
        {
            if (request.Settings is null && revision != room.SettingsRevision)
            {
                throw new QuefyException(Errors.ConcurrencyConflict).With("currentRevision", room.SettingsRevision);
            }

            room.Rename(request.Name);
        }

        var now = clock.GetUtcNow();
        EventLog.Add(db, roomId, userId, RoomEventTypes.SettingsChanged, new { room.Settings, room.Name }, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var parts = RoomParts.Room | RoomParts.Queue | RoomParts.Playback;
        if (policyBefore != room.Settings.VibePolicy)
        {
            parts |= RoomParts.Vibe;
            await vibes.ReevaluateRoomAsync(roomId, ct);
        }

        broadcaster.Publish(roomId, parts);
        return room.ToDto(urls);
    }

    public async Task EndAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, _) = await access.RequireActiveRoomAsync(roomId, userId, ct, RoomRole.Host);
        await EndInternalAsync(room, userId, ct);
        await tx.CommitAsync(ct);
        await AfterEndAsync(roomId);
    }

    /// <summary>Ends a room inside an open transaction (used by the owner and by idle expiry).</summary>
    public async Task EndInternalAsync(Room room, Guid? userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        room.End(now);
        var speakers = await db.Speakers.Where(s => s.RoomId == room.Id && s.RevokedAt == null).ToListAsync(ct);
        speakers.ForEach(s => s.Revoke(now));
        EventLog.Add(db, room.Id, userId, RoomEventTypes.RoomEnded, new { reason = userId is null ? "idle" : "host" }, now);
        await db.SaveChangesAsync(ct);
    }

    public async Task AfterEndAsync(Guid roomId)
    {
        await orchestrator.StopRoomAsync(roomId, SpeakerRevokeReasons.Ended);
        await notifier.RoomEndedAsync(roomId);
        broadcaster.Publish(roomId, RoomParts.Room);
    }
}

public sealed class MemberService(
    IAppDbContext db,
    RoomAccess access,
    RoomBroadcaster broadcaster,
    IRoomNotifier notifier,
    PresenceTracker presence,
    TimeProvider clock)
{
    public async Task<MemberDto> ChangeRoleAsync(Guid roomId, Guid actorId, Guid targetId, RoomRole role, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, _) = await access.RequireActiveRoomAsync(roomId, actorId, ct, RoomRole.Host);
        var target = await RequireTargetAsync(roomId, targetId, ct);

        if (targetId == room.HostUserId || role == RoomRole.Host)
        {
            throw new QuefyException(Errors.CannotChangeOwner);
        }

        target.ChangeRole(role);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await notifier.NoticeAsync(targetId, new NoticeDto(NoticeKinds.RoleChanged, roomId, Detail: role.ToString()));
        broadcaster.Publish(roomId, RoomParts.Members);
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == targetId, ct);
        return new MemberDto(targetId, user.DisplayName, user.AvatarColor, role, presence.OnlineUsers(roomId).Contains(targetId), target.JoinedAt, 0);
    }

    public async Task RemoveAsync(Guid roomId, Guid actorId, Guid targetId, bool ban, CancellationToken ct)
    {
        await using var tx = await db.BeginTransactionAsync(ct);
        await db.LockRoomAsync(roomId, ct);
        var (room, actor) = await access.RequireActiveRoomAsync(roomId, actorId, ct, RoomRole.CoHost);
        var target = await RequireTargetAsync(roomId, targetId, ct);

        if (targetId == room.HostUserId)
        {
            throw new QuefyException(Errors.CannotChangeOwner, "The room owner can't be removed.");
        }

        if (target.Role >= RoomRole.CoHost && actor.Role < RoomRole.Host)
        {
            throw new QuefyException(Errors.OwnerOnly, "Only the owner can remove a co-host.");
        }

        var now = clock.GetUtcNow();
        if (ban)
        {
            target.Ban(now);
            var waiting = await db.QueueItems
                .Where(i => i.RoomId == roomId && i.AddedByUserId == targetId && (i.Status == QueueItemStatus.Pending || i.Status == QueueItemStatus.AwaitingApproval))
                .ToListAsync(ct);
            waiting.ForEach(i => i.Remove(now, byHost: true));
        }
        else
        {
            target.Leave(now);
        }

        EventLog.Add(db, roomId, actorId, RoomEventTypes.MemberRemoved, new { targetId, ban }, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await notifier.NoticeAsync(targetId, new NoticeDto(NoticeKinds.RemovedFromRoom, roomId, Detail: ban ? "banned" : "removed"));
        await notifier.RemoveFromRoomAsync(roomId, presence.Forget(roomId, targetId));
        broadcaster.Publish(roomId, RoomParts.Members | RoomParts.Queue | RoomParts.Playback);
    }

    private async Task<RoomMember> RequireTargetAsync(Guid roomId, Guid targetId, CancellationToken ct) =>
        await db.RoomMembers.FirstOrDefaultAsync(m => m.RoomId == roomId && m.UserId == targetId && m.LeftAt == null && !m.IsBanned, ct)
        ?? throw new QuefyException(Errors.MemberNotFound);
}
