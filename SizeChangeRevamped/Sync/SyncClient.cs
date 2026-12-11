using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

public enum SyncPushKind
{
    Snapshot,
    Delta,
}

public readonly record struct SyncPush(SyncPushKind Kind, SyncProtocol.ScaleEntry[] Entries);

public sealed class SyncClient : IDisposable
{
    private const int MinSendMs = 50;
    private const int KeepaliveMs = 10_000;
    private const float SendEpsilon = 0.0001f;
    private const int SilentSessionSeconds = 25;
    private readonly SyncApi api;
    private readonly SyncSecretStore store;
    private readonly Action<string> log;
    private readonly CancellationTokenSource cancel = new();
    private readonly ManualResetEventSlim wake = new(false);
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
    private bool ownedFailed;
    private bool listVisible;
    private long lastOwnedFetch;
    private bool helloPending;
    private long lastSendMs;
    private float sentScale = float.NaN;
    private int noticeMutual;
    private long noticeSince;
    private string? addPairCode;
    private string? removePairCode;
    private string? pauseCode;
    private bool pauseValue;
    private bool pauseRequested;
    private PairInfo[] pairs = [];
    private PairRequest[] requests = [];
    private readonly HashSet<string> seenRequests = new();
    private string pairCode = "";
    private bool pairsDirty = true;
    private bool pairsFailed;
    private bool pairsVisible;
    private long lastPairsFetch;
    private bool requestPairPending;
    private ulong requestCharId;
    private string requestName = "";
    private string requestWorld = "";
    private string? acceptRequestId;
    private string? declineRequestId;
    private readonly Dictionary<byte, SyncProtocol.ScaleEntry[]> snapshotParts = new();
    private byte snapshotCount;
    private ulong snapshotSeq;

    private UdpClient? udp;
    private Thread? sendThread;
    private Thread? recvThread;

    public SyncClient(string apiBase, string configDirectory, Action<string> log, string secretFileName = SyncSecretStore.DefaultFileName)
    {
        var uri = new Uri(apiBase.TrimEnd('/') + "/");
        api = new SyncApi(uri.GetLeftPart(UriPartial.Authority), uri.Host);
        store = new SyncSecretStore(configDirectory, secretFileName);
        this.log = log;
        secret = store.Load();
        pump = new Thread(Pump) { IsBackground = true, Name = "SizeChange.Sync" };
        pump.Start();
    }

    public ConcurrentQueue<SyncPush> Updates { get; } = new();
    public ConcurrentQueue<SyncProtocol.Action> Actions { get; } = new();
    private readonly ConcurrentQueue<SyncProtocol.Action> outgoingActions = new();
    private ulong seenSeq;

    public SyncStatus Status { get; private set; } = SyncStatus.Off;
    public string LastError { get; private set; } = "";
    public string PairNotice { get; private set; } = "";
    public ConcurrentQueue<PairRequest> NewRequests { get; } = new();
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

    public string PairCode
    {
        get { lock (gate) return pairCode; }
    }

    public PairInfo[] PairsSnapshot()
    {
        lock (gate) return (PairInfo[])pairs.Clone();
    }

    public PairRequest[] RequestsSnapshot()
    {
        lock (gate) return (PairRequest[])requests.Clone();
    }

    public void NotifyPairsVisible()
    {
        lock (gate) pairsVisible = true;
    }

    public void RequestAddPair(string code) { lock (gate) addPairCode = code; }
    public void RequestRemovePair(string code) { lock (gate) removePairCode = code; }

    public void RequestPairWith(ulong contentId, string name, string world)
    {
        if (contentId == 0)
            return;
        lock (gate)
        {
            requestCharId = CharacterId.FromContentId(contentId);
            requestName = name ?? "";
            requestWorld = world ?? "";
            requestPairPending = true;
        }
    }

    public void RequestAccept(string id) { lock (gate) acceptRequestId = id; }
    public void RequestDecline(string id) { lock (gate) declineRequestId = id; }

