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

        var datagram = SyncProtocol.SealPublish(Key, session, seq, charId, scale);
        Assert.True(SyncProtocol.TryOpenPublish(Key, datagram, out var gotSession, out var gotSeq, out var gotId, out var gotScale));
        Assert.Equal(session, gotSession);
        Assert.Equal(seq, gotSeq);
        Assert.Equal(charId, gotId);
        Assert.Equal(scale, gotScale);

        var flipped = datagram.ToArray();
        flipped[^1] ^= 0x01;
        Assert.False(SyncProtocol.TryOpenPublish(Key, flipped, out _, out _, out _, out _));

        var wrongKey = Enumerable.Repeat((byte)0x22, 32).ToArray();
        Assert.False(SyncProtocol.TryOpenPublish(wrongKey, datagram, out _, out _, out _, out _));
        Assert.False(SyncProtocol.TryOpenBroadcast(Key, datagram, out _));
    }

    [Fact]
    public void Broadcast_splits_past_the_chunk_limit()
    {
        var entries = Enumerable.Range(0, SyncProtocol.MaxEntriesPerChunk + 1)
            .Select(i => new SyncProtocol.ScaleEntry((ulong)i + 1, 0.5f))
            .ToArray();

        ulong seq = 9;
        var datagrams = SyncProtocol.SealBroadcast(Key, 7, ref seq, entries);
        Assert.Equal(2, datagrams.Length);
        Assert.Equal(11UL, seq);
        Assert.All(datagrams, d => Assert.InRange(d.Length, 1, SyncProtocol.MaxDatagram));

        Assert.True(SyncProtocol.TryOpenBroadcast(Key, datagrams[0], out var first));
        Assert.True(SyncProtocol.TryOpenBroadcast(Key, datagrams[1], out var second));
        Assert.Equal((byte)0, first.ChunkIndex);
        Assert.Equal((byte)1, second.ChunkIndex);
        Assert.Equal((byte)2, first.ChunkCount);
        Assert.Equal(SyncProtocol.MaxEntriesPerChunk, first.Entries.Length);
        Assert.Single(second.Entries);
        Assert.Equal(9UL, first.Seq);
        Assert.Equal(10UL, second.Seq);

        var replayed = datagrams[0].ToArray();
        replayed[^1] ^= 0xff;
        Assert.False(SyncProtocol.TryOpenBroadcast(Key, replayed, out _));
    }

    [Fact]
    public void Empty_broadcast_is_one_chunk()
    {
        ulong seq = 3;
        var datagrams = SyncProtocol.SealBroadcast(Key, 1, ref seq, Array.Empty<SyncProtocol.ScaleEntry>());
        Assert.Single(datagrams);
        Assert.True(SyncProtocol.TryOpenBroadcast(Key, datagrams[0], out var chunk));
        Assert.Empty(chunk.Entries);
        Assert.Equal((byte)1, chunk.ChunkCount);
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
            Path.Combine(workspace!, "SizeChangeRevamped", "SizeChange.Protocol.Tests", "vectors", "v2.json"),
            Path.Combine(workspace!, "SizeChangeServer", "tests", "vectors", "v2.json"),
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
        var publish = SyncProtocol.SealPublish(key, 0x01020304, 1, charId, 1.25f);

        var entries = new[]
        {
            new SyncProtocol.ScaleEntry(charId, 1.25f),
            new SyncProtocol.ScaleEntry(CharacterId.Compute(99), 0.5f),
        };
        ulong seq = 3;
        var broadcast = SyncProtocol.SealBroadcast(key, 7, ref seq, entries);

        var many = Enumerable.Range(0, SyncProtocol.MaxEntriesPerChunk + 1)
            .Select(i => new SyncProtocol.ScaleEntry((ulong)(1000 + i), 0.25f))
            .ToArray();
        ulong manySeq = 20;
        var chunks = SyncProtocol.SealBroadcast(key, 8, ref manySeq, many);

        var tampered = publish.ToArray();
        tampered[^1] ^= 0x01;

        var doc = new
        {
            characterId = new { contentId = contentId.ToString(), charId = charId.ToString() },
            publish = new
            {
                key = Hex.Encode(key),
                sessionId = 0x01020304,
                seq = 1,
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
            chunked = new
            {
                key = Hex.Encode(key),
                sessionId = 8,
                seq = 20,
                count = many.Length,
                datagrams = chunks.Select(static d => Hex.Encode(d)).ToArray(),
            },
            tamperedPublish = Hex.Encode(tampered),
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
        Assert.True(SyncProtocol.TryOpenPublish(key, datagram, out _, out _, out var id, out var scale));
        Assert.Equal(ulong.Parse(publish.GetProperty("charId").GetString()!), id);
        Assert.Equal(1.25f, scale);

        var tampered = Hex.Decode(root.GetProperty("tamperedPublish").GetString()!);
        Assert.False(SyncProtocol.TryOpenPublish(key, tampered, out _, out _, out _, out _));
    }
}
