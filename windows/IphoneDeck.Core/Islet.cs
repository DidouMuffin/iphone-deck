using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>
/// Lien avec Islet (l'île dynamique de Windows) : interroge son mini serveur local
/// (http://127.0.0.1:43823, voir docs/protocole.md) une fois par seconde et lui envoie des actions.
/// Si Islet est fermé, rien ne plante : l'état passe à null et on réessaie toutes les 3 s.
/// </summary>
public sealed class IsletLink : IDisposable
{
    public const int DefaultPort = 43823;
    readonly HttpClient _http;
    readonly TimeSpan _interval;
    readonly SemaphoreSlim _wake = new(0, 1);
    readonly object _lock = new();
    JsonObject? _state;
    string? _cover;
    long _coverId;
    string? _lastJson;

    /// <summary>Appelé (sur un fil de fond) quand l'état ou la pochette change, ou quand Islet apparaît / disparaît.</summary>
    public event Action? Changed;
    public event Action<string>? Log;

    public IsletLink(int port = DefaultPort, TimeSpan? interval = null, HttpMessageHandler? handler = null)
    {
        _interval = interval ?? TimeSpan.FromSeconds(1);
        _http = new HttpClient(handler ?? new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = TimeSpan.FromSeconds(3),
        };
        // Islet refuse toute requête sans cet en-tête (protection contre les pages web)
        _http.DefaultRequestHeaders.Add("X-Islet-Deck", "1");
    }

    /// <summary>Dernier état reçu, ou null si Islet n'est pas lancé.</summary>
    public JsonObject? State { get { lock (_lock) return _state; } }
    /// <summary>Pochette du morceau en cours (JPEG en base64), ou null.</summary>
    public string? Cover { get { lock (_lock) return _cover; } }
    public bool Connected => State is not null;

