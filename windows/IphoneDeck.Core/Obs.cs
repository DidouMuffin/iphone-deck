using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>
/// Client obs-websocket v5 (intégré à OBS 28+), en local uniquement.
/// Se connecte tout seul quand OBS est ouvert, se reconnecte après une coupure,
/// ne plante jamais si OBS est fermé. Le mot de passe n'est jamais écrit dans le journal.
/// </summary>
public sealed class ObsClient : IDisposable
{
    public const int DefaultPort = 4455;
    // Général (1), Config (2), Scènes (4), Entrées (8), Sorties (64), Éléments de scène (128)
    const int EventSubscriptions = 1 | 2 | 4 | 8 | 64 | 128;

    readonly string _host;
    readonly Func<(int Port, string? Password)> _settings;
    readonly Func<bool> _isRunning;
    readonly TimeSpan _retry;
    readonly SemaphoreSlim _sendLock = new(1, 1);
    readonly SemaphoreSlim _wake = new(0, 1);
    readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> _pending = new();
    readonly object _lock = new();
    ClientWebSocket? _ws;
    int _reqId;

    // état (sous _lock)
    bool _connected, _running, _live, _rec, _recPaused;
    long _liveMs, _recMs;
    string _scene = "";
    string? _error;
    string? _failedPassword;          // mot de passe refusé : on attend qu'il change
    List<string> _scenes = new();
    List<(long Id, string Name, bool On)> _sources = new();
    readonly Dictionary<string, (string Kind, double Mul, bool Muted)> _audio = new(StringComparer.Ordinal);
    List<string> _audioOrder = new();

    public event Action? Changed;
    public event Action<string>? Log;

    /// <param name="settings">port et mot de passe (relus à chaque connexion)</param>
    /// <param name="isRunning">OBS est-il lancé ? (évite de frapper à la porte pour rien)</param>
    public ObsClient(Func<(int Port, string? Password)> settings, Func<bool>? isRunning = null,
                     string host = "127.0.0.1", TimeSpan? retry = null)
    {
        _settings = settings;
        _isRunning = isRunning ?? (() => true);
        _host = host;
        _retry = retry ?? TimeSpan.FromSeconds(5);
    }

    public bool Connected { get { lock (_lock) return _connected; } }

    void Raise() { try { Changed?.Invoke(); } catch { } }

