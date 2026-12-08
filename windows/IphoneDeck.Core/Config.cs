using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace IphoneDeck.Core;

public sealed class DeckConfig
{
    public int Cols { get; set; } = 5;
    public int Rows { get; set; } = 3;
    /// <summary>Luminosité de l'écran quand il est allumé (0 à 1).</summary>
    public double Brightness { get; set; } = 0.8;
    /// <summary>Mettre l'iPhone en veille quand la session Windows est verrouillée.</summary>
    public bool SleepOnLock { get; set; } = true;
    public List<DeckPage> Pages { get; set; } = new();
}

public sealed class DeckPage
{
    public string Name { get; set; } = "Page";
    public List<DeckButton?> Buttons { get; set; } = new();
}

public sealed class DeckButton
{
    public string? Label { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public string? Background { get; set; }
    /// <summary>Bouton à deux états : chaque appui bascule entre normal et actif.</summary>
    public bool Toggle { get; set; }
    public string? LabelOn { get; set; }
    public string? IconOn { get; set; }
    public string? BackgroundOn { get; set; }
    /// <summary>Une action, ou une liste d'actions exécutées dans l'ordre.</summary>
    public JsonNode? Action { get; set; }
    /// <summary>Action optionnelle pour un appui long.</summary>
    public JsonNode? LongAction { get; set; }
}

public static class ConfigLoader
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static DeckConfig Parse(string json)
    {
        var cfg = JsonSerializer.Deserialize<DeckConfig>(json, Options) ?? new DeckConfig();
        cfg.Cols = Math.Clamp(cfg.Cols, 1, 8);
        cfg.Rows = Math.Clamp(cfg.Rows, 1, 6);
        cfg.Brightness = Math.Clamp(cfg.Brightness, 0.05, 1.0);
        if (cfg.Pages.Count == 0) cfg.Pages.Add(new DeckPage { Name = "Vide" });
        return cfg;
    }

    public static DeckConfig LoadOrCreate(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, DefaultConfigJson);
        }
        return Parse(File.ReadAllText(path));
    }

    public const string DefaultConfigJson = """
    {
      // Configuration d'iPhone Deck. Le fichier est rechargé automatiquement à chaque enregistrement.
      // Icônes : noms SF Symbols (app « SF Symbols » ou https://hotpot.ai/free-icons?s=sfSymbols) ou un emoji.
      // Actions : hotkey, launch, url, media, text, powershell, page (voir docs/configuration.md).
      "cols": 5,
      "rows": 3,
      "brightness": 0.8,
      "sleepOnLock": true,
      "pages": [
        {
          "name": "Principal",
          "buttons": [
            { "label": "Lecture", "icon": "playpause.fill", "action": { "type": "media", "key": "playpause" } },
            { "label": "Précédent", "icon": "backward.fill", "action": { "type": "media", "key": "previous" } },
            { "label": "Suivant", "icon": "forward.fill", "action": { "type": "media", "key": "next" } },
            { "label": "Volume -", "icon": "speaker.wave.1.fill", "action": { "type": "media", "key": "volumedown" } },
            { "label": "Volume +", "icon": "speaker.wave.3.fill", "action": { "type": "media", "key": "volumeup" } },

            { "label": "Muet", "icon": "speaker.fill", "iconOn": "speaker.slash.fill", "backgroundOn": "#B3261E",
              "toggle": true, "action": { "type": "media", "key": "mute" } },
            { "label": "Micro", "icon": "mic.fill", "iconOn": "mic.slash.fill", "backgroundOn": "#B3261E",
              "toggle": true, "action": { "type": "hotkey", "keys": "CTRL+SHIFT+M" } },
            { "label": "Capture", "icon": "camera.viewfinder", "action": { "type": "hotkey", "keys": "WIN+SHIFT+S" } },
            { "label": "Bureau", "icon": "macwindow.on.rectangle", "action": { "type": "hotkey", "keys": "WIN+D" } },
            { "label": "Verrouiller", "icon": "lock.fill", "action": { "type": "hotkey", "keys": "WIN+L" } },

            { "label": "Explorateur", "icon": "folder.fill", "action": { "type": "launch", "path": "explorer.exe" } },
            { "label": "Navigateur", "icon": "globe", "action": { "type": "url", "url": "https://www.google.com" } },
            { "label": "Calculatrice", "icon": "plus.forwardslash.minus", "action": { "type": "launch", "path": "calc.exe" } },
            { "label": "Gestionnaire", "icon": "chart.bar.xaxis", "action": { "type": "hotkey", "keys": "CTRL+SHIFT+ESC" } },
            { "label": "Page 2", "icon": "chevron.right.2", "background": "#3A3F4B", "action": { "type": "page", "to": "next" } }
          ]
        },
        {
          "name": "Page 2",
          "buttons": [
            { "label": "Retour", "icon": "chevron.left.2", "background": "#3A3F4B", "action": { "type": "page", "to": 0 } },
            { "label": "Bonjour", "icon": "👋", "action": { "type": "text", "text": "Bonjour !" } },
            { "label": "PowerShell", "icon": "terminal.fill", "action": { "type": "launch", "path": "powershell.exe" } }
          ]
        }
      ]
    }
    """;
}
