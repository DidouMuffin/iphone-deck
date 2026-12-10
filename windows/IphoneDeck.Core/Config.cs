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
    /// <summary>Boutons en verre (Liquid Glass sous iOS 26, verre dépoli avant).</summary>
    public bool Glass { get; set; } = true;
    /// <summary>Vibrations à chaque appui.</summary>
    public bool Haptics { get; set; } = true;
    /// <summary>Passer tout seul en mode Stream quand OBS est détecté.</summary>
    public bool AutoStream { get; set; } = true;
    /// <summary>Fond d'écran : image JPEG en base64 (choisie depuis l'iPhone).</summary>
    public string? Wallpaper { get; set; }
    /// <summary>Couleur de fond (#RRGGBB) quand il n'y a pas d'image.</summary>
    public string? WallpaperColor { get; set; }
    /// <summary>Port d'obs-websocket (0 = celui de la config d'OBS, sinon 4455).</summary>
    public int ObsPort { get; set; }
    public List<DeckPage> Pages { get; set; } = new();
}

public sealed class DeckPage
{
    public string Name { get; set; } = "Page";
    /// <summary>Page « dossier » : absente du balayage, ouverte par un bouton (action page).</summary>
    public bool Hidden { get; set; }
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
    /// <summary>Affiche l'état d'Islet sur le bouton : "media", "liked", "live", "scene:Jeu"… (voir docs/configuration.md).</summary>
    public string? Islet { get; set; }
    /// <summary>Affiche une info en direct : "cpu", "ram", "clock", "volume", "media", "obs.live", "obs.scene:Jeu"…</summary>
    public string? Show { get; set; }
    /// <summary>Image du bouton (PNG ou JPEG en base64), ex. l'icône d'un programme ou une photo.</summary>
    public string? Image { get; set; }
    /// <summary>Une action, ou une liste d'actions exécutées dans l'ordre.</summary>
    public JsonNode? Action { get; set; }
    /// <summary>Action optionnelle pour un appui long.</summary>
    public JsonNode? LongAction { get; set; }
    /// <summary>Action optionnelle pour un double appui.</summary>
    public JsonNode? DoubleAction { get; set; }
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

    /// <summary>Limites pour une config reçue de l'iPhone (le fichier reste raisonnable).</summary>
    public const int MaxImageChars = 512 * 1024, MaxWallpaperChars = 3 * 1024 * 1024, MaxButtons = 48, MaxPages = 30;

    /// <summary>Config en JSON (pour l'envoyer à l'iPhone ou l'écrire dans config.json).</summary>
    public static JsonObject ToJson(DeckConfig cfg) =>
        (JsonObject)JsonSerializer.SerializeToNode(cfg, Options)!;

    /// <summary>
    /// Vérifie une config envoyée par l'iPhone. Renvoie la config prête à l'emploi,
    /// ou lève une exception au message lisible.
    /// </summary>
    public static DeckConfig Validate(JsonNode? node)
    {
        if (node is not JsonObject o) throw new InvalidDataException("Configuration manquante");
        var cfg = Parse(o.ToJsonString());
        if (cfg.Pages.Count > MaxPages) throw new InvalidDataException($"Trop de pages (maximum {MaxPages})");
        if (cfg.Wallpaper is { Length: > MaxWallpaperChars }) throw new InvalidDataException("Fond d'écran trop lourd");
        foreach (var p in cfg.Pages)
        {
            if (p.Buttons.Count > MaxButtons) throw new InvalidDataException($"Trop de boutons sur « {p.Name} »");
            foreach (var b in p.Buttons)
                if (b?.Image is { Length: > MaxImageChars }) throw new InvalidDataException($"Image trop lourde sur « {b.Label} »");
        }
        return cfg;
    }

