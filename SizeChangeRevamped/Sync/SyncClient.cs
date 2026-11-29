using System;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading;

namespace SizeChange.Sync;

public enum SyncStatus
{
    Off,
    NeedSecret,
    Connecting,
    Claiming,
    InUse,
    Reclaiming,
    Verifying,
    Live,
}

public sealed class SyncClient : IDisposable
{
    private const int FrameMs = 33;
    private const int SilentSessionSeconds = 5;
    private readonly SyncApi api;
    private readonly SyncSecretStore store;
    private readonly Action<string> log;
    private readonly CancellationTokenSource cancel = new();
    private readonly object gate = new();
    private readonly object liveGate = new();
    private readonly Thread pump;

    private volatile bool running = true;
    private volatile bool enabled;
    private volatile bool live;

    private ulong contentId;
    private string name = "";
    private string world = "";
    private float scale;
    private byte[]? secret;
    private SyncSession? session;
    private ulong claimedChar;
    private ulong blockedChar;
    private string? reclaimId;
    private bool rotateRequested;
    private bool reclaimRequested;
    private bool verifyRequested;
    private bool releaseRequested;
    private bool retryRequested;
    private string? importHex;
    private bool secretRejected;
    private long lastBroadcastUnix;
    private OwnedCharacter[] owned = [];
    private bool ownedDirty = true;
    private bool listVisible;
    private long lastOwnedFetch;

    private UdpClient? udp;
    private Thread? sendThread;
    private Thread? recvThread;

    public SyncClient(string apiBase, string configDirectory, Action<string> log)
    {
        var uri = new Uri(apiBase.TrimEnd('/') + "/");
        api = new SyncApi(uri.GetLeftPart(UriPartial.Authority), uri.Host);
        store = new SyncSecretStore(configDirectory);
        this.log = log;
        secret = store.Load();
        pump = new Thread(Pump) { IsBackground = true, Name = "SizeChange.Sync" };
        pump.Start();
    }

    public ConcurrentQueue<SyncProtocol.ScaleEntry[]> Updates { get; } = new();

    public SyncStatus Status { get; private set; } = SyncStatus.Off;
    public string LastError { get; private set; } = "";
    public string? PendingCode { get; private set; }
    public bool HasSecret => secret != null;

    public ulong LocalCharId
    {
        get
        {
            lock (gate)
                return contentId == 0 ? 0 : CharacterId.FromContentId(contentId);
        }
    }

    public OwnedCharacter[] OwnedSnapshot()
    {
        lock (gate) return (OwnedCharacter[])owned.Clone();
    }

    public void NotifyOwnedListVisible()
    {
        lock (gate) listVisible = true;
    }

    public void SetEnabled(bool on)
    {
        enabled = on;
        if (!on)
        {
            while (Updates.TryDequeue(out _)) { }
        }
    }

    public void SetLocal(ulong contentId, string name, string world, float scale)
    {
        lock (gate)
        {
            this.contentId = contentId;
            this.name = name ?? "";
            this.world = world ?? "";
            this.scale = scale;
        }
    }

    public void NotifyLoggedOut()
    {
        lock (gate)
        {
            contentId = 0;
            name = "";
            world = "";
        }
    }

    public void CopySecretToClipboard(Action<string> setClipboard)
    {
        var current = secret ?? store.Load();
        if (current == null)
            return;
        setClipboard(Hex.Encode(current));
    }

    public void RequestImport(string hex) { lock (gate) importHex = hex; }
    public void RequestRotate() { lock (gate) rotateRequested = true; }
    public void RequestReclaim() { lock (gate) reclaimRequested = true; }
    public void RequestVerify() { lock (gate) verifyRequested = true; }
    public void RequestRelease() { lock (gate) releaseRequested = true; }
    public void RequestRetry() { lock (gate) retryRequested = true; }

    public void Dispose()
    {
        running = false;
        cancel.Cancel();
        StopLive();
        pump.Join(2000);
        api.Dispose();
        cancel.Dispose();
    }

