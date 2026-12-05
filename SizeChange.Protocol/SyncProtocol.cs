using System.Buffers.Binary;

namespace SizeChange.Sync;

public static class SyncProtocol
{
    public const ushort Version = 3;
    public const byte TypeUpdate = 1;
    public const byte TypeSnapshot = 2;
    public const byte TypeDelta = 4;
    public const byte TypeAction = 5;
    public const byte KindSteal = 1;
    public const byte KindGift = 2;
    public const byte KindApplied = 3;
    public const byte KindDeclined = 4;
    public const byte KindRefused = 5;
    public const byte ReasonNone = 0;
    public const byte ReasonNotAllowed = 1;
    public const byte ReasonBusy = 2;
    public const byte ReasonCooldown = 3;
    public const byte FlagHello = 1;
    public const byte DirectionClientToServer = 0;
    public const byte DirectionServerToClient = 1;

    public const int HeaderSize = 15;
    public const int MaxDatagram = 1200;
    public const int EntrySize = 12;
    public const int UpdateSize = 13;
    public const int ActionSize = 26;
    public const int MaxActionName = 32;
    public const int BroadcastPrefix = 4;
    public const int MaxPlaintext = MaxDatagram - HeaderSize - SyncCrypto.TagSize;
    public const int MaxEntriesPerChunk = (MaxPlaintext - BroadcastPrefix) / EntrySize;

    public readonly record struct ScaleEntry(ulong CharId, float Scale);

    public readonly record struct Action(uint RequestId, ulong FromChar, ulong ToChar, byte Kind, byte Reason, float Amount, string Name = "");

    public readonly record struct BroadcastChunk(
        uint SessionId,
        ulong Seq,
        byte ChunkIndex,
        byte ChunkCount,
        ScaleEntry[] Entries);

    public static byte[] SealUpdate(ReadOnlySpan<byte> key, uint sessionId, ulong seq, ulong charId, float scale, byte flags)
    {
        Span<byte> plain = stackalloc byte[UpdateSize];
        BinaryPrimitives.WriteUInt64LittleEndian(plain, charId);
        BinaryPrimitives.WriteSingleLittleEndian(plain[8..], scale);
        plain[12] = flags;
        return SealDatagram(key, TypeUpdate, sessionId, seq, DirectionClientToServer, plain);
    }

