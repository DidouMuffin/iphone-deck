using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>Exécute les actions sur la machine (implémenté par l'agent Windows).</summary>
public interface IActionRunner
{
    Task RunAsync(string type, JsonObject action, CancellationToken ct);
}

/// <summary>
/// Logique du deck, indépendante du transport : construit la mise en page,
/// suit la page affichée et les boutons à deux états, exécute les appuis.
/// </summary>
public sealed class DeckController
{
    readonly IActionRunner _runner;
    readonly object _lock = new();
    readonly HashSet<string> _toggledOn = new();
    /// <summary>Dernier aspect envoyé pour chaque bouton « vivant » (islet / show), pour n'envoyer que les changements.</summary>
    readonly Dictionary<string, string> _liveSent = new();
    /// <summary>Pages ouvertes par des actions (pour « Retour » depuis un dossier).</summary>
    readonly Stack<int> _history = new();
    DeckConfig _config;
    int _page;
    JsonObject? _islet;
    string? _isletCover;
    readonly LiveState _live = new();

    /// <summary>Messages à envoyer à l'iPhone (state, page, layout…).</summary>
    public event Action<JsonObject>? Outgoing;
    public event Action<string>? Log;
    /// <summary>Messages de l'iPhone que le contrôleur ne traite pas lui-même (config, apps, média, OBS…).</summary>
    public event Action<JsonObject>? DeviceMessage;
    /// <summary>L'iPhone vient de se connecter et a reçu la mise en page.</summary>
    public event Action? DeviceConnected;

    public DeckController(DeckConfig config, IActionRunner runner)
    {
        _config = config;
        _runner = runner;
    }

    public DeckConfig Config { get { lock (_lock) return _config; } }
    public int CurrentPage { get { lock (_lock) return _page; } }

    public static string ButtonId(int page, int index) => $"p{page}b{index}";

    /// <summary>Envoie un message à l'iPhone (s'il est connecté).</summary>
    public void Send(JsonObject message) => Outgoing?.Invoke(message);

    internal void OnDeviceMessage(JsonObject msg) => DeviceMessage?.Invoke(msg);
    internal void OnDeviceConnected() => DeviceConnected?.Invoke();

    public void UpdateConfig(DeckConfig config)
    {
        lock (_lock)
        {
            _config = config;
            _page = Math.Clamp(_page, 0, config.Pages.Count - 1);
            _toggledOn.RemoveWhere(id => Find(id) is null);
            _history.Clear();
        }
        Outgoing?.Invoke(BuildLayout());
    }

    /// <summary>
    /// Nouvel état d'Islet (null = Islet fermé) : met à jour les boutons qui ont une propriété « islet ».
    /// </summary>
    public void ApplyIslet(JsonObject? state, string? cover)
    {
        lock (_lock) { _islet = state; _isletCover = cover; }
        RefreshLive();
    }

    /// <summary>
    /// Nouvelles infos en direct pour la propriété « show » : source "pc", "obs" ou "media" (null = indisponible).
    /// </summary>
    public void ApplyLive(string source, JsonObject? state, string? cover = null)
    {
        lock (_lock)
        {
            switch (source)
            {
                case "pc": _live.Pc = state; break;
                case "obs": _live.Obs = state; break;
                case "media": _live.Media = state; _live.Cover = cover; break;
            }
        }
        RefreshLive();
    }

    /// <summary>Recalcule les boutons vivants et n'envoie à l'iPhone que ceux dont l'aspect a changé.</summary>
    public void RefreshLive()
    {
        var changed = new List<JsonObject>();
        lock (_lock)
        {
            for (int p = 0; p < _config.Pages.Count; p++)
            {
                var list = _config.Pages[p].Buttons;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is not { } b || !IsLive(b)) continue;
                    string id = ButtonId(p, i);
                    var j = ButtonJson(id, b);
                    string s = j.ToJsonString();
                    if (_liveSent.TryGetValue(id, out var old) && old == s) continue;
                    _liveSent[id] = s;
                    j["type"] = "state";
                    changed.Add(j);
                }
            }
        }
        foreach (var m in changed) Outgoing?.Invoke(m);
    }

    static bool IsLive(DeckButton b) => b.Islet is { Length: > 0 } || b.Show is { Length: > 0 };

    public JsonObject BuildLayout()
    {
        lock (_lock)
        {
            _liveSent.Clear();
            var pages = new JsonArray();
            for (int p = 0; p < _config.Pages.Count; p++)
            {
                var buttons = new JsonArray();
                var list = _config.Pages[p].Buttons;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is not { } b) { buttons.Add(null); continue; }
                    var j = ButtonJson(ButtonId(p, i), b);
                    if (IsLive(b)) _liveSent[ButtonId(p, i)] = j.ToJsonString();
                    buttons.Add(j);
                }
                var page = new JsonObject { ["name"] = _config.Pages[p].Name, ["buttons"] = buttons };
                if (_config.Pages[p].Hidden) page["hidden"] = true;
                pages.Add(page);
            }
            var layout = new JsonObject
            {
                ["type"] = "layout",
                ["cols"] = _config.Cols,
                ["rows"] = _config.Rows,
                ["page"] = _page,
                ["brightness"] = _config.Brightness,
                ["glass"] = _config.Glass,
                ["haptics"] = _config.Haptics,
                ["autoStream"] = _config.AutoStream,
                ["pages"] = pages,
            };
            if (_config.Wallpaper is { Length: > 0 }) layout["wallpaper"] = _config.Wallpaper;
            if (_config.WallpaperColor is { Length: > 0 }) layout["wallpaperColor"] = _config.WallpaperColor;
            return layout;
        }
    }

    // à appeler sous _lock
    JsonObject ButtonJson(string id, DeckButton b)
    {
        bool on = _toggledOn.Contains(id);
        string? text = null, image = null;
        if (b.Islet is { Length: > 0 } binding)
        {
            var look = IsletBindings.Evaluate(binding, _islet);
            if (look.On is bool o) on = o;
            text = look.Text;
            if (look.Cover) image = _isletCover;
        }
        if (b.Show is { Length: > 0 } show)
        {
            var look = LiveBindings.Evaluate(show, _live);
            if (look.On is bool o) on = o;
            text = look.Text ?? text;
            if (look.Cover) image = _live.Cover ?? image;
        }
        var j = new JsonObject
        {
            ["id"] = id,
            ["label"] = text ?? (on && b.LabelOn is not null ? b.LabelOn : b.Label),
            ["icon"] = on && b.IconOn is not null ? b.IconOn : b.Icon,
            ["color"] = b.Color,
            ["background"] = on && b.BackgroundOn is not null ? b.BackgroundOn : b.Background,
            ["on"] = on,
        };
        image ??= b.Image;
        if (image is { Length: > 0 }) j["image"] = image;
        if (b.DoubleAction is not null) j["double"] = true;
        return j;
    }

    DeckButton? Find(string id)
    {
        // id = p{page}b{index}
        int bi = id.IndexOf('b');
        if (id.Length < 4 || id[0] != 'p' || bi < 2) return null;
        if (!int.TryParse(id.AsSpan(1, bi - 1), out int p) || !int.TryParse(id.AsSpan(bi + 1), out int i)) return null;
        if (p < 0 || p >= _config.Pages.Count) return null;
        var list = _config.Pages[p].Buttons;
        return i >= 0 && i < list.Count ? list[i] : null;
    }

    public async Task HandlePressAsync(string id, bool isLong, CancellationToken ct = default) =>
        await HandlePressAsync(id, isLong, false, ct).ConfigureAwait(false);

    public async Task HandlePressAsync(string id, bool isLong, bool isDouble, CancellationToken ct = default)
    {
        DeckButton? button;
        JsonObject? stateMsg = null;
        lock (_lock)
        {
            button = Find(id);
            if (button is null) return;
            bool alternate = (isLong && button.LongAction is not null) || (isDouble && button.DoubleAction is not null);
            if (button.Toggle && !alternate)
            {
                bool on = !_toggledOn.Remove(id);
                if (on) _toggledOn.Add(id);
                var j = ButtonJson(id, button);
                if (IsLive(button)) _liveSent[id] = j.ToJsonString();
                j["type"] = "state";
                stateMsg = j;
            }
        }
        if (stateMsg is not null) Outgoing?.Invoke(stateMsg);

        var action = isDouble && button.DoubleAction is not null ? button.DoubleAction
                   : isLong && button.LongAction is not null ? button.LongAction
                   : button.Action;
        await RunStepsAsync(action, ct).ConfigureAwait(false);
    }

    /// <summary>Exécute une action (ou une liste) comme si un bouton avait été appuyé.</summary>
    public async Task RunStepsAsync(JsonNode? action, CancellationToken ct = default)
    {
        foreach (var step in Steps(action))
        {
            var type = step["type"]?.GetValue<string>()?.ToLowerInvariant() ?? "";
            try
            {
                switch (type)
                {
                    case "page": GoToPage(step["to"]); break;
                    case "delay": await Task.Delay(step["ms"]?.GetValue<int>() ?? 100, ct).ConfigureAwait(false); break;
                    case "": break;
                    default: await _runner.RunAsync(type, step, ct).ConfigureAwait(false); break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log?.Invoke($"Action « {type} » en échec : {ex.Message}");
                Outgoing?.Invoke(new JsonObject { ["type"] = "toast", ["text"] = ex.Message, ["error"] = true });
            }
        }
    }

    static IEnumerable<JsonObject> Steps(JsonNode? action) => action switch
    {
        JsonObject o => new[] { o },
        JsonArray a => a.OfType<JsonObject>(),
        _ => Array.Empty<JsonObject>(),
    };

    void GoToPage(JsonNode? to)
    {
        int target;
        lock (_lock)
        {
            int count = _config.Pages.Count;
            var s = to is JsonValue v && v.TryGetValue<string>(out var str) ? str.ToLowerInvariant() : null;
            if (s == "back")
            {
                target = _history.Count > 0 ? _history.Pop() : FirstVisible();
            }
            else
            {
                target = s switch
                {
                    "next" => NextVisible(+1),
                    "prev" or "previous" => NextVisible(-1),
                    _ when s is not null && int.TryParse(s, out var n) => Math.Clamp(n, 0, count - 1),
                    _ when s is not null => IndexOfName(s) ?? _page,
                    _ => to is JsonValue nv && nv.TryGetValue<int>(out var idx) ? Math.Clamp(idx, 0, count - 1) : _page,
                };
                if (target != _page)
                {
                    _history.Push(_page);
                    while (_history.Count > 20) _history.TryPop(out _);
                }
            }
            _page = target;
        }
        Outgoing?.Invoke(new JsonObject { ["type"] = "page", ["index"] = target });
    }

    // sous _lock
    int FirstVisible()
    {
        for (int i = 0; i < _config.Pages.Count; i++) if (!_config.Pages[i].Hidden) return i;
        return 0;
    }

    // sous _lock : page visible suivante / précédente (les dossiers sont sautés)
    int NextVisible(int dir)
    {
        int count = _config.Pages.Count;
        for (int k = 1; k <= count; k++)
        {
            int i = ((_page + dir * k) % count + count) % count;
            if (!_config.Pages[i].Hidden) return i;
        }
        return _page;
    }

    // sous _lock : page désignée par son nom (« to »: "Stream")
    int? IndexOfName(string name)
    {
        for (int i = 0; i < _config.Pages.Count; i++)
            if (string.Equals(_config.Pages[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return null;
    }

    /// <summary>L'utilisateur a changé de page sur l'iPhone (balayage ou retour d'un dossier).</summary>
    public void PageShownOnDevice(int index)
    {
        lock (_lock) _page = Math.Clamp(index, 0, _config.Pages.Count - 1);
    }
}