    /// <summary>Nouveau mot de passe ou port : on se reconnecte tout de suite.</summary>
    public void Reconnect()
    {
        lock (_lock) { _failedPassword = null; _error = null; }
        try { _ws?.Abort(); } catch { }
        try { _wake.Release(); } catch (SemaphoreFullException) { }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool running;
            try { running = _isRunning(); } catch { running = false; }
            bool changed;
            lock (_lock) { changed = running != _running; _running = running; }
            if (changed) Raise();

            var (port, password) = _settings();
            bool blocked;
            lock (_lock) blocked = _failedPassword is not null && _failedPassword == (password ?? "");
            if (running && !blocked)
            {
                try { await SessionAsync(port <= 0 ? DefaultPort : port, password ?? "", ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) when (ex is WebSocketException or IOException or TimeoutException or OperationCanceledException or ObjectDisposedException)
                { /* OBS fermé, websocket désactivé, coupure… on réessaie plus tard */ }
                catch (Exception ex) { Log?.Invoke($"OBS : {ex.Message}"); }
                Disconnected();
            }
            try { await _wake.WaitAsync(_retry, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        Disconnected();
    }

    void Disconnected()
    {
        bool was;
        lock (_lock)
        {
            was = _connected;
            _connected = false; _live = false; _rec = false; _recPaused = false;
            _sources.Clear(); _audio.Clear(); _audioOrder.Clear(); _scenes.Clear(); _scene = "";
        }
        foreach (var p in _pending.Values) p.TrySetException(new InvalidOperationException("OBS déconnecté"));
        _pending.Clear();
        if (was) { Log?.Invoke("OBS déconnecté"); Raise(); }
    }

    async Task SessionAsync(int port, string password, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.AddSubProtocol("obswebsocket.json");
        using (var cto = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cto.CancelAfter(3000);
            await ws.ConnectAsync(new Uri($"ws://{_host}:{port}"), cto.Token).ConfigureAwait(false);
        }
        _ws = ws;

        var hello = await ReceiveAsync(ws, ct).ConfigureAwait(false);
        if (hello?["op"]?.GetValue<int>() != 0) return;
        var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = EventSubscriptions };
        if (hello["d"]?["authentication"] is JsonObject auth)
        {
            if (password.Length == 0)
            {
                lock (_lock) { _failedPassword = ""; _error = "OBS demande un mot de passe : saisis-le dans les réglages du Deck"; }
                Raise();
                return;
            }
            identify["authentication"] = Auth(password, auth["salt"]?.GetValue<string>() ?? "", auth["challenge"]?.GetValue<string>() ?? "");
        }
        await SendAsync(ws, new JsonObject { ["op"] = 1, ["d"] = identify }, ct).ConfigureAwait(false);
        var identified = await ReceiveAsync(ws, ct).ConfigureAwait(false);
        if (identified?["op"]?.GetValue<int>() != 2)
        {
            if (ws.CloseStatus is { } cs && (int)cs == 4009)
            {
                lock (_lock) { _failedPassword = password; _error = "Mot de passe OBS refusé"; }
                Log?.Invoke("OBS : mot de passe refusé");
                Raise();
            }
            return;
        }

        lock (_lock) { _connected = true; _error = null; }
        Log?.Invoke("OBS connecté");
        using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reader = ReadLoopAsync(ws, session.Token);
        try
        {
            await RefreshAllAsync().ConfigureAwait(false);
            Raise();
            while (!session.IsCancellationRequested && ws.State == WebSocketState.Open && !reader.IsCompleted)
            {
                await Task.WhenAny(reader, Task.Delay(2000, session.Token)).ConfigureAwait(false);
                if (reader.IsCompleted) break;
                try { await RefreshOutputsAsync().ConfigureAwait(false); Raise(); } catch { }
            }
        }
        finally
        {
            session.Cancel();
            try { await reader.ConfigureAwait(false); } catch { }
            _ws = null;
        }
    }

    async Task ReadLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            var m = await ReceiveAsync(ws, ct).ConfigureAwait(false);
            if (m is null) return;
            int op = m["op"]?.GetValue<int>() ?? -1;
            var d = m["d"] as JsonObject;
            if (op == 7 && d is not null)
            {
                string id = d["requestId"]?.GetValue<string>() ?? "";
                if (_pending.TryRemove(id, out var tcs))
                {
                    if (d["requestStatus"]?["result"]?.GetValue<bool>() == true)
                        tcs.TrySetResult(d["responseData"] as JsonObject ?? new JsonObject());
                    else
                        tcs.TrySetException(new InvalidOperationException(
                            $"OBS : {d["requestStatus"]?["comment"]?.GetValue<string>() ?? "requête refusée"}"));
                }
            }
            else if (op == 5 && d is not null)
            {
                OnEvent(d["eventType"]?.GetValue<string>() ?? "", d["eventData"] as JsonObject ?? new JsonObject());
            }
        }
    }

