using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace SizeChange.Sync;

/// <summary>
/// Stable character id sent on the wire. It is the first 8 little-endian bytes of
/// SHA-256("SizeChange.v2" || contentId little-endian). This is an identifier, not a secret.
/// </summary>
public static class CharacterId
{
    public static ReadOnlySpan<byte> Prefix => "SizeChange.v2"u8;

    private static readonly ConcurrentDictionary<ulong, ulong> Cache = new();

    public static ulong FromContentId(ulong contentId) =>
        Cache.GetOrAdd(contentId, Compute);

    public static ulong Compute(ulong contentId)
    {
        Span<byte> input = stackalloc byte[Prefix.Length + sizeof(ulong)];
        Prefix.CopyTo(input);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(input[Prefix.Length..], contentId);

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(hash);
    }
}
