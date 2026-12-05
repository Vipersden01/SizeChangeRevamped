using System.Text.Json;
using SizeChange.Sync;
using Xunit;

namespace SizeChange.Protocol.Tests;

public class ProtocolTests
{
    private static readonly byte[] Key = Enumerable.Repeat((byte)0x11, 32).ToArray();

    [Fact]
    public void CharacterId_is_stable_and_not_the_raw_content_id()
    {
        const ulong contentId = 0x1122334455667788UL;
        var first = CharacterId.FromContentId(contentId);
        var second = CharacterId.Compute(contentId);
        Assert.Equal(first, second);
        Assert.NotEqual(contentId, first);
        Assert.NotEqual(first, CharacterId.Compute(contentId + 1));
    }

    [Fact]
    public void Publish_roundtrip_rejects_tamper_and_wrong_direction()
    {
        const uint session = 0x01020304;
        const ulong seq = 1;
        const ulong charId = 42;
        const float scale = 1.25f;

        var datagram = SyncProtocol.SealUpdate(Key, session, seq, charId, scale, SyncProtocol.FlagHello);
        Assert.True(SyncProtocol.TryOpenUpdate(Key, datagram, out var gotSession, out var gotSeq, out var gotId, out var gotScale, out var gotFlags));
        Assert.Equal(session, gotSession);
        Assert.Equal(seq, gotSeq);
        Assert.Equal(charId, gotId);
        Assert.Equal(scale, gotScale);
        Assert.Equal(SyncProtocol.FlagHello, gotFlags);

        var flipped = datagram.ToArray();
        flipped[^1] ^= 0x01;
        Assert.False(SyncProtocol.TryOpenUpdate(Key, flipped, out _, out _, out _, out _, out _));

        var wrongKey = Enumerable.Repeat((byte)0x22, 32).ToArray();
        Assert.False(SyncProtocol.TryOpenUpdate(wrongKey, datagram, out _, out _, out _, out _, out _));
        Assert.False(SyncProtocol.TryOpenScales(Key, datagram, SyncProtocol.TypeSnapshot, out _));
    }

    [Fact]
    public void Broadcast_splits_past_the_chunk_limit()
    {
        var entries = Enumerable.Range(0, SyncProtocol.MaxEntriesPerChunk + 1)
            .Select(i => new SyncProtocol.ScaleEntry((ulong)i + 1, 0.5f))
            .ToArray();

        ulong seq = 9;
        var datagrams = SyncProtocol.SealScales(Key, SyncProtocol.TypeSnapshot, 7, ref seq, entries);
        Assert.Equal(2, datagrams.Length);
        Assert.Equal(11UL, seq);
        Assert.All(datagrams, d => Assert.InRange(d.Length, 1, SyncProtocol.MaxDatagram));

        Assert.True(SyncProtocol.TryOpenScales(Key, datagrams[0], SyncProtocol.TypeSnapshot, out var first));
        Assert.True(SyncProtocol.TryOpenScales(Key, datagrams[1], SyncProtocol.TypeSnapshot, out var second));
        Assert.Equal((byte)0, first.ChunkIndex);
        Assert.Equal((byte)1, second.ChunkIndex);
        Assert.Equal((byte)2, first.ChunkCount);
        Assert.Equal(SyncProtocol.MaxEntriesPerChunk, first.Entries.Length);
        Assert.Single(second.Entries);
        Assert.Equal(9UL, first.Seq);
        Assert.Equal(10UL, second.Seq);

        var replayed = datagrams[0].ToArray();
        replayed[^1] ^= 0xff;
        Assert.False(SyncProtocol.TryOpenScales(Key, replayed, SyncProtocol.TypeSnapshot, out _));
    }

    [Fact]
    public void Empty_broadcast_is_one_chunk()
    {
        ulong seq = 3;
        var datagrams = SyncProtocol.SealScales(Key, SyncProtocol.TypeDelta, 1, ref seq, Array.Empty<SyncProtocol.ScaleEntry>());
        Assert.Single(datagrams);
        Assert.True(SyncProtocol.TryOpenScales(Key, datagrams[0], SyncProtocol.TypeDelta, out var chunk));
        Assert.Empty(chunk.Entries);
        Assert.Equal((byte)1, chunk.ChunkCount);
    }