    void OnEvent(string type, JsonObject e)
    {
        string? S(string k) => e[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        bool B(string k) => e[k] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        switch (type)
        {
            case "StreamStateChanged":
                lock (_lock) { _live = B("outputActive"); if (!_live) _liveMs = 0; }
                break;
            case "RecordStateChanged":
                lock (_lock)
                {
                    _rec = B("outputActive");
                    _recPaused = S("outputState") == "OBS_WEBSOCKET_OUTPUT_PAUSED";
                    if (!_rec) _recMs = 0;
                }
                break;
            case "CurrentProgramSceneChanged":
                lock (_lock) _scene = S("sceneName") ?? _scene;
                Background(RefreshSourcesAsync);
                break;
            case "SceneListChanged":
            case "SceneNameChanged":
                Background(RefreshScenesAsync);
                break;
            case "InputMuteStateChanged":
                lock (_lock)
                    if (S("inputName") is { } n && _audio.TryGetValue(n, out var a)) _audio[n] = a with { Muted = B("inputMuted") };
                break;
            case "InputVolumeChanged":
                lock (_lock)
                    if (S("inputName") is { } n && _audio.TryGetValue(n, out var a) && e["inputVolumeMul"] is JsonValue v && v.TryGetValue<double>(out var mul))
                        _audio[n] = a with { Mul = mul };
                break;
            case "InputCreated":
            case "InputRemoved":
            case "InputNameChanged":
                Background(RefreshAudioAsync);
                Background(RefreshSourcesAsync);
                return;
            case "SceneItemEnableStateChanged":
                lock (_lock)
                    if (S("sceneName") == _scene && e["sceneItemId"] is JsonValue idv && idv.TryGetValue<long>(out var id))
                        _sources = _sources.Select(x => x.Id == id ? x with { On = B("sceneItemEnabled") } : x).ToList();
                break;
            case "SceneItemCreated":
            case "SceneItemRemoved":
            case "SceneItemListReindexed":
                Background(RefreshSourcesAsync);
                return;
            case "ExitStarted":
                try { _ws?.Abort(); } catch { }
                return;
            default:
                return;
        }
        Raise();
    }

    void Background(Func<Task> work) => _ = Task.Run(async () =>
    {
        try { await work().ConfigureAwait(false); Raise(); } catch { }
    });

    // ------------------------------------------------------------------ requêtes

    public async Task<JsonObject> RequestAsync(string type, JsonObject? data = null)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open || !Connected)
            throw new InvalidOperationException("OBS n'est pas connecté");
        string id = "d" + Interlocked.Increment(ref _reqId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var d = new JsonObject { ["requestType"] = type, ["requestId"] = id };
        if (data is not null) d["requestData"] = data;
        try { await SendAsync(ws, new JsonObject { ["op"] = 6, ["d"] = d }, CancellationToken.None).ConfigureAwait(false); }
        catch { _pending.TryRemove(id, out _); throw new InvalidOperationException("OBS n'est pas connecté"); }
        var done = await Task.WhenAny(tcs.Task, Task.Delay(4000)).ConfigureAwait(false);
        if (done != tcs.Task) { _pending.TryRemove(id, out _); throw new TimeoutException("OBS ne répond pas"); }
        return await tcs.Task.ConfigureAwait(false);
    }

    async Task RefreshAllAsync()
    {
        await RefreshScenesAsync().ConfigureAwait(false);
        await RefreshOutputsAsync().ConfigureAwait(false);
        await RefreshAudioAsync().ConfigureAwait(false);
        await RefreshSourcesAsync().ConfigureAwait(false);
    }

    async Task RefreshScenesAsync()
    {
        var r = await RequestAsync("GetSceneList").ConfigureAwait(false);
        // OBS les renvoie de bas en haut : on les remet dans l'ordre de l'interface
        var names = (r["scenes"] as JsonArray)?.OfType<JsonObject>()
            .Select(s => s["sceneName"]?.GetValue<string>()).OfType<string>().Reverse().ToList() ?? new();
        lock (_lock)
        {
            _scenes = names;
            _scene = r["currentProgramSceneName"]?.GetValue<string>() ?? _scene;
        }
    }

    async Task RefreshOutputsAsync()
    {
        var st = await RequestAsync("GetStreamStatus").ConfigureAwait(false);
        var rec = await RequestAsync("GetRecordStatus").ConfigureAwait(false);
        lock (_lock)
        {
            _live = st["outputActive"]?.GetValue<bool>() ?? false;
            _liveMs = _live ? (long)(Num(st, "outputDuration") ?? 0) : 0;
            _rec = rec["outputActive"]?.GetValue<bool>() ?? false;
            _recPaused = rec["outputPaused"]?.GetValue<bool>() ?? false;
            _recMs = _rec ? (long)(Num(rec, "outputDuration") ?? 0) : 0;
        }
    }

