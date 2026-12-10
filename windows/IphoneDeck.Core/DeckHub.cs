using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>Un programme du PC proposé à l'iPhone (raccourci du menu Démarrer).</summary>
public sealed record AppInfo(string Name, string Path, string? IconPng);

/// <summary>Morceau en cours d'après Windows (contrôles média du système).</summary>
public sealed record MediaInfo(bool Playing, string Title, string Artist, string Album, string App,
                               double Position, double Duration, string CoverKey);

/// <summary>Ce que l'agent Windows fournit au Deck (remplacé par un faux dans les tests).</summary>
public interface IDeckPlatform
{
    /// <summary>Programmes installés, avec leur icône en PNG base64.</summary>
    Task<IReadOnlyList<AppInfo>> GetAppsAsync(CancellationToken ct);
    /// <summary>Morceau en cours d'après Windows, ou null.</summary>
    Task<MediaInfo?> GetMediaAsync(CancellationToken ct);
    /// <summary>Pochette du morceau en cours (JPEG ou PNG), ou null.</summary>
    Task<byte[]?> GetCoverAsync(CancellationToken ct);
    /// <summary>playpause, next, previous, seek (value = secondes).</summary>
    Task MediaCommandAsync(string command, double? value, CancellationToken ct);
    /// <summary>Volume de Windows (0 à 100) et sourdine, ou null.</summary>
    (double Volume, bool Muted)? GetVolume();
    void SetVolume(double volume);
    void SetMuted(bool muted);
    /// <summary>Charge du processeur et de la mémoire (en %), ou null.</summary>
    (double Cpu, double Ram)? SamplePc();
    /// <summary>Enregistre le mot de passe d'OBS (protégé, jamais en clair). null = l'oublier.</summary>
    void SaveObsPassword(string? password);
}

/// <summary>
/// Le chef d'orchestre côté PC : répond aux demandes de l'iPhone (config, programmes, musique, OBS),
/// et lui pousse les infos en direct. Toutes les sources sont facultatives : si Islet ou OBS sont
/// fermés, ou si Windows ne donne rien, le Deck continue de marcher.
/// </summary>
public sealed class DeckHub
{
    public const int AppsBatch = 25;
    readonly DeckController _controller;
    readonly IDeckPlatform _platform;
    readonly string _configPath;
    readonly IsletLink? _islet;
    readonly ObsClient? _obs;
    readonly SemaphoreSlim _mediaWake = new(0, 1);
    readonly object _lock = new();
    IReadOnlyList<AppInfo>? _apps;
    DateTime _appsAt;

    // musique
    string? _mediaSig, _coverKey, _cover;
    int _coverId;
    double _sentPos;
    DateTime _sentAt;
    JsonObject? _lastMedia;

    public event Action<string>? Log;
    /// <summary>config.json vient d'être écrit à la demande de l'iPhone (l'agent peut ignorer son propre rechargement).</summary>
    public event Action? ConfigSaved;

    public TimeSpan MediaInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan PcInterval { get; init; } = TimeSpan.FromSeconds(2);

    public DeckHub(DeckController controller, IDeckPlatform platform, string configPath, IsletLink? islet = null, ObsClient? obs = null)
    {
        _controller = controller;
        _platform = platform;
        _configPath = configPath;
        _islet = islet;
        _obs = obs;
        _controller.DeviceMessage += msg => _ = HandleAsync(msg);
        _controller.DeviceConnected += OnDeviceConnected;
        if (_obs is not null) _obs.Changed += OnObsChanged;
        if (_islet is not null) _islet.Changed += PokeMedia;
    }

    void PokeMedia()
    {
        try { _mediaWake.Release(); } catch (SemaphoreFullException) { }
    }

    void OnObsChanged()
    {
        var snap = _obs!.Snapshot();
        _controller.ApplyLive("obs", snap);
        _controller.Send(snap);
    }

