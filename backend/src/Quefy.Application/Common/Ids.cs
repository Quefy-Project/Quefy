namespace Quefy.Application.Common;

/// <summary>Time-ordered UUIDv7 ids: index-friendly in Postgres and sortable by creation.</summary>
public static class Ids
{
    public static Guid New() => Guid.CreateVersion7();

    /// <summary>The AI DJ system user; seeded by the initial migration.</summary>
    public static readonly Guid DjUserId = Guid.Parse("01920000-0000-7000-8000-00000000d1d1");
}