    [Fact]
    public void Action_name_is_cleaned_and_cut_to_the_limit()
    {
        var longName = new string('a', SyncProtocol.MaxActionName + 5);
        var datagram = SyncProtocol.SealAction(Key, 1, 1, new SyncProtocol.Action(1, 2, 3, SyncProtocol.KindSteal, SyncProtocol.ReasonNone, 0.1f, " Bad\nName " + longName), SyncProtocol.DirectionClientToServer);
        Assert.True(SyncProtocol.TryOpenAction(Key, datagram, SyncProtocol.DirectionClientToServer, out _, out _, out var action));
        Assert.Equal(SyncProtocol.MaxActionName, System.Text.Encoding.UTF8.GetByteCount(action.Name));
        Assert.StartsWith("BadName a", action.Name);

        var accented = SyncProtocol.NameBytes(new string('a', SyncProtocol.MaxActionName - 1) + "é");
        Assert.Equal(SyncProtocol.MaxActionName - 1, accented.Length);
    }

    [Fact]
    public void Shared_vectors_roundtrip_and_are_written_for_the_server()
    {
        var json = Vectors.Build();
        Vectors.AssertRoundTrip(json);

        var workspace = FindWorkspace();
        Assert.NotNull(workspace);
        var paths = new[]
        {
            Path.Combine(workspace!, "SizeChangeRevamped", "SizeChange.Protocol.Tests", "vectors", "v3.json"),
            Path.Combine(workspace!, "SizeChangeServer", "tests", "vectors", "v3.json"),
        };
        foreach (var path in paths)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }
    }

    private static string? FindWorkspace()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "SizeChangeRevamped")) &&
                Directory.Exists(Path.Combine(dir.FullName, "SizeChangeServer")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}