    /// <summary>Demande une mise à jour tout de suite (après une action).</summary>
    public void Poke()
    {
        try { _wake.Release(); } catch (SemaphoreFullException) { }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                bool ok = await PollOnceAsync(ct).ConfigureAwait(false);
                await _wake.WaitAsync(ok ? _interval : _interval * 3, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // ne doit jamais arriver, mais le lien ne doit jamais s'arrêter
                Log?.Invoke($"Lien Islet : {ex.Message}");
                try { await Task.Delay(_interval * 3, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
    }

    /// <summary>Une interrogation d'Islet. Renvoie false si Islet ne répond pas.</summary>
    public async Task<bool> PollOnceAsync(CancellationToken ct = default)
    {
        JsonObject? state = null;
        try
        {
            using var res = await _http.GetAsync("deck/state", ct).ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
                state = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* Islet fermé ou en train de démarrer */ }

        bool wasConnected = Connected;
        if (state is null)
        {
            if (wasConnected)
            {
                lock (_lock) { _state = null; _cover = null; _coverId = 0; _lastJson = null; }
                Log?.Invoke("Islet ne répond plus");
                Changed?.Invoke();
            }
            return false;
        }

        long coverId = Num(state, "media", "coverId") is double d ? (long)d : 0;
        bool coverChanged;
        lock (_lock) coverChanged = coverId != _coverId;
        string? cover = null;
        if (coverChanged && coverId > 0)
        {
            try
            {
                using var res = await _http.GetAsync("deck/cover", ct).ConfigureAwait(false);
                if (res.IsSuccessStatusCode) cover = Convert.ToBase64String(await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }

        string json = state.ToJsonString();
        bool changed;
        lock (_lock)
        {
            changed = json != _lastJson || coverChanged;
            _lastJson = json;
            _state = state;
            if (coverChanged) { _cover = cover; _coverId = coverId; }
        }
        if (!wasConnected) Log?.Invoke("Islet connecté");
        if (changed) Changed?.Invoke();
        return true;
    }

    /// <summary>Envoie une action à Islet ({ "do": "playpause", ... }). Lève une exception si elle échoue.</summary>
    public async Task SendAsync(JsonObject action, CancellationToken ct = default)
    {
        HttpResponseMessage res;
        try
        {
            res = await _http.PostAsync("deck/action",
                new StringContent(action.ToJsonString(), Encoding.UTF8, "application/json"), ct).ConfigureAwait(false);
        }
        catch (HttpRequestException) { throw new InvalidOperationException("Islet n'est pas lancé"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException("Islet ne répond pas"); }
        using (res)
        {
            if (!res.IsSuccessStatusCode)
            {
                string? err = null;
                try { err = (await res.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct).ConfigureAwait(false))?["error"]?.GetValue<string>(); }
                catch { }
                throw new InvalidOperationException($"Islet : {err ?? res.StatusCode.ToString()}");
            }
        }
        Poke();
    }

    internal static JsonNode? Get(JsonObject? o, params string[] path)
    {
        JsonNode? n = o;
        foreach (var k in path) n = (n as JsonObject)?[k];
        return n;
    }

    internal static double? Num(JsonObject? o, params string[] path)
    {
        if (Get(o, path) is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// Exécute les actions « islet » (envoyées à Islet) et passe les autres à l'exécuteur Windows.
/// </summary>
public sealed class IsletActionRunner : IActionRunner
{
    readonly IsletLink _link;
    readonly IActionRunner _inner;

    public IsletActionRunner(IsletLink link, IActionRunner inner)
    {
        _link = link;
        _inner = inner;
    }

    public Task RunAsync(string type, JsonObject action, CancellationToken ct)
    {
        if (type != "islet") return _inner.RunAsync(type, action, ct);
        var body = (JsonObject)action.DeepClone();
        body.Remove("type");
        if (body["do"] is null) throw new ArgumentException("« do » manquant (ex. \"do\": \"playpause\")");
        return _link.SendAsync(body, ct);
    }
}

/// <summary>Ce qu'un bouton relié à Islet doit afficher.</summary>
/// <param name="On">état actif (null = ne change pas l'état du bouton)</param>
/// <param name="Text">texte à afficher (null = garder le texte de la config)</param>
/// <param name="Cover">afficher la pochette en fond</param>
public readonly record struct IsletLook(bool? On, string? Text, bool Cover);

/// <summary>
/// Traduit l'état d'Islet pour un bouton : propriété <c>"islet"</c> de config.json
/// (ex. <c>"media"</c>, <c>"liked"</c>, <c>"scene:Jeu"</c>, voir docs/configuration.md).
/// </summary>
public static class IsletBindings
{
    public static IsletLook Evaluate(string binding, JsonObject? s)
    {
        string key = binding.Trim(), arg = "";
        int colon = key.IndexOf(':');
        if (colon >= 0) { arg = key[(colon + 1)..].Trim(); key = key[..colon].Trim(); }
        key = key.ToLowerInvariant();

        if (key == "islet") return new(s is not null, null, false);
        if (s is null) return new(IsText(key) ? null : false, null, false);   // Islet fermé : bouton au repos

        bool has = Bool(s, "media", "has"), playing = Bool(s, "media", "playing");
        string? title = has ? NonEmpty(Str(s, "media", "title")) : null;
        string? live = Bool(s, "obs", "live") ? FmtLive((long)(IsletLink.Num(s, "obs", "liveMs") ?? 0)) : null;
        bool timer = Bool(s, "timer", "active");
        return key switch
        {
            "media" or "nowplaying" => new(playing, title, true),
            "cover" => new(playing, null, true),
            "title" => new(null, title, false),
            "artist" => new(null, has ? NonEmpty(Str(s, "media", "artist")) : null, false),
            "album" => new(null, has ? NonEmpty(Str(s, "media", "album")) : null, false),
            "playing" => new(playing, null, false),
            "liked" => new(Bool(s, "spotify", "liked"), null, false),
            "live" => new(live is not null, live, false),
            "recording" => new(Bool(s, "obs", "recording"), null, false),
            "scene" when arg.Length == 0 => new(null, NonEmpty(Str(s, "obs", "scene")), false),
            "scene" => new(SceneMatches(Str(s, "obs", "scene"), arg), null, false),
            "discord.voice" or "voice" => new(Bool(s, "discord", "voice"), NonEmpty(Str(s, "discord", "channel")), false),
            "discord.mute" => new(Bool(s, "discord", "mute") || Bool(s, "discord", "deaf"), null, false),
            "discord.deaf" => new(Bool(s, "discord", "deaf"), null, false),
            "discord.speaking" => new(Bool(s, "discord", "speaking"), null, false),
            "timer" => new(timer, timer ? Str(s, "timer", "left") : null, false),
            "volume" => new(Bool(s, "volume", "muted"),
                IsletLink.Num(s, "volume", "level") is double v ? $"{v:0} %" : null, false),
            "film" => new(null, NonEmpty(Str(s, "films", "last")), false),
            "films.year" => new(null, IsletLink.Num(s, "films", "year") is double n ? $"{n:0} films" : null, false),
            "page" => new(Bool(s, "island", "open") && string.Equals(Str(s, "island", "page"), arg, StringComparison.OrdinalIgnoreCase), null, false),
            _ => new(null, null, false),
        };
    }

    static bool IsText(string key) => key is "title" or "artist" or "album" or "film" or "films.year";

    static string? Str(JsonObject s, params string[] path) =>
        IsletLink.Get(s, path) is JsonValue v && v.TryGetValue<string>(out var str) ? str : null;

    static bool Bool(JsonObject s, params string[] path) =>
        IsletLink.Get(s, path) is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    static string FmtLive(long ms)
    {
        if (ms < 60000) return "LIVE";
        long min = ms / 60000;
        return min < 60 ? $"{min} min" : $"{min / 60}h{min % 60:00}";
    }

    /// <summary>Même règle qu'Islet : sans accents ni emoji, en minuscules, « contient ».</summary>
    public static bool SceneMatches(string? scene, string wanted)
    {
        string a = Norm(scene), b = Norm(wanted);
        return a.Length > 0 && b.Length > 0 && (a == b || a.Contains(b));
    }

    static string Norm(string? s)
    {
        var sb = new StringBuilder();
        foreach (char c in (s ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c) || c == ' ' || c == '-') sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString().Trim();
    }
}