    async Task RefreshAudioAsync()
    {
        var special = await RequestAsync("GetSpecialInputs").ConfigureAwait(false);
        var kinds = new Dictionary<string, string>();
        foreach (var (k, v) in special)
            if (v is JsonValue jv && jv.TryGetValue<string>(out var name) && name.Length > 0)
                kinds[name] = k.StartsWith("mic") ? "mic" : "desktop";

        var list = await RequestAsync("GetInputList").ConfigureAwait(false);
        var audio = new Dictionary<string, (string, double, bool)>();
        var order = new List<string>();
        foreach (var input in (list["inputs"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            var name = input["inputName"]?.GetValue<string>();
            if (name is null) continue;
            try
            {
                // une source sans son (image, texte…) refuse ces requêtes : on l'ignore
                var vol = await RequestAsync("GetInputVolume", new JsonObject { ["inputName"] = name }).ConfigureAwait(false);
                var mute = await RequestAsync("GetInputMute", new JsonObject { ["inputName"] = name }).ConfigureAwait(false);
                audio[name] = (kinds.TryGetValue(name, out var kind) ? kind : "other",
                               Num(vol, "inputVolumeMul") ?? 1, mute["inputMuted"]?.GetValue<bool>() ?? false);
                order.Add(name);
            }
            catch (InvalidOperationException) { }
        }
        // micro et son du bureau d'abord
        order = order.OrderBy(n => audio[n].Item1 switch { "mic" => 0, "desktop" => 1, _ => 2 }).ToList();
        lock (_lock)
        {
            _audio.Clear();
            foreach (var (k, v) in audio) _audio[k] = v;
            _audioOrder = order;
        }
    }

    async Task RefreshSourcesAsync()
    {
        string scene;
        lock (_lock) scene = _scene;
        if (scene.Length == 0) return;
        var r = await RequestAsync("GetSceneItemList", new JsonObject { ["sceneName"] = scene }).ConfigureAwait(false);
        var items = (r["sceneItems"] as JsonArray)?.OfType<JsonObject>()
            .Select(i => (Id: (long)(Num(i, "sceneItemId") ?? -1), Name: i["sourceName"]?.GetValue<string>() ?? "?",
                          On: i["sceneItemEnabled"]?.GetValue<bool>() ?? false))
            .Where(i => i.Id >= 0).Reverse().ToList() ?? new();
        lock (_lock) if (scene == _scene) _sources = items;
    }

    static double? Num(JsonObject o, string k) => IsletLink.Num(o, k);

    // ------------------------------------------------------------------ état pour l'iPhone

    /// <summary>État complet, envoyé à l'iPhone dans un message « obs ».</summary>
    public JsonObject Snapshot()
    {
        lock (_lock)
        {
            var audio = new JsonArray();
            foreach (var n in _audioOrder)
                if (_audio.TryGetValue(n, out var a))
                    audio.Add(new JsonObject
                    {
                        ["name"] = n, ["kind"] = a.Kind, ["muted"] = a.Muted,
                        // position du curseur (0 à 1) : racine cubique du volume, proche du curseur d'OBS
                        ["vol"] = Math.Round(Math.Cbrt(Math.Clamp(a.Mul, 0, 1)), 3),
                    });
            var sources = new JsonArray();
            foreach (var s in _sources) sources.Add(new JsonObject { ["id"] = s.Id, ["name"] = s.Name, ["on"] = s.On });
            var scenes = new JsonArray();
            foreach (var s in _scenes) scenes.Add(s);
            var o = new JsonObject
            {
                ["type"] = "obs",
                ["running"] = _running,
                ["connected"] = _connected,
                ["live"] = _live,
                ["rec"] = _rec,
                ["recPaused"] = _recPaused,
                ["liveMs"] = _liveMs,
                ["recMs"] = _recMs,
                ["scene"] = _scene,
                ["scenes"] = scenes,
                ["sources"] = sources,
                ["audio"] = audio,
            };
            if (_error is not null) o["error"] = _error;
            return o;
        }
    }

    /// <summary>Entrée audio d'un instantané : "mic", "desktop" ou un nom (sans accents, « contient »).</summary>
    public static JsonObject? FindAudio(JsonObject? snapshot, string input)
    {
        var list = (IsletLink.Get(snapshot, "audio") as JsonArray)?.OfType<JsonObject>().ToList();
        if (list is null || list.Count == 0) return null;
        string key = input.Trim().ToLowerInvariant();
        if (key is "mic" or "micro" or "desktop" or "bureau")
        {
            string kind = key is "mic" or "micro" ? "mic" : "desktop";
            return list.FirstOrDefault(a => LiveBindings.Str(a, "kind") == kind);
        }
        return list.FirstOrDefault(a => LiveBindings.Str(a, "name") == input)
            ?? list.FirstOrDefault(a => IsletBindings.SceneMatches(LiveBindings.Str(a, "name"), input));
    }

    // ------------------------------------------------------------------ commandes

    /// <summary>
    /// Exécute une commande venue de l'iPhone ou d'un bouton : { "do": "toggleStream" | "scene" | "mute" | … }.
    /// Lève une exception au message lisible si elle échoue.
    /// </summary>
    public async Task HandleAsync(JsonObject cmd)
    {
        string what = (cmd["do"]?.GetValue<string>() ?? "").Trim();
        string? S(string k) => cmd[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        double? N(string k) => IsletLink.Num(cmd, k);
        if (!Connected)
        {
            string? err;
            bool running;
            lock (_lock) { err = _error; running = _running; }
            throw new InvalidOperationException(err ?? (running ? "OBS est ouvert mais pas connecté (serveur WebSocket activé ?)" : "OBS n'est pas lancé"));
        }
        switch (what.ToLowerInvariant())
        {
            case "togglestream": await RequestAsync("ToggleStream").ConfigureAwait(false); break;
            case "startstream": await RequestAsync("StartStream").ConfigureAwait(false); break;
            case "stopstream": await RequestAsync("StopStream").ConfigureAwait(false); break;
            case "togglerecord": await RequestAsync("ToggleRecord").ConfigureAwait(false); break;
            case "startrecord": await RequestAsync("StartRecord").ConfigureAwait(false); break;
            case "stoprecord": await RequestAsync("StopRecord").ConfigureAwait(false); break;
            case "pauserecord": await RequestAsync("ToggleRecordPause").ConfigureAwait(false); break;
            case "replay": await RequestAsync("SaveReplayBuffer").ConfigureAwait(false); break;
            case "virtualcam": await RequestAsync("ToggleVirtualCam").ConfigureAwait(false); break;
            case "marker":
                {
                    bool rec;
                    lock (_lock) rec = _rec;
                    if (!rec) throw new InvalidOperationException("Le marqueur s'ajoute pendant un enregistrement");
                    var data = new JsonObject();
                    if (S("name") is { Length: > 0 } n) data["chapterName"] = n;
                    try { await RequestAsync("CreateRecordChapter", data).ConfigureAwait(false); }
                    catch (InvalidOperationException) { throw new InvalidOperationException("Marqueur impossible (OBS 30.2+ et format Hybrid MP4 nécessaires)"); }
                    break;
                }
            case "scene":
                {
                    string? hit;
                    lock (_lock)
                    {
                        var name = S("name") ?? "";
                        int idx = (int)(N("index") ?? -1);
                        hit = _scenes.FirstOrDefault(s => s == name)
                              ?? _scenes.FirstOrDefault(s => IsletBindings.SceneMatches(s, name))
                              ?? (idx >= 0 && idx < _scenes.Count ? _scenes[idx] : null);
                    }
                    if (hit is null) throw new InvalidOperationException("Scène introuvable");
                    await RequestAsync("SetCurrentProgramScene", new JsonObject { ["sceneName"] = hit }).ConfigureAwait(false);
                    lock (_lock) _scene = hit;
                    break;
                }
            case "source":
                {
                    string scene;
                    (long Id, string Name, bool On)? src;
                    lock (_lock)
                    {
                        scene = _scene;
                        long id = (long)(N("id") ?? -1);
                        string name = S("name") ?? "";
                        int k = _sources.FindIndex(x => x.Id == id);
                        if (k < 0 && name.Length > 0) k = _sources.FindIndex(x => IsletBindings.SceneMatches(x.Name, name));
                        src = k >= 0 ? _sources[k] : null;
                    }
                    if (src is not { } s) throw new InvalidOperationException("Source introuvable dans la scène");
                    bool on = cmd["on"] is JsonValue ov && ov.TryGetValue<bool>(out var b) ? b : !s.On;
                    await RequestAsync("SetSceneItemEnabled", new JsonObject
                    {
                        ["sceneName"] = scene, ["sceneItemId"] = s.Id, ["sceneItemEnabled"] = on,
                    }).ConfigureAwait(false);
                    lock (_lock) _sources = _sources.Select(x => x.Id == s.Id ? x with { On = on } : x).ToList();
                    break;
                }
            case "mute":
                {
                    var input = FindAudio(Snapshot(), S("input") ?? "mic") ?? throw new InvalidOperationException("Entrée audio introuvable");
                    string name = LiveBindings.Str(input, "name")!;
                    if (cmd["muted"] is JsonValue mv && mv.TryGetValue<bool>(out var m))
                        await RequestAsync("SetInputMute", new JsonObject { ["inputName"] = name, ["inputMuted"] = m }).ConfigureAwait(false);
                    else
                        await RequestAsync("ToggleInputMute", new JsonObject { ["inputName"] = name }).ConfigureAwait(false);
                    break;
                }
            case "volume":
                {
                    var input = FindAudio(Snapshot(), S("input") ?? "mic") ?? throw new InvalidOperationException("Entrée audio introuvable");
                    string name = LiveBindings.Str(input, "name")!;
                    double pos = N("value") ?? ((IsletLink.Num(input, "vol") ?? 1) + (N("delta") ?? 0));
                    pos = Math.Clamp(pos, 0, 1);
                    double mul = pos * pos * pos;
                    await RequestAsync("SetInputVolume", new JsonObject { ["inputName"] = name, ["inputVolumeMul"] = mul }).ConfigureAwait(false);
                    lock (_lock) if (_audio.TryGetValue(name, out var a)) _audio[name] = a with { Mul = mul };
                    break;
                }
            default:
                throw new InvalidOperationException($"Commande OBS inconnue : {what}");
        }
        Raise();
    }

    // ------------------------------------------------------------------ transport

    async Task SendAsync(ClientWebSocket ws, JsonObject msg, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
        finally { _sendLock.Release(); }
    }

    static async Task<JsonObject?> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[16384];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
            if (r.EndOfMessage) break;
            if (ms.Length > 16 << 20) return null;
        }
        return JsonNode.Parse(ms.ToArray()) as JsonObject;
    }

    /// <summary>Réponse au défi d'authentification d'obs-websocket v5.</summary>
    public static string Auth(string password, string salt, string challenge)
    {
        string secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    public void Dispose()
    {
        try { _ws?.Abort(); } catch { }
    }
}

/// <summary>Actions « obs » des boutons : { "type": "obs", "do": "toggleStream" }.</summary>
public sealed class ObsActionRunner : IActionRunner
{
    readonly ObsClient _obs;
    readonly IActionRunner _inner;

    public ObsActionRunner(ObsClient obs, IActionRunner inner)
    {
        _obs = obs;
        _inner = inner;
    }

    public Task RunAsync(string type, JsonObject action, CancellationToken ct) =>
        type == "obs" ? _obs.HandleAsync(action) : _inner.RunAsync(type, action, ct);
}