    public void RequestPause(string code, bool paused)
    {
        lock (gate)
        {
            pauseCode = code;
            pauseValue = paused;
            pauseRequested = true;
        }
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
        var changed = false;
        lock (gate)
        {
            if (this.contentId != contentId)
                helloPending = true;
            changed = this.contentId != contentId || float.IsNaN(sentScale) || MathF.Abs(scale - sentScale) > SendEpsilon;
            this.contentId = contentId;
            this.name = name ?? "";
            this.world = world ?? "";
            this.scale = scale;
        }
        if (changed)
            wake.Set();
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

    public void SendAction(uint requestId, ulong fromChar, ulong toChar, byte kind, byte reason, float amount, string name = "")
    {
        outgoingActions.Enqueue(new SyncProtocol.Action(requestId, fromChar, toChar, kind, reason, amount, name));
        wake.Set();
    }

    public void Dispose()
    {
        running = false;
        cancel.Cancel();
        wake.Set();
        StopLive();
        pump.Join(2000);
        api.Dispose();
        wake.Dispose();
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
        MaybeRefreshPairs();

        if (SessionIsSilent())
        {
            DropDeadSession();
            return;
        }

        if (session == null || session.ExpiresSoon)
        {
            if (secretRejected)
            {
                StopLive();
                SetStatus(SyncStatus.NeedSecret);
                return;
            }

            try
            {
                OpenSession();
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
            lock (gate) secretSnap = secret;
            var result = WithSession(open => api.Claim(secretSnap!, open.Id, charId, cancel.Token).GetAwaiter().GetResult());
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
        string? addPair;
        string? removePair;
        string? pause;
        bool pauseOn;
        bool sendRequest;
        ulong requestChar;
        string requestNameSnap;
        string requestWorldSnap;
        string? acceptId;
        string? declineId;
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
            addPair = addPairCode;
            addPairCode = null;
            removePair = removePairCode;
            removePairCode = null;
            pause = pauseRequested ? pauseCode : null;
            pauseOn = pauseValue;
            pauseRequested = false;
            sendRequest = requestPairPending;
            requestPairPending = false;
            requestChar = requestCharId;
            requestNameSnap = requestName;
            requestWorldSnap = requestWorld;
            acceptId = acceptRequestId;
            acceptRequestId = null;
            declineId = declineRequestId;
            declineRequestId = null;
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
                MarkPairsDirty();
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
                MarkPairsDirty();
            });

        if (release)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                ulong cid;
                lock (gate)
                {
                    secretSnap = secret;
                    cid = contentId;
                }
                if (secretSnap == null || cid == 0)
                    return;
                var charId = CharacterId.FromContentId(cid);
                WithSession(open =>
                {
                    api.Release(secretSnap, open.Id, charId, cancel.Token).GetAwaiter().GetResult();
                    return true;
                });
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
                ulong cid;
                string charName;
                string home;
                lock (gate)
                {
                    secretSnap = secret;
                    cid = contentId;
                    charName = name;
                    home = world;
                }
                if (secretSnap == null || cid == 0)
                    throw new SyncApiException(0, "not_ready", "Log in on the character, then try again.");
                if (string.IsNullOrWhiteSpace(charName) || string.IsNullOrWhiteSpace(home))
                    throw new SyncApiException(0, "not_ready", "The character name or home world was not available yet.");

                var challenge = WithSession(open => api.StartReclaim(secretSnap, open.Id, CharacterId.FromContentId(cid), charName, home, cancel.Token)
                    .GetAwaiter().GetResult());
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
                try
                {
                    api.VerifyReclaim(secretSnap, id, cancel.Token).GetAwaiter().GetResult();
                }
                catch (SyncApiException ex) when (ex.Code == "not_found")
                {
                    lock (gate)
                    {
                        reclaimId = null;
                        PendingCode = null;
                    }
                    throw;
                }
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

        if (addPair != null)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                lock (gate) secretSnap = secret;
                if (secretSnap == null)
                    return;
                api.AddPair(secretSnap, addPair.Trim(), cancel.Token).GetAwaiter().GetResult();
                MarkPairsDirty();
                SetError("");
            });