    private void Pump()
    {
        while (running)
        {
            var delay = 250;
            try
            {
                Step();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                SetError(ex.Message);
                log("Sync: " + ex.Message);
                delay = 3000;
            }

            if (running)
                Thread.Sleep(delay);
        }
    }

    private void Step()
    {
        HandleCommands();

        ulong cid;
        lock (gate) cid = contentId;
        if (!enabled || cid == 0)
        {
            StopLive();
            SetStatus(SyncStatus.Off);
            return;
        }

        var charId = CharacterId.FromContentId(cid);
        if (secret == null)
        {
            SetStatus(SyncStatus.NeedSecret);
            var created = api.CreateSecret(cancel.Token).GetAwaiter().GetResult();
            store.Save(created);
            lock (gate) secret = created;
            secretRejected = false;
            SetError("");
        }

        MaybeRefreshOwned();

        if (SessionIsSilent())
        {
            DropDeadSession();
            return;
        }

        var current = session;
        if (current == null || current.ExpiresSoon)
        {
            if (secretRejected)
            {
                StopLive();
                SetStatus(SyncStatus.NeedSecret);
                return;
            }

            StopLive();
            SetStatus(SyncStatus.Connecting);
            byte[]? secretSnap;
            lock (gate) secretSnap = secret;
            try
            {
                current = api.CreateSession(secretSnap!, cancel.Token).GetAwaiter().GetResult();
            }
            catch (SyncApiException ex) when (ex.Code == "unauthorized")
            {
                secretRejected = true;
                StopLive();
                SetStatus(SyncStatus.NeedSecret);
                SetError(ex.Message);
                log("Sync: " + ex.Message);
                return;
            }
            lock (gate)
            {
                session = current;
                claimedChar = 0;
            }
            secretRejected = false;
            SetError("");
        }

        ulong claimed;
        ulong blocked;
        string? reclaim;
        lock (gate)
        {
            claimed = claimedChar;
            blocked = blockedChar;
            reclaim = reclaimId;
        }

        if (blocked == charId && claimed != charId)
        {
            StopLive();
            SetStatus(reclaim != null ? SyncStatus.Reclaiming : SyncStatus.InUse);
            return;
        }

        if (claimed != charId)
        {
            SetStatus(SyncStatus.Claiming);
            byte[]? secretSnap;
            uint sessionId;
            lock (gate)
            {
                secretSnap = secret;
                sessionId = session!.Id;
            }
            var result = api.Claim(secretSnap!, sessionId, charId, cancel.Token).GetAwaiter().GetResult();
            if (!result.Owned)
            {
                lock (gate) blockedChar = charId;
                StopLive();
                SetStatus(SyncStatus.InUse);
                SetError("This character is already in use.");
                return;
            }

            lock (gate)
            {
                claimedChar = charId;
                blockedChar = 0;
            }
            MarkOwnedDirty();
            SetError("");
        }

        StartLive();
        SetStatus(SyncStatus.Live);
    }

