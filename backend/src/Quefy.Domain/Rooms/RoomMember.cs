using Quefy.Domain.Users;

namespace Quefy.Domain.Rooms;

/// <summary>Role inside one room. Being a host is per-room, never app-wide.</summary>
public enum RoomRole
{
    Guest = 0,
    CoHost = 1,
    Host = 2,
}

public sealed class RoomMember
{
    private RoomMember()
    {
    }

    public Guid RoomId { get; private set; }

    public Guid UserId { get; private set; }

    public User? User { get; private set; }

    public RoomRole Role { get; private set; }

    public DateTimeOffset JoinedAt { get; private set; }

    public DateTimeOffset LastActiveAt { get; private set; }

    public DateTimeOffset? LeftAt { get; private set; }

    public bool IsBanned { get; private set; }

    public bool IsModerator => Role >= RoomRole.CoHost;

    public bool IsPresent => LeftAt is null && !IsBanned;

    public static RoomMember Create(Guid roomId, Guid userId, RoomRole role, DateTimeOffset now) => new()
    {
        RoomId = roomId,
        UserId = userId,
        Role = role,
        JoinedAt = now,
        LastActiveAt = now,
    };

    public void Rejoin(DateTimeOffset now)
    {
        LeftAt = null;
        LastActiveAt = now;
    }

    public void Leave(DateTimeOffset now) => LeftAt = now;

    public void Touch(DateTimeOffset now) => LastActiveAt = now;

    public void ChangeRole(RoomRole role) => Role = role;

    public void Ban(DateTimeOffset now)
    {
        IsBanned = true;
        LeftAt = now;
    }
}