        if (removePair != null)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                lock (gate) secretSnap = secret;
                if (secretSnap == null)
                    return;
                api.RemovePair(secretSnap, removePair, cancel.Token).GetAwaiter().GetResult();
                MarkPairsDirty();
                SetError("");
            });

        if (pause != null)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                lock (gate) secretSnap = secret;
                if (secretSnap == null)
                    return;
                api.SetPaused(secretSnap, pause, pauseOn, cancel.Token).GetAwaiter().GetResult();
                MarkPairsDirty();
                SetError("");
            });

        if (sendRequest)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                lock (gate)
                {
                    secretSnap = secret;
                    PairNotice = "";
                }
                if (secretSnap == null || requestChar == 0)
                    throw new SyncApiException(0, "not_ready", "Log in on the character, then try again.");
                api.RequestPair(secretSnap, requestChar, requestNameSnap, requestWorldSnap, cancel.Token).GetAwaiter().GetResult();
                lock (gate)
                {
                    var mutual = 0;
                    foreach (var row in pairs)
                        if (row.Mutual) mutual++;
                    noticeMutual = mutual;
                    noticeSince = UnixNow();
                    PairNotice = "Request sent. They need to accept it in their Sync tab.";
                }
                MarkPairsDirty();
                SetError("");
            });

        if (acceptId != null)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                lock (gate) secretSnap = secret;
                if (secretSnap == null)
                    return;
                api.AcceptRequest(secretSnap, acceptId, cancel.Token).GetAwaiter().GetResult();
                MarkPairsDirty();
                SetError("");
            });

        if (declineId != null)
            RunCommand(Status, () =>
            {
                byte[]? secretSnap;
                lock (gate) secretSnap = secret;
                if (secretSnap == null)
                    return;
                api.DeclineRequest(secretSnap, declineId, cancel.Token).GetAwaiter().GetResult();
                MarkPairsDirty();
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
            lock (gate)
            {
                helloPending = true;
                sentScale = float.NaN;
            }
            ClearSnapshot();
            seenSeq = 0;
            outgoingActions.Clear();
            wake.Set();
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
            wake.Set();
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
                wake.Wait(TimeSpan.FromMilliseconds(KeepaliveMs));
                wake.Reset();
                if (!live || !running)
                    break;

                while (outgoingActions.TryDequeue(out var action))
                {
                    var wait = Environment.TickCount64 - Interlocked.Read(ref lastSendMs);
                    if (wait < MinSendMs)
                        Thread.Sleep((int)(MinSendMs - wait));
                    if (!live || !running)
                        break;
                    var actionSeq = sessionSnap.NextSeq++;
                    var actionPacket = SyncProtocol.SealAction(sessionSnap.Key, sessionSnap.Id, actionSeq, action, SyncProtocol.DirectionClientToServer);
                    client.Send(actionPacket, actionPacket.Length);
                    Interlocked.Exchange(ref lastSendMs, Environment.TickCount64);
                }
                if (!live || !running)
                    break;

                var elapsed = Environment.TickCount64 - Interlocked.Read(ref lastSendMs);
                if (elapsed < MinSendMs)
                    Thread.Sleep((int)(MinSendMs - elapsed));

                ulong cid;
                float currentScale;
                bool hello;
                float previous;
                lock (gate)
                {
                    cid = contentId;
                    currentScale = scale;
                    hello = helloPending;
                    previous = sentScale;
                }
                if (cid == 0)
                    continue;

                var changed = float.IsNaN(previous) || MathF.Abs(currentScale - previous) > SendEpsilon;
                var due = Environment.TickCount64 - Interlocked.Read(ref lastSendMs) >= KeepaliveMs;
                if (!hello && !changed && !due)
                    continue;

                var flags = (byte)((hello || due) ? SyncProtocol.FlagHello : 0);
                var seq = sessionSnap.NextSeq++;
                var packet = SyncProtocol.SealUpdate(sessionSnap.Key, sessionSnap.Id, seq, CharacterId.FromContentId(cid), currentScale, flags);
                client.Send(packet, packet.Length);
                Interlocked.Exchange(ref lastSendMs, Environment.TickCount64);
                lock (gate)
                {
                    sentScale = currentScale;
                    if (hello || due)
                        helloPending = false;
                }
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
                if (SyncProtocol.TryOpenScales(key, packet, SyncProtocol.TypeSnapshot, out var snapshot))
                {
                    NoteBroadcast();
                    NoteSeq(snapshot.Seq);
                    AcceptSnapshot(snapshot);
                    continue;
                }
                if (SyncProtocol.TryOpenScales(key, packet, SyncProtocol.TypeDelta, out var delta))
                {
                    NoteBroadcast();
                    if (delta.Seq <= seenSeq)
                        continue;
                    NoteSeq(delta.Seq);
                    Updates.Enqueue(new SyncPush(SyncPushKind.Delta, delta.Entries));
                    continue;
                }
                if (!SyncProtocol.TryOpenAction(key, packet, SyncProtocol.DirectionServerToClient, out _, out var actionSeq, out var action))
                    continue;
                NoteBroadcast();
                NoteSeq(actionSeq);
                Actions.Enqueue(action);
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

    private void AcceptSnapshot(SyncProtocol.BroadcastChunk chunk)
    {
        lock (snapshotParts)
        {
            if (chunk.ChunkIndex == 0)
            {
                snapshotParts.Clear();
                snapshotCount = chunk.ChunkCount;
                snapshotSeq = chunk.Seq;
            }
            if (chunk.ChunkCount != snapshotCount || chunk.Seq != snapshotSeq + chunk.ChunkIndex)
                return;
            snapshotParts[chunk.ChunkIndex] = chunk.Entries;
            if (snapshotParts.Count != snapshotCount)
                return;

            var combined = new List<SyncProtocol.ScaleEntry>();
            for (byte i = 0; i < snapshotCount; i++)
            {
                if (!snapshotParts.TryGetValue(i, out var part))
                    return;
                combined.AddRange(part);
            }
            snapshotParts.Clear();
            Updates.Enqueue(new SyncPush(SyncPushKind.Snapshot, combined.ToArray()));
        }
    }

    private void ClearSnapshot()
    {
        lock (snapshotParts) snapshotParts.Clear();
    }

    private System.Net.IPEndPoint remoteEndPoint = new(System.Net.IPAddress.Any, 0);

    private void MarkOwnedDirty()
    {
        ownedDirty = true;
        lastOwnedFetch = 0;
    }

    private void MarkPairsDirty()
    {
        pairsDirty = true;
        lastPairsFetch = 0;
    }

    private void MaybeRefreshPairs()
    {
        byte[]? secretSnap;
        bool dirty;
        bool failed;
        bool visible;
        lock (gate)
        {
            if (secret == null || secretRejected)
                return;
            secretSnap = secret;
            dirty = pairsDirty;
            failed = pairsFailed;
            visible = pairsVisible;
        }
        if (!dirty && !visible && !live)
            return;
        var now = UnixNow();
        if ((failed || !dirty) && now - lastPairsFetch < 10)
        {
            lock (gate) pairsVisible = false;
            return;
        }

        try
        {
            var listed = api.GetPairs(secretSnap!, cancel.Token).GetAwaiter().GetResult();
            lock (gate)
            {
                pairCode = listed.PairCode;
                pairs = listed.Pairs;
                var incoming = listed.Requests ?? [];
                var liveIds = new HashSet<string>();
                foreach (var row in incoming)
                {
                    liveIds.Add(row.Id);
                    if (seenRequests.Add(row.Id))
                        NewRequests.Enqueue(row);
                }
                seenRequests.RemoveWhere(id => !liveIds.Contains(id));
                requests = incoming;
                if (PairNotice.Length > 0)
                {
                    var mutual = 0;
                    foreach (var row in pairs)
                        if (row.Mutual) mutual++;
                    if (mutual > noticeMutual || now - noticeSince >= 60)
                        PairNotice = "";
                }
                pairsDirty = false;
                pairsFailed = false;
                pairsVisible = false;
                lastPairsFetch = now;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lock (gate)
            {
                pairsFailed = true;
                pairsVisible = false;
                lastPairsFetch = now;
            }
            log("Sync: " + ex.Message);
        }
    }

    private void MaybeRefreshOwned()
    {
        byte[]? secretSnap;
        bool dirty;
        bool failed;
        bool visible;
        lock (gate)
        {
            if (secret == null || secretRejected)
                return;
            secretSnap = secret;
            dirty = ownedDirty;
            failed = ownedFailed;
            visible = listVisible;
        }
        if (!dirty && !visible)
            return;
        var now = UnixNow();
        if (failed && now - lastOwnedFetch < 10)
        {
            lock (gate) listVisible = false;
            return;
        }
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
                ownedFailed = false;
                listVisible = false;
                lastOwnedFetch = now;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lock (gate)
            {
                ownedFailed = true;
                listVisible = false;
                lastOwnedFetch = now;
            }
            log("Sync: " + ex.Message);
        }
    }

    private SyncSession OpenSession()
    {
        StopLive();
        SetStatus(SyncStatus.Connecting);
        byte[] secretSnap;
        lock (gate)
        {
            if (secret == null)
                throw new SyncApiException(0, "no_secret", "There is no account ID yet.");
            secretSnap = secret;
        }
        var opened = api.CreateSession(secretSnap, cancel.Token).GetAwaiter().GetResult();
        lock (gate)
        {
            session = opened;
            claimedChar = 0;
        }
        secretRejected = false;
        SetError("");
        return opened;
    }

    /// <summary>
    /// The server drops a session that never sends UDP. Retry once with a new session
    /// so a Lodestone move, which takes longer than that, can still finish.
    /// </summary>
    private T WithSession<T>(Func<SyncSession, T> call)
    {
        var current = session ?? OpenSession();
        try
        {
            return call(current);
        }
        catch (SyncApiException ex) when (ex.Code == "not_owner")
        {
            DropDeadSession();
            return call(OpenSession());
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

    private void NoteSeq(ulong seq)
    {
        if (seq > seenSeq)
            seenSeq = seq;
    }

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
