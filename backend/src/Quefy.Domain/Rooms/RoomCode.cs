using System.Security.Cryptography;

namespace Quefy.Domain.Rooms;

/// <summary>Human-friendly join codes: 6 characters without look-alikes (0/O, 1/I/L).</summary>
public static class RoomCode
{
    public const int Length = 6;

    public const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, Length);

    /// <summary>Uppercases and strips separators, so "k7p-2qx" matches "K7P2QX".</summary>
    public static string Normalize(string input) =>
        new string((input ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    public static bool IsWellFormed(string normalized) =>
        normalized.Length == Length && normalized.All(c => Alphabet.Contains(c));
}