    /// <summary>
    /// Écrit config.json sans risque : copie de l'ancien fichier dans config.json.bak,
    /// écriture dans un fichier temporaire puis remplacement.
    /// </summary>
    public static void Save(string path, DeckConfig cfg)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = "// Configuration d'iPhone Deck, modifiée depuis l'iPhone le "
                   + DateTime.Now.ToString("dd/MM/yyyy HH:mm") + ". Ancienne version : config.json.bak\n"
                   + ToJson(cfg).ToJsonString(Options);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, path);
    }

    public const string DefaultConfigJson = """
    {
      // Configuration d'iPhone Deck. Le fichier est rechargé automatiquement à chaque enregistrement.
      // Icônes : noms SF Symbols (app « SF Symbols » ou https://hotpot.ai/free-icons?s=sfSymbols) ou un emoji.
      // Actions : hotkey, launch, url, media, text, powershell, page, islet (voir docs/configuration.md).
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
            { "label": "PowerShell", "icon": "terminal.fill", "action": { "type": "launch", "path": "powershell.exe" } },
            { "label": "Islet", "icon": "capsule.fill", "background": "#3A3F4B", "action": { "type": "page", "to": 2 } }
          ]
        },
        {
          // Boutons reliés à Islet : il doit être lancé (sinon les boutons restent au repos).
          "name": "Islet",
          "buttons": [
            { "label": "Musique", "icon": "music.note", "islet": "media", "action": { "type": "islet", "do": "playpause" },
              "longAction": { "type": "islet", "do": "page", "page": "music" } },
            { "label": "Précédent", "icon": "backward.fill", "action": { "type": "islet", "do": "previous" } },
            { "label": "Lecture", "icon": "play.fill", "iconOn": "pause.fill", "labelOn": "Pause", "islet": "playing",
              "action": { "type": "islet", "do": "playpause" } },
            { "label": "Suivant", "icon": "forward.fill", "action": { "type": "islet", "do": "next" } },
            { "label": "J'aime", "icon": "heart", "iconOn": "heart.fill", "backgroundOn": "#1DB954", "islet": "liked",
              "action": { "type": "islet", "do": "like" } },

            { "label": "Vinyle", "icon": "opticaldisc.fill", "action": { "type": "islet", "do": "vinyl", "random": true },
              "longAction": { "type": "islet", "do": "page", "page": "vinyl" } },
            { "label": "Films", "icon": "film.fill", "islet": "film", "action": { "type": "islet", "do": "page", "page": "films" } },
            { "label": "10 min", "icon": "timer", "backgroundOn": "#8E5BD9", "islet": "timer",
              "action": { "type": "islet", "do": "timer", "minutes": 10 }, "longAction": { "type": "islet", "do": "timerreset" } },
            { "label": "Discord", "icon": "mic.fill", "iconOn": "mic.slash.fill", "backgroundOn": "#B3261E", "islet": "discord.mute",
              "action": { "type": "hotkey", "keys": "CTRL+SHIFT+M" } },
            { "label": "Ouvrir l'île", "icon": "capsule.fill", "action": { "type": "islet", "do": "toggle" } },

            { "label": "Début", "icon": "flag.fill", "backgroundOn": "#B3261E", "islet": "scene:debut",
              "action": { "type": "islet", "do": "scene", "name": "debut" } },
            { "label": "Jeu", "icon": "gamecontroller.fill", "backgroundOn": "#B3261E", "islet": "scene:jeu",
              "action": { "type": "islet", "do": "scene", "name": "jeu" } },
            { "label": "Pause", "icon": "cup.and.saucer.fill", "backgroundOn": "#B3261E", "islet": "scene:pause",
              "action": { "type": "islet", "do": "scene", "name": "pause" } },
            { "label": "Hors live", "icon": "dot.radiowaves.left.and.right", "backgroundOn": "#E5322D", "islet": "live",
              "action": { "type": "islet", "do": "page", "page": "dash" } },
            { "label": "Retour", "icon": "chevron.left.2", "background": "#3A3F4B", "action": { "type": "page", "to": 0 } }
          ]
        }
      ]
    }
    """;
}
