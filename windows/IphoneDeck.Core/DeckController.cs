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
    DeckConfig _config;
    int _page;

    /// <summary>Messages à envoyer à l'iPhone (state, page, layout).</summary>
    public event Action<JsonObject>? Outgoing;
    public event Action<string>? Log;

    public DeckController(DeckConfig config, IActionRunner runner)
    {
        _config = config;
        _runner = runner;
    }

    public DeckConfig Config { get { lock (_lock) return _config; } }
    public int CurrentPage { get { lock (_lock) return _page; } }

    public static string ButtonId(int page, int index) => $"p{page}b{index}";

    public void UpdateConfig(DeckConfig config)
    {
        lock (_lock)
        {
            _config = config;
            _page = Math.Clamp(_page, 0, config.Pages.Count - 1);
            _toggledOn.RemoveWhere(id => Find(id) is null);
        }
        Outgoing?.Invoke(BuildLayout());
    }

    public JsonObject BuildLayout()
    {
        lock (_lock)
        {
            var pages = new JsonArray();
            for (int p = 0; p < _config.Pages.Count; p++)
            {
                var buttons = new JsonArray();
                var list = _config.Pages[p].Buttons;
                for (int i = 0; i < list.Count; i++)
                    buttons.Add(list[i] is { } b ? ButtonJson(ButtonId(p, i), b, _toggledOn.Contains(ButtonId(p, i))) : null);
                pages.Add(new JsonObject { ["name"] = _config.Pages[p].Name, ["buttons"] = buttons });
            }
            return new JsonObject
            {
                ["type"] = "layout",
                ["cols"] = _config.Cols,
                ["rows"] = _config.Rows,
                ["page"] = _page,
                ["brightness"] = _config.Brightness,
                ["pages"] = pages,
            };
        }
    }

    static JsonObject ButtonJson(string id, DeckButton b, bool on) => new()
    {
        ["id"] = id,
        ["label"] = on && b.LabelOn is not null ? b.LabelOn : b.Label,
        ["icon"] = on && b.IconOn is not null ? b.IconOn : b.Icon,
        ["color"] = b.Color,
        ["background"] = on && b.BackgroundOn is not null ? b.BackgroundOn : b.Background,
        ["on"] = on,
    };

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

    public async Task HandlePressAsync(string id, bool isLong, CancellationToken ct = default)
    {
        DeckButton? button;
        JsonObject? stateMsg = null;
        lock (_lock)
        {
            button = Find(id);
            if (button is null) return;
            if (button.Toggle && !(isLong && button.LongAction is not null))
            {
                bool on = !_toggledOn.Remove(id);
                if (on) _toggledOn.Add(id);
                var j = ButtonJson(id, button, on);
                j["type"] = "state";
                stateMsg = j;
            }
        }
        if (stateMsg is not null) Outgoing?.Invoke(stateMsg);

        var action = isLong && button.LongAction is not null ? button.LongAction : button.Action;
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
            var s = to is JsonValue v && v.TryGetValue<string>(out var str) ? str : null;
            target = s switch
            {
                "next" => (_page + 1) % count,
                "prev" or "previous" => (_page - 1 + count) % count,
                _ => to is JsonValue n && n.TryGetValue<int>(out var idx) ? Math.Clamp(idx, 0, count - 1) : _page,
            };
            _page = target;
        }
        Outgoing?.Invoke(new JsonObject { ["type"] = "page", ["index"] = target });
    }

    /// <summary>L'utilisateur a changé de page en glissant sur l'iPhone.</summary>
    public void PageShownOnDevice(int index)
    {
        lock (_lock) _page = Math.Clamp(index, 0, _config.Pages.Count - 1);
    }
}