    private void HandleCommands()
    {
        string? import;
        bool rotate;
        bool reclaim;
        bool verify;
        bool release;
        bool retry;
        lock (gate)
        {
            import = importHex;
            importHex = null;
            rotate = rotateRequested;
            rotateRequested = false;
            reclaim = reclaimRequested;
            reclaimRequested = false;
            verify = verifyRequested;
            verifyRequested = false;
            release = releaseRequested;
            releaseRequested = false;
            retry = retryRequested;
            retryRequested = false;
        }

        if (retry)
        {
            lock (gate)
            {
                blockedChar = 0;
                claimedChar = 0;
            }
        }

        if (import != null)
        {
            if (!Hex.TryDecode(import, SyncSecretStore.SecretSize, out var bytes))
            {
                SetError("That account ID is not 32 bytes of hex.");
            }
            else
            {
                store.Save(bytes);
                StopLive();
                lock (gate)
                {
                    secret = bytes;
                    session = null;
                    claimedChar = 0;
                    blockedChar = 0;
                    reclaimId = null;
                    PendingCode = null;
                }
                secretRejected = false;
                MarkOwnedDirty();
                SetError("");
            }
        }

        if (rotate)
            RunCommand(SyncStatus.Connecting, () =>
            {
                byte[]? secretSnap;
                lock (gate) secretSnap = secret;
                if (secretSnap == null)
                    throw new SyncApiException(0, "no_secret", "There is no account ID to rotate yet.");
                var next = api.Rotate(secretSnap, cancel.Token).GetAwaiter().GetResult();
                store.Save(next);
                StopLive();
                lock (gate)
                {
                    secret = next;
                    session = null;
                    claimedChar = 0;
                    blockedChar = 0;
                    reclaimId = null;
                    PendingCode = null;
                }
                secretRejected = false;
                MarkOwnedDirty();
            });

        if (release)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                SyncSession? sessionSnap;
                ulong cid;
                lock (gate)
                {
                    secretSnap = secret;
                    sessionSnap = session;
                    cid = contentId;
                }
                if (secretSnap == null || sessionSnap == null || cid == 0)
                    return;
                var charId = CharacterId.FromContentId(cid);
                api.Release(secretSnap, sessionSnap.Id, charId, cancel.Token).GetAwaiter().GetResult();
                StopLive();
                lock (gate)
                {
                    claimedChar = 0;
                    blockedChar = 0;
                }
                MarkOwnedDirty();
            });

        if (reclaim)
            RunCommand(SyncStatus.Reclaiming, () =>
            {
                byte[]? secretSnap;
                SyncSession? sessionSnap;
                ulong cid;
                string charName;
                string home;
                lock (gate)
                {
                    secretSnap = secret;
                    sessionSnap = session;
                    cid = contentId;
                    charName = name;
                    home = world;
                }
                if (secretSnap == null || sessionSnap == null || cid == 0)
                    throw new SyncApiException(0, "not_ready", "Log in on the character, then try again.");
                if (string.IsNullOrWhiteSpace(charName) || string.IsNullOrWhiteSpace(home))
                    throw new SyncApiException(0, "not_ready", "The character name or home world was not available yet.");

                var challenge = api.StartReclaim(secretSnap, sessionSnap.Id, CharacterId.FromContentId(cid), charName, home, cancel.Token)
                    .GetAwaiter().GetResult();
                lock (gate)
                {
                    reclaimId = challenge.Id;
                    PendingCode = challenge.Code;
                    var target = CharacterId.FromContentId(cid);
                    if (claimedChar != target)
                        blockedChar = target;
                }
                SetStatus(SyncStatus.Reclaiming);
            });

        if (verify)
            RunCommand(SyncStatus.Verifying, () =>
            {
                byte[]? secretSnap;
                string? id;
                lock (gate)
                {
                    secretSnap = secret;
                    id = reclaimId;
                }
                if (secretSnap == null || string.IsNullOrEmpty(id))
                    throw new SyncApiException(0, "no_code", "Get a Lodestone code first.");
                SetStatus(SyncStatus.Verifying);
                api.VerifyReclaim(secretSnap, id, cancel.Token).GetAwaiter().GetResult();
                lock (gate)
                {
                    claimedChar = 0;
                    blockedChar = 0;
                    reclaimId = null;
                    PendingCode = null;
                }
                MarkOwnedDirty();
                SetError("");
            });
    }

    private void RunCommand(SyncStatus during, Action action)
    {
        try
        {
            SetStatus(during);
            action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetError(ex.Message);
            log("Sync: " + ex.Message);
        }
    }

    private void StartLive()
    {
        SyncSession? sessionSnap;
        lock (gate) sessionSnap = session;
        if (sessionSnap == null)
            return;

        var key = sessionSnap.Key;
        var port = sessionSnap.UdpPort;
        UdpClient client;
        lock (liveGate)
        {
            if (live)
                return;
            client = new UdpClient();
            client.Connect(api.UdpHost, port);
            client.Client.ReceiveTimeout = 1000;
            udp = client;
            live = true;
            NoteBroadcast();
            sendThread = new Thread(() => SendLoop(client, sessionSnap)) { IsBackground = true, Name = "SizeChange.Sync.Send" };
            recvThread = new Thread(() => ReceiveLoop(client, key)) { IsBackground = true, Name = "SizeChange.Sync.Recv" };
            sendThread.Start();
            recvThread.Start();
        }
    }

    private void StopLive()
    {
        UdpClient? client;
        Thread? send;
        Thread? recv;
        lock (liveGate)
        {
            if (!live && udp == null)
                return;
            live = false;
            client = udp;
            send = sendThread;
            recv = recvThread;
            udp = null;
            sendThread = null;
            recvThread = null;
        }

        try { client?.Close(); } catch (SocketException) { }
        if (send != null && send != Thread.CurrentThread) send.Join(1000);
        if (recv != null && recv != Thread.CurrentThread) recv.Join(1000);
        client?.Dispose();
    }

    private void SendLoop(UdpClient client, SyncSession sessionSnap)
    {
        while (live && running)
        {
            try
            {
                ulong cid;
                float currentScale;
                lock (gate)
                {
                    cid = contentId;
                    currentScale = scale;
                }
                if (cid != 0)
                {
                    var seq = sessionSnap.NextSeq++;
                    var packet = SyncProtocol.SealPublish(sessionSnap.Key, sessionSnap.Id, seq, CharacterId.FromContentId(cid), currentScale);
                    client.Send(packet, packet.Length);
                }

                Thread.Sleep(FrameMs);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (!live) break;
            }
        }
    }

    private void ReceiveLoop(UdpClient client, byte[] key)
    {
        while (live && running)
        {
            try
            {
                var packet = client.Receive(ref remoteEndPoint);
                if (!SyncProtocol.TryOpenBroadcast(key, packet, out var chunk))
                    continue;
                NoteBroadcast();
                if (chunk.Entries.Length > 0)
                    Updates.Enqueue(chunk.Entries);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (!live) break;
            }
        }
    }

    private System.Net.IPEndPoint remoteEndPoint = new(System.Net.IPAddress.Any, 0);

    private void MarkOwnedDirty()
    {
        ownedDirty = true;
        lastOwnedFetch = 0;
    }

    private void MaybeRefreshOwned()
    {
        byte[]? secretSnap;
        bool dirty;
        bool visible;
        lock (gate)
        {
            if (secret == null || secretRejected)
                return;
            secretSnap = secret;
            dirty = ownedDirty;
            visible = listVisible;
        }
        if (!dirty && !visible)
            return;
        var now = UnixNow();
        if (!dirty && now - lastOwnedFetch < 30)
        {
            lock (gate) listVisible = false;
            return;
        }

        try
        {
            var rows = api.ListCharacters(secretSnap!, cancel.Token).GetAwaiter().GetResult();
            lock (gate)
            {
                owned = rows;
                ownedDirty = false;
                listVisible = false;
                lastOwnedFetch = now;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lock (gate)
            {
                listVisible = false;
                lastOwnedFetch = now;
            }
            log("Sync: " + ex.Message);
        }
    }

    private bool SessionIsSilent()
    {
        if (!live) return false;
        return UnixNow() - Interlocked.Read(ref lastBroadcastUnix) >= SilentSessionSeconds;
    }

    private void DropDeadSession()
    {
        StopLive();
        lock (gate)
        {
            session = null;
            claimedChar = 0;
        }
        SetStatus(SyncStatus.Connecting);
    }

    private void NoteBroadcast() => Interlocked.Exchange(ref lastBroadcastUnix, UnixNow());

    private static long UnixNow() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private void SetStatus(SyncStatus status)
    {
        lock (gate) Status = status;
    }

    private void SetError(string message)
    {
        lock (gate) LastError = message;
    }
}