    public static bool TryOpenUpdate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> datagram, out uint sessionId, out ulong seq, out ulong charId, out float scale, out byte flags)
    {
        sessionId = 0;
        seq = 0;
        charId = 0;
        scale = 0;
        flags = 0;
        if (!TryOpen(key, datagram, TypeUpdate, DirectionClientToServer, out sessionId, out seq, out var plain))
            return false;
        if (plain.Length != UpdateSize)
            return false;
        charId = BinaryPrimitives.ReadUInt64LittleEndian(plain);
        scale = BinaryPrimitives.ReadSingleLittleEndian(plain[8..]);
        flags = plain[12];
        return true;
    }

    public static byte[][] SealScales(ReadOnlySpan<byte> key, byte type, uint sessionId, ref ulong seq, IReadOnlyList<ScaleEntry> entries)
    {
        var count = entries.Count;
        var chunks = count == 0 ? 1 : (count + MaxEntriesPerChunk - 1) / MaxEntriesPerChunk;
        if (chunks > byte.MaxValue)
            throw new ArgumentException("Too many scale entries to broadcast.", nameof(entries));

        var datagrams = new byte[chunks][];
        for (var i = 0; i < chunks; i++)
        {
            var offset = i * MaxEntriesPerChunk;
            var n = count == 0 ? 0 : Math.Min(MaxEntriesPerChunk, count - offset);
            var plain = new byte[BroadcastPrefix + (n * EntrySize)];
            plain[0] = (byte)i;
            plain[1] = (byte)chunks;
            BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(2), (ushort)n);
            for (var e = 0; e < n; e++)
            {
                var at = BroadcastPrefix + (e * EntrySize);
                BinaryPrimitives.WriteUInt64LittleEndian(plain.AsSpan(at), entries[offset + e].CharId);
                BinaryPrimitives.WriteSingleLittleEndian(plain.AsSpan(at + 8), entries[offset + e].Scale);
            }

            datagrams[i] = SealDatagram(key, type, sessionId, seq, DirectionServerToClient, plain);
            seq++;
        }

        return datagrams;
    }

    public static bool TryOpenScales(ReadOnlySpan<byte> key, ReadOnlySpan<byte> datagram, byte expectedType, out BroadcastChunk chunk)
    {
        chunk = default;
        if (!TryOpen(key, datagram, expectedType, DirectionServerToClient, out var sessionId, out var seq, out var plain))
            return false;
        if (plain.Length < BroadcastPrefix)
            return false;

        var index = plain[0];
        var chunkCount = plain[1];
        var n = BinaryPrimitives.ReadUInt16LittleEndian(plain.AsSpan(2));
        if (BroadcastPrefix + (n * EntrySize) != plain.Length)
            return false;
        if (chunkCount == 0 || index >= chunkCount)
            return false;

        var entries = new ScaleEntry[n];
        for (var i = 0; i < n; i++)
        {
            var at = BroadcastPrefix + (i * EntrySize);
            var id = BinaryPrimitives.ReadUInt64LittleEndian(plain.AsSpan(at));
            var scale = BinaryPrimitives.ReadSingleLittleEndian(plain.AsSpan(at + 8));
            entries[i] = new ScaleEntry(id, scale);
        }

        chunk = new BroadcastChunk(sessionId, seq, index, chunkCount, entries);
        return true;
    }

    public static byte[] SealAction(ReadOnlySpan<byte> key, uint sessionId, ulong seq, Action action, byte direction)
    {
        var name = NameBytes(action.Name);
        var plain = new byte[ActionSize + (name.Length > 0 ? 1 + name.Length : 0)];
        BinaryPrimitives.WriteUInt32LittleEndian(plain, action.RequestId);
        BinaryPrimitives.WriteUInt64LittleEndian(plain.AsSpan(4), action.FromChar);
        BinaryPrimitives.WriteUInt64LittleEndian(plain.AsSpan(12), action.ToChar);
        plain[20] = action.Kind;
        plain[21] = action.Reason;
        BinaryPrimitives.WriteSingleLittleEndian(plain.AsSpan(22), action.Amount);
        if (name.Length > 0)
        {
            plain[ActionSize] = (byte)name.Length;
            name.CopyTo(plain.AsSpan(ActionSize + 1));
        }
        return SealDatagram(key, TypeAction, sessionId, seq, direction, plain);
    }

    /// <summary>
    /// UTF-8 bytes of a sender name with control characters removed, cut to <see cref="MaxActionName"/> bytes
    /// without splitting a character.
    /// </summary>
    public static byte[] NameBytes(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return Array.Empty<byte>();
        var builder = new System.Text.StringBuilder(name.Length);
        var bytes = 0;
        foreach (var rune in name.Trim().EnumerateRunes())
        {
            if (System.Text.Rune.IsControl(rune))
                continue;
            if (bytes + rune.Utf8SequenceLength > MaxActionName)
                break;
            bytes += rune.Utf8SequenceLength;
            builder.Append(rune.ToString());
        }
        return System.Text.Encoding.UTF8.GetBytes(builder.ToString().Trim());
    }

    public static bool TryOpenAction(ReadOnlySpan<byte> key, ReadOnlySpan<byte> datagram, byte direction, out uint sessionId, out ulong seq, out Action action)
    {
        sessionId = 0;
        seq = 0;
        action = default;
        if (!TryOpen(key, datagram, TypeAction, direction, out sessionId, out seq, out var plain) || plain.Length < ActionSize)
            return false;
        var name = "";
        if (plain.Length > ActionSize)
        {
            int size = plain[ActionSize];
            if (size == 0 || size > MaxActionName || plain.Length != ActionSize + 1 + size)
                return false;
            var raw = plain.AsSpan(ActionSize + 1, size);
            foreach (var b in raw)
            {
                if (b < 0x20 || b == 0x7F)
                    return false;
            }
            name = System.Text.Encoding.UTF8.GetString(raw);
        }
        action = new Action(
            BinaryPrimitives.ReadUInt32LittleEndian(plain),
            BinaryPrimitives.ReadUInt64LittleEndian(plain.AsSpan(4)),
            BinaryPrimitives.ReadUInt64LittleEndian(plain.AsSpan(12)),
            plain[20],
            plain[21],
            BinaryPrimitives.ReadSingleLittleEndian(plain.AsSpan(22)),
            name);
        return true;
    }

    private static byte[] SealDatagram(ReadOnlySpan<byte> key, byte type, uint sessionId, ulong seq, byte direction, ReadOnlySpan<byte> plain)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        WriteHeader(header, type, sessionId, seq);
        Span<byte> nonce = stackalloc byte[SyncCrypto.NonceSize];
        WriteNonce(nonce, direction, seq);
        var body = SyncCrypto.Seal(key, nonce, header, plain);
        if (HeaderSize + body.Length > MaxDatagram)
            throw new ArgumentException("Datagram exceeds the 1200 byte limit.");

        var datagram = new byte[HeaderSize + body.Length];
        header.CopyTo(datagram);
        body.CopyTo(datagram.AsSpan(HeaderSize));
        return datagram;
    }

    private static bool TryOpen(ReadOnlySpan<byte> key, ReadOnlySpan<byte> datagram, byte expectedType, byte direction, out uint sessionId, out ulong seq, out byte[] plain)
    {
        sessionId = 0;
        seq = 0;
        plain = Array.Empty<byte>();
        if (datagram.Length < HeaderSize + SyncCrypto.TagSize || datagram.Length > MaxDatagram)
            return false;

        var version = BinaryPrimitives.ReadUInt16LittleEndian(datagram);
        var type = datagram[2];
        if (version != Version || type != expectedType)
            return false;

        sessionId = BinaryPrimitives.ReadUInt32LittleEndian(datagram[3..]);
        seq = BinaryPrimitives.ReadUInt64LittleEndian(datagram[7..]);

        Span<byte> nonce = stackalloc byte[SyncCrypto.NonceSize];
        WriteNonce(nonce, direction, seq);
        var opened = SyncCrypto.Open(key, nonce, datagram[..HeaderSize], datagram[HeaderSize..]);
        if (opened == null)
            return false;
        plain = opened;
        return true;
    }

    private static void WriteHeader(Span<byte> header, byte type, uint sessionId, ulong seq)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(header, Version);
        header[2] = type;
        BinaryPrimitives.WriteUInt32LittleEndian(header[3..], sessionId);
        BinaryPrimitives.WriteUInt64LittleEndian(header[7..], seq);
    }

    private static void WriteNonce(Span<byte> nonce, byte direction, ulong seq)
    {
        nonce.Clear();
        nonce[0] = direction;
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], seq);
    }
}