    void OnDeviceConnected()
    {
        // l'iPhone vient d'arriver : on lui redonne tout de suite la musique et OBS
        lock (_lock) { _mediaSig = null; _coverKey = null; }
        if (_obs is not null) _controller.Send(_obs.Snapshot());
        PokeMedia();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await Task.WhenAll(MediaLoopAsync(ct), PcLoopAsync(ct)).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ demandes de l'iPhone

    public async Task HandleAsync(JsonObject msg)
    {
        string type = msg["type"]?.GetValue<string>() ?? "";
        try
        {
            switch (type)
            {
                case "getConfig":
                    _controller.Send(new JsonObject { ["type"] = "config", ["config"] = ConfigLoader.ToJson(_controller.Config) });
                    break;
                case "saveConfig":
                    SaveConfig(msg["config"]);
                    break;
                case "getApps":
                    await SendAppsAsync(msg["refresh"]?.GetValue<bool>() == true).ConfigureAwait(false);
                    break;
                case "media":
                    await MediaCommandAsync(msg).ConfigureAwait(false);
                    break;
                case "obs":
                    if (_obs is null) throw new InvalidOperationException("OBS n'est pas géré par cet agent");
                    await _obs.HandleAsync(msg).ConfigureAwait(false);
                    break;
                case "obsPassword":
                    {
                        var pwd = msg["password"]?.GetValue<string>();
                        _platform.SaveObsPassword(string.IsNullOrEmpty(pwd) ? null : pwd);
                        _obs?.Reconnect();
                        Toast(string.IsNullOrEmpty(pwd) ? "Mot de passe OBS oublié" : "Mot de passe OBS enregistré");
                        Log?.Invoke("Mot de passe OBS modifié depuis l'iPhone");   // jamais le mot de passe lui-même
                        break;
                    }
                case "action":
                    await _controller.RunStepsAsync(msg["action"]).ConfigureAwait(false);
                    break;
                default:
                    Log?.Invoke($"Message inconnu de l'iPhone : {type}");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke($"« {type} » en échec : {ex.Message}");
            if (type == "saveConfig")
                _controller.Send(new JsonObject { ["type"] = "configSaved", ["ok"] = false, ["error"] = ex.Message });
            else
                Toast(ex.Message, error: true);
        }
    }

    void Toast(string text, bool error = false) =>
        _controller.Send(new JsonObject { ["type"] = "toast", ["text"] = text, ["error"] = error });

    void SaveConfig(JsonNode? node)
    {
        var cfg = ConfigLoader.Validate(node);
        ConfigLoader.Save(_configPath, cfg);
        ConfigSaved?.Invoke();
        _controller.UpdateConfig(cfg);
        _controller.Send(new JsonObject { ["type"] = "configSaved", ["ok"] = true });
        Log?.Invoke("Configuration modifiée depuis l'iPhone");
    }

    async Task SendAppsAsync(bool refresh)
    {
        IReadOnlyList<AppInfo> apps;
        lock (_lock) apps = _apps!;
        if (apps is null || refresh || DateTime.UtcNow - _appsAt > TimeSpan.FromMinutes(10))
        {
            apps = await _platform.GetAppsAsync(CancellationToken.None).ConfigureAwait(false);
            lock (_lock) { _apps = apps; _appsAt = DateTime.UtcNow; }
        }
        // par paquets : les icônes prennent de la place
        for (int offset = 0; offset < apps.Count || offset == 0; offset += AppsBatch)
        {
            var items = new JsonArray();
            foreach (var a in apps.Skip(offset).Take(AppsBatch))
            {
                var o = new JsonObject { ["name"] = a.Name, ["path"] = a.Path };
                if (a.IconPng is not null) o["icon"] = a.IconPng;
                items.Add(o);
            }
            _controller.Send(new JsonObject
            {
                ["type"] = "apps", ["offset"] = offset, ["total"] = apps.Count,
                ["done"] = offset + AppsBatch >= apps.Count, ["items"] = items,
            });
            if (apps.Count == 0) break;
        }
    }

    // ------------------------------------------------------------------ musique

    bool UseIslet(out JsonObject? state)
    {
        state = _islet?.State;
        return state is not null;
    }

    async Task MediaCommandAsync(JsonObject msg)
    {
        string what = (msg["do"]?.GetValue<string>() ?? "").ToLowerInvariant();
        double? value = IsletLink.Num(msg, "value");
        switch (what)
        {
            case "playpause" or "next" or "previous" or "seek":
                if (UseIslet(out _))
                {
                    var cmd = new JsonObject { ["do"] = what };
                    if (what == "seek") cmd["seconds"] = value ?? 0;
                    await _islet!.SendAsync(cmd).ConfigureAwait(false);
                }
                else await _platform.MediaCommandAsync(what, value, CancellationToken.None).ConfigureAwait(false);
                break;
            case "volume":
                _platform.SetVolume(Math.Clamp(value ?? 50, 0, 100));
                break;
            case "mute":
                {
                    var v = _platform.GetVolume();
                    bool target = msg["muted"] is JsonValue mv && mv.TryGetValue<bool>(out var m) ? m : !(v?.Muted ?? false);
                    _platform.SetMuted(target);
                    break;
                }
            default:
                throw new InvalidOperationException($"Commande musique inconnue : {what}");
        }
        PokeMedia();
    }

    async Task MediaLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await PollMediaAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Log?.Invoke($"Musique : {ex.Message}"); }
            try { await _mediaWake.WaitAsync(MediaInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Une mise à jour de la musique (Islet d'abord, sinon Windows). Public pour les tests.</summary>
    public async Task PollMediaAsync(CancellationToken ct = default)
    {
        bool has = false, playing = false;
        string title = "", artist = "", album = "", app = "", source = "none", coverKey = "";
        double pos = 0, dur = 0;
        string? cover = null;
        bool coverKnown = false;

        if (UseIslet(out var s) && LiveBindings.Bool(s, "media", "has"))
        {
            source = "islet";
            has = true;
            playing = LiveBindings.Bool(s, "media", "playing");
            title = LiveBindings.Str(s, "media", "title") ?? "";
            artist = LiveBindings.Str(s, "media", "artist") ?? "";
            album = LiveBindings.Str(s, "media", "album") ?? "";
            app = LiveBindings.Str(s, "media", "app") ?? "";
            pos = IsletLink.Num(s, "media", "pos") ?? 0;
            dur = IsletLink.Num(s, "media", "dur") ?? 0;
            coverKey = "islet:" + (IsletLink.Num(s, "media", "coverId") ?? 0);
            cover = _islet!.Cover;
            coverKnown = true;
        }
        else
        {
            MediaInfo? m = null;
            try { m = await _platform.GetMediaAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
            if (m is not null)
            {
                source = "windows";
                has = true;
                (playing, title, artist, album, app, pos, dur, coverKey) =
                    (m.Playing, m.Title, m.Artist, m.Album, m.App, m.Position, m.Duration, "win:" + m.CoverKey);
            }
        }

        bool coverChanged;
        lock (_lock) coverChanged = coverKey != _coverKey;
        if (coverChanged && !coverKnown && has)
        {
            try
            {
                var bytes = await _platform.GetCoverAsync(ct).ConfigureAwait(false);
                cover = bytes is { Length: > 0 } ? Convert.ToBase64String(bytes) : null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { cover = null; }
        }

        var vol = _platform.GetVolume();
        int coverId;
        lock (_lock)
        {
            if (coverChanged || (coverKnown && cover != _cover))
            {
                _coverKey = coverKey;
                _cover = has ? cover : null;
                _coverId++;
                coverChanged = true;
            }
            coverId = _cover is null ? 0 : _coverId;
            cover = _cover;
        }

        var msg = new JsonObject
        {
            ["type"] = "media",
            ["has"] = has,
            ["playing"] = playing,
            ["title"] = title,
            ["artist"] = artist,
            ["album"] = album,
            ["app"] = app,
            ["pos"] = Math.Round(pos, 1),
            ["dur"] = Math.Round(dur, 1),
            ["source"] = source,
            ["coverId"] = coverId,
        };
        if (vol is { } v) { msg["volume"] = Math.Round(v.Volume); msg["muted"] = v.Muted; }

        string sig = $"{has}|{playing}|{title}|{artist}|{album}|{dur}|{coverId}|{vol?.Volume:0}|{vol?.Muted}|{source}";
        bool send;
        lock (_lock)
        {
            double predicted = _sentPos + (playing ? (DateTime.UtcNow - _sentAt).TotalSeconds : 0);
            send = sig != _mediaSig || Math.Abs(predicted - pos) > 2.5;
            if (send) { _mediaSig = sig; _sentPos = pos; _sentAt = DateTime.UtcNow; }
            _lastMedia = msg;
        }
        _controller.ApplyLive("media", (JsonObject)msg.DeepClone(), cover);
        if (!send) return;
        if (coverChanged && cover is not null) msg["cover"] = cover;
        _controller.Send(msg);
    }

    /// <summary>Dernier état de la musique (pour les tests).</summary>
    public JsonObject? LastMedia { get { lock (_lock) return _lastMedia; } }

    // ------------------------------------------------------------------ stats du PC

    async Task PcLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pc = _platform.SamplePc();
                var o = pc is { } p ? new JsonObject { ["cpu"] = Math.Round(p.Cpu), ["ram"] = Math.Round(p.Ram) } : null;
                _controller.ApplyLive("pc", o);
                if (o is not null)
                {
                    var m = (JsonObject)o.DeepClone();
                    m["type"] = "pc";
                    _controller.Send(m);
                }
            }
            catch (Exception ex) { Log?.Invoke($"Stats PC : {ex.Message}"); }
            try { await Task.Delay(PcInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }
}
