using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SizeChange.Sync;

public sealed class SyncApiException : Exception
{
    public int Status { get; }
    public string Code { get; }

    public SyncApiException(int status, string code, string message) : base(message)
    {
        Status = status;
        Code = code;
    }
}

public sealed record SyncSession(uint Id, byte[] Key, long ExpiresAt, int UdpPort)
{
    public bool ExpiresSoon => DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= ExpiresAt - 300;

    /// <summary>Next publish sequence for this session. It must keep climbing if the socket restarts.</summary>
    public ulong NextSeq = 1;
}

public readonly record struct ClaimResult(bool Owned, bool Verified);

public readonly record struct OwnedCharacter(ulong CharId, bool Verified);

public readonly record struct PairInfo(string Code, bool Mutual, bool PausedByMe, bool PausedByThem, bool Online, ulong CharId = 0);

public readonly record struct PairRequest(string Id, string Name, string World);

public readonly record struct PairList(string PairCode, PairInfo[] Pairs, PairRequest[] Requests);

public readonly record struct ReclaimChallenge(string Id, string Code, long ExpiresAt);

public sealed class SyncApi : IDisposable
{
    private readonly HttpClient http;

    public SyncApi(string baseUrl, string udpHost)
    {
        http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(20),
        };
        UdpHost = udpHost;
    }

    public string UdpHost { get; }

    public void Dispose() => http.Dispose();

    public Task<byte[]> CreateSecret(CancellationToken cancel) =>
        Post(null, "v2/secrets", "{}", cancel, root => Hex.Decode(Required(root, "secret")));

    public Task<SyncSession> CreateSession(byte[] secret, CancellationToken cancel) =>
        Post(secret, "v2/sessions", "{\"protocol\":3}", cancel, root => new SyncSession(
            root.GetProperty("sessionId").GetUInt32(),
            Hex.Decode(Required(root, "sessionKey")),
            root.GetProperty("expiresAt").GetInt64(),
            root.GetProperty("udpPort").GetInt32()));

    public async Task<ClaimResult> Claim(byte[] secret, uint sessionId, ulong charId, CancellationToken cancel)
    {
        try
        {
            return await Post(secret, "v2/characters/claim", Body(sessionId, charId), cancel, root =>
                new ClaimResult(true, root.TryGetProperty("verified", out var v) && v.GetBoolean())).ConfigureAwait(false);
        }
        catch (SyncApiException ex) when (ex.Status == 409 && ex.Code == "in_use")
        {
            return new ClaimResult(false, false);
        }
    }

    public Task Release(byte[] secret, uint sessionId, ulong charId, CancellationToken cancel) =>
        Send(secret, HttpMethod.Delete, "v2/characters/" + charId, Body(sessionId, charId), cancel, _ => true);

    public Task<ReclaimChallenge> StartReclaim(byte[] secret, uint sessionId, ulong charId, string name, string world, CancellationToken cancel)
    {
        var payload = JsonSerializer.Serialize(new
        {
            sessionId,
            charId = charId.ToString(),
            name,
            homeWorld = world,
        });
        return Post(secret, "v2/reclaims", payload, cancel, root => new ReclaimChallenge(
            Required(root, "reclaimId"),
            Required(root, "code"),
            root.GetProperty("expiresAt").GetInt64()));
    }

    public Task VerifyReclaim(byte[] secret, string reclaimId, CancellationToken cancel) =>
        Post(secret, "v2/reclaims/" + reclaimId + "/verify", "{}", cancel, _ => true);

    public Task<PairList> GetPairs(byte[] secret, CancellationToken cancel) =>
        Send(secret, HttpMethod.Get, "v2/pairs", "", cancel, ReadPairs);

    public Task AddPair(byte[] secret, string pairCode, CancellationToken cancel) =>
        Post(secret, "v2/pairs", JsonSerializer.Serialize(new { pairCode }), cancel, _ => true);

    public Task RequestPair(byte[] secret, ulong charId, string name, string world, CancellationToken cancel)
    {
        var payload = JsonSerializer.Serialize(new { charId = charId.ToString(), name, world });
        return Post(secret, "v2/pairs/requests", payload, cancel, _ => true);
    }

    public Task AcceptRequest(byte[] secret, string id, CancellationToken cancel) =>
        Post(secret, "v2/pairs/requests/" + Uri.EscapeDataString(id) + "/accept", "{}", cancel, _ => true);

    public Task DeclineRequest(byte[] secret, string id, CancellationToken cancel) =>
        Post(secret, "v2/pairs/requests/" + Uri.EscapeDataString(id) + "/decline", "{}", cancel, _ => true);

    public Task RemovePair(byte[] secret, string pairCode, CancellationToken cancel) =>
        Send(secret, HttpMethod.Delete, "v2/pairs/" + Uri.EscapeDataString(pairCode), "", cancel, _ => true);

    public Task SetPaused(byte[] secret, string pairCode, bool paused, CancellationToken cancel) =>
        Post(secret, "v2/pairs/" + Uri.EscapeDataString(pairCode) + "/pause", JsonSerializer.Serialize(new { paused }), cancel, _ => true);

    public Task<byte[]> Rotate(byte[] secret, CancellationToken cancel) =>
        Post(secret, "v2/secrets/rotate", "{}", cancel, root => Hex.Decode(Required(root, "secret")));

    public async Task<OwnedCharacter[]> ListCharacters(byte[] secret, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "v2/characters");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Hex.Encode(secret));
        using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw Error((int)response.StatusCode, body);

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        if (!doc.RootElement.TryGetProperty("characters", out var list) || list.ValueKind != JsonValueKind.Array)
            return [];

        var rows = new List<OwnedCharacter>();
        foreach (var item in list.EnumerateArray())
        {
            var idText = item.GetProperty("charId").GetString();
            if (!ulong.TryParse(idText, out var id))
                continue;
            var verified = item.TryGetProperty("verified", out var flag) && flag.ValueKind == JsonValueKind.True;
            rows.Add(new OwnedCharacter(id, verified));
        }
        return rows.ToArray();
    }

    private static PairList ReadPairs(JsonElement root)
    {
        var code = root.TryGetProperty("pairCode", out var own) ? own.GetString() ?? "" : "";
        var rows = new List<PairInfo>();
        if (root.TryGetProperty("pairs", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                var pairCode = item.GetProperty("pairCode").GetString();
                if (string.IsNullOrEmpty(pairCode))
                    continue;
                ulong charId = 0;
                if (item.TryGetProperty("charId", out var idValue) && idValue.ValueKind == JsonValueKind.String)
                    ulong.TryParse(idValue.GetString(), out charId);
                rows.Add(new PairInfo(
                    pairCode,
                    Flag(item, "mutual"),
                    Flag(item, "pausedByMe"),
                    Flag(item, "pausedByThem"),
                    Flag(item, "online"),
                    charId));
            }
        }
        var requests = new List<PairRequest>();
        if (root.TryGetProperty("requests", out var incoming) && incoming.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in incoming.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idValue) ? idValue.GetString() : null;
                if (string.IsNullOrEmpty(id))
                    continue;
                var name = item.TryGetProperty("name", out var nameValue) ? nameValue.GetString() ?? "" : "";
                var world = item.TryGetProperty("world", out var worldValue) ? worldValue.GetString() ?? "" : "";
                requests.Add(new PairRequest(id, name, world));
            }
        }
        return new PairList(code, rows.ToArray(), requests.ToArray());
    }

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private Task<T> Post<T>(byte[]? secret, string path, string json, CancellationToken cancel, Func<JsonElement, T> read) =>
        Send(secret, HttpMethod.Post, path, json, cancel, read);

    private async Task<T> Send<T>(byte[]? secret, HttpMethod method, string path, string json, CancellationToken cancel, Func<JsonElement, T> read)
    {
        using var request = new HttpRequestMessage(method, path);
        if (method != HttpMethod.Get)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (secret != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Hex.Encode(secret));

        using var response = await http.SendAsync(request, cancel).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw Error((int)response.StatusCode, body);

        if (response.StatusCode == System.Net.HttpStatusCode.NoContent || string.IsNullOrWhiteSpace(body))
            return read(default);

        using var doc = JsonDocument.Parse(body);
        return read(doc.RootElement);
    }

    private static string Body(uint sessionId, ulong charId) =>
        JsonSerializer.Serialize(new { sessionId, charId = charId.ToString() });

    private static string Required(JsonElement root, string name)
    {
        var text = root.GetProperty(name).GetString();
        if (string.IsNullOrEmpty(text))
            throw new SyncApiException(200, "bad_response", "Server response was missing " + name + ".");
        return text;
    }

    private static SyncApiException Error(int status, string body)
    {
        var code = "http_" + status;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.GetString() is { Length: > 0 } text)
                code = text;
        }
        catch (JsonException)
        {
        }

        var message = code switch
        {
            "in_use" => "This character is already in use.",
            "not_found" => "That code expired. Get a new code.",
            "code_not_found" => "The code was not on that character's Lodestone profile.",
            "lodestone_not_found" => "Could not find that character on Lodestone. Check the name and home world.",
            "lodestone_mismatch" => "This character is already verified to a different Lodestone profile.",
            "lodestone_unavailable" => "Lodestone could not be reached. Try again in a moment.",
            "rate_limited" => "Too many attempts. Wait a few minutes and try again.",
            "unauthorized" => "That account ID was rejected. Import the account ID from your other PC, or rotate it there.",
            "not_owner" => "The sync session expired. Try again.",
            "upgrade_required" => "Update Size Change Revamped to keep syncing.",
            "pair_not_found" => "There is no account with that pair code.",
            "pair_self" => "That is your own pair code.",
            "pair_limit" => "This account already has 200 pairs.",
            "request_not_found" => "That pair request is no longer there.",
            _ => "Sync server returned " + code + ".",
        };
        return new SyncApiException(status, code, message);
    }
}