public static class Vectors
{
    public static string Build()
    {
        var key = Enumerable.Repeat((byte)0x11, 32).ToArray();
        const ulong contentId = 0x1122334455667788UL;
        var charId = CharacterId.Compute(contentId);
        var publish = SyncProtocol.SealUpdate(key, 0x01020304, 1, charId, 1.25f, 0);

        var entries = new[]
        {
            new SyncProtocol.ScaleEntry(charId, 1.25f),
            new SyncProtocol.ScaleEntry(CharacterId.Compute(99), 0.5f),
        };
        ulong seq = 3;
        var broadcast = SyncProtocol.SealScales(key, SyncProtocol.TypeSnapshot, 7, ref seq, entries);
        ulong deltaSeq = 11;
        var delta = SyncProtocol.SealScales(key, SyncProtocol.TypeDelta, 7, ref deltaSeq, new[] { new SyncProtocol.ScaleEntry(charId, 0f) });

        var many = Enumerable.Range(0, SyncProtocol.MaxEntriesPerChunk + 1)
            .Select(i => new SyncProtocol.ScaleEntry((ulong)(1000 + i), 0.25f))
            .ToArray();
        ulong manySeq = 20;
        var chunks = SyncProtocol.SealScales(key, SyncProtocol.TypeSnapshot, 8, ref manySeq, many);

        var tampered = publish.ToArray();
        tampered[^1] ^= 0x01;
        var action = SyncProtocol.SealAction(key, 7, 4, new SyncProtocol.Action(9, charId, CharacterId.Compute(99), SyncProtocol.KindSteal, SyncProtocol.ReasonNone, 0.2f), SyncProtocol.DirectionClientToServer);
        var actionNamed = SyncProtocol.SealAction(key, 7, 5, new SyncProtocol.Action(10, charId, CharacterId.Compute(99), SyncProtocol.KindGift, SyncProtocol.ReasonNone, 0.3f, "Ana Example"), SyncProtocol.DirectionClientToServer);

        var doc = new
        {
            characterId = new { contentId = contentId.ToString(), charId = charId.ToString() },
            publish = new
            {
                key = Hex.Encode(key),
                sessionId = 0x01020304,
                seq = 1,
                flags = 0,
                charId = charId.ToString(),
                scale = 1.25,
                datagram = Hex.Encode(publish),
            },
            broadcast = new
            {
                key = Hex.Encode(key),
                sessionId = 7,
                seq = 3,
                entries = entries.Select(e => new { charId = e.CharId.ToString(), scale = e.Scale }).ToArray(),
                datagrams = broadcast.Select(static d => Hex.Encode(d)).ToArray(),
            },
            delta = new
            {
                key = Hex.Encode(key),
                datagram = Hex.Encode(delta[0]),
                charId = charId.ToString(),
            },
            chunked = new
            {
                key = Hex.Encode(key),
                sessionId = 8,
                seq = 20,
                count = many.Length,
                datagrams = chunks.Select(static d => Hex.Encode(d)).ToArray(),
            },
            tamperedPublish = Hex.Encode(tampered),
            action = new
            {
                key = Hex.Encode(key),
                sessionId = 7,
                seq = 4,
                requestId = 9,
                fromChar = charId.ToString(),
                toChar = CharacterId.Compute(99).ToString(),
                kind = SyncProtocol.KindSteal,
                reason = SyncProtocol.ReasonNone,
                amount = 0.2f,
                datagram = Hex.Encode(action),
            },
            actionNamed = new
            {
                key = Hex.Encode(key),
                sessionId = 7,
                seq = 5,
                requestId = 10,
                fromChar = charId.ToString(),
                toChar = CharacterId.Compute(99).ToString(),
                kind = SyncProtocol.KindGift,
                reason = SyncProtocol.ReasonNone,
                amount = 0.3f,
                name = "Ana Example",
                datagram = Hex.Encode(actionNamed),
            },
        };

        return JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    public static void AssertRoundTrip(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var publish = root.GetProperty("publish");
        var key = Hex.Decode(publish.GetProperty("key").GetString()!);
        var datagram = Hex.Decode(publish.GetProperty("datagram").GetString()!);
        Assert.True(SyncProtocol.TryOpenUpdate(key, datagram, out _, out _, out var id, out var scale, out var flags));
        Assert.Equal(ulong.Parse(publish.GetProperty("charId").GetString()!), id);
        Assert.Equal(1.25f, scale);
        Assert.Equal(0, flags);

        var tampered = Hex.Decode(root.GetProperty("tamperedPublish").GetString()!);
        Assert.False(SyncProtocol.TryOpenUpdate(key, tampered, out _, out _, out _, out _, out _));

        var delta = root.GetProperty("delta");
        var deltaBytes = Hex.Decode(delta.GetProperty("datagram").GetString()!);
        Assert.True(SyncProtocol.TryOpenScales(key, deltaBytes, SyncProtocol.TypeDelta, out var cleared));
        Assert.Equal(0f, cleared.Entries[0].Scale);

        var actionNode = root.GetProperty("action");
        var actionBytes = Hex.Decode(actionNode.GetProperty("datagram").GetString()!);
        Assert.True(SyncProtocol.TryOpenAction(key, actionBytes, SyncProtocol.DirectionClientToServer, out _, out _, out var action));
        Assert.Equal(9u, action.RequestId);
        Assert.Equal(SyncProtocol.KindSteal, action.Kind);
        Assert.Equal(0.2f, action.Amount);
        Assert.Equal("", action.Name);

        var namedNode = root.GetProperty("actionNamed");
        var namedBytes = Hex.Decode(namedNode.GetProperty("datagram").GetString()!);
        Assert.True(SyncProtocol.TryOpenAction(key, namedBytes, SyncProtocol.DirectionClientToServer, out _, out _, out var named));
        Assert.Equal(10u, named.RequestId);
        Assert.Equal(SyncProtocol.KindGift, named.Kind);
        Assert.Equal(0.3f, named.Amount);
        Assert.Equal("Ana Example", named.Name);
    }
}
