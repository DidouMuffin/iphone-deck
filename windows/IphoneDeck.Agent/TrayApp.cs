using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json.Nodes;
using IphoneDeck.Core;
using Microsoft.Win32;

namespace IphoneDeck.Agent;

/// <summary>Icône dans la zone de notification + cycle de vie de l'agent.</summary>
sealed class TrayApp : ApplicationContext
{
    readonly NotifyIcon _tray;
    readonly ToolStripMenuItem _statusItem = new("Démarrage…") { Enabled = false };
    readonly ToolStripMenuItem _startupItem = new("Lancer au démarrage de Windows");
    readonly ToolStripMenuItem _isletItem = new("Islet : pas lancé") { Enabled = false };
    readonly DeckController _controller;
    readonly IsletLink _islet;
    readonly ToolStripMenuItem _obsItem = new("OBS : pas connecté") { Enabled = false };
    readonly ObsClient _obs;
    readonly DeckHub _hub;
    DateTime _ignoreReloadUntil;
    readonly DeviceManager _manager;
    readonly CancellationTokenSource _cts = new();
    readonly SynchronizationContext _ui;
    readonly FileSystemWatcher _watcher;
    readonly System.Windows.Forms.Timer _reloadDebounce = new() { Interval = 400 };
    readonly Dictionary<DeckStatus, Icon> _icons = new();

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        Startup.EnableOnFirstRun();

        DeckConfig config;
        try { config = ConfigLoader.LoadOrCreate(Paths.Config); }
        catch (Exception ex)
        {
            Paths.Log($"Configuration invalide : {ex.Message}");
            MessageBox.Show($"config.json est invalide :\n{ex.Message}\n\nLa configuration par défaut est utilisée.",
                "iPhone Deck", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            config = ConfigLoader.Parse(ConfigLoader.DefaultConfigJson);
        }

        // Islet (l'île dynamique) : ses actions passent par le lien local, son état s'affiche sur les boutons
        _islet = new IsletLink();
        _islet.Log += Paths.Log;
        // OBS (mode Stream) : se connecte tout seul quand OBS est ouvert
        _obs = new ObsClient(() => WindowsPlatform.ObsSettings(_controller!.Config.ObsPort), WindowsPlatform.ObsRunning);
        _obs.Log += Paths.Log;
        _controller = new DeckController(config,
            new ObsActionRunner(_obs, new IsletActionRunner(_islet, new WindowsActionRunner())));
        _controller.Log += Paths.Log;
        _islet.Changed += () =>
        {
            _controller.ApplyIslet(_islet.State, _islet.Cover);
            _ui.Post(_ => _isletItem.Text = _islet.Connected ? "Islet : relié" : "Islet : pas lancé", null);
        };
        _obs.Changed += () => _ui.Post(_ => _obsItem.Text = _obs.Connected ? "OBS : relié (mode Stream)" : "OBS : pas connecté", null);
        // Config depuis l'iPhone, programmes, musique, stats
        _hub = new DeckHub(_controller, new WindowsPlatform(), Paths.Config, _islet, _obs);
        _hub.Log += Paths.Log;
        _hub.ConfigSaved += () => _ignoreReloadUntil = DateTime.UtcNow.AddSeconds(2);
        _manager = new DeviceManager(_controller);
        _manager.Log += Paths.Log;
        _manager.StatusChanged += s => _ui.Post(_ => ShowStatus(s), null);

        foreach (DeckStatus s in Enum.GetValues<DeckStatus>()) _icons[s] = MakeIcon(s);

        _startupItem.Checked = Startup.IsEnabled;
        _startupItem.Click += (_, _) => { Startup.Set(!Startup.IsEnabled); _startupItem.Checked = Startup.IsEnabled; };

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(_isletItem);
        menu.Items.Add(_obsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Modifier les boutons (config.json)", null, (_, _) => Open(Paths.Config, notepad: true));
        menu.Items.Add("Ouvrir le dossier de configuration", null, (_, _) => Open(Paths.Dir));
        menu.Items.Add("Voir le journal", null, (_, _) => Open(Paths.LogFile, notepad: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Mettre l'iPhone en veille", null, (_, _) => _ = _manager.SendAsync(new JsonObject { ["type"] = "sleep" }));
        menu.Items.Add("Réveiller l'iPhone", null, (_, _) => _ = _manager.SendAsync(new JsonObject { ["type"] = "wake" }));
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quitter", null, (_, _) => Quit());

        _tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => Open(Paths.Config, notepad: true);
        ShowStatus(DeckStatus.NoService);

        // Rechargement automatique de la configuration
        _watcher = new FileSystemWatcher(Paths.Dir, "config.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        _watcher.Changed += (_, _) => _ui.Post(_ => { _reloadDebounce.Stop(); _reloadDebounce.Start(); }, null);
        _watcher.Renamed += (_, _) => _ui.Post(_ => { _reloadDebounce.Stop(); _reloadDebounce.Start(); }, null);
        _reloadDebounce.Tick += (_, _) => { _reloadDebounce.Stop(); ReloadConfig(); };

        // Veille de l'iPhone avec Windows
        SystemEvents.SessionEnding += (_, _) => SendSleepNow();
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Suspend) SendSleepNow(); };
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (!_controller.Config.SleepOnLock) return;
            if (e.Reason is SessionSwitchReason.SessionLock) _ = _manager.SendAsync(new JsonObject { ["type"] = "sleep" });
            if (e.Reason is SessionSwitchReason.SessionUnlock) _ = _manager.SendAsync(new JsonObject { ["type"] = "wake" });
        };

        Paths.Log("Agent démarré");
        _ = Task.Run(() => _manager.RunAsync(_cts.Token));
        _ = Task.Run(() => _islet.RunAsync(_cts.Token));
        _ = Task.Run(() => _obs.RunAsync(_cts.Token));
        _ = Task.Run(() => _hub.RunAsync(_cts.Token));
    }

    void ReloadConfig()
    {
        // l'iPhone vient d'écrire config.json lui-même : déjà appliqué
        if (DateTime.UtcNow < _ignoreReloadUntil) return;
        try
        {
            _controller.UpdateConfig(ConfigLoader.LoadOrCreate(Paths.Config));
            Paths.Log("Configuration rechargée");
            _tray.ShowBalloonTip(1500, "iPhone Deck", "Configuration rechargée", ToolTipIcon.None);
        }
        catch (Exception ex)
        {
            Paths.Log($"Configuration invalide : {ex.Message}");
            _tray.ShowBalloonTip(4000, "iPhone Deck : erreur dans config.json", ex.Message, ToolTipIcon.Warning);
        }
    }

    void SendSleepNow()
    {
        try { _manager.SendAsync(new JsonObject { ["type"] = "sleep" }).Wait(1000); } catch { }
    }

    void ShowStatus(DeckStatus s)
    {
        string text = s switch
        {
            DeckStatus.NoService => "Service Apple introuvable (installez « Appareils Apple »)",
            DeckStatus.WaitingForIphone => "En attente de l'iPhone (branchez le câble)",
            DeckStatus.WaitingForApp => "iPhone branché : ouvrez l'app Deck",
            DeckStatus.Connected => "Connecté",
            _ => s.ToString(),
        };
        _statusItem.Text = text;
        _tray.Text = ("iPhone Deck : " + text) is var t && t.Length > 63 ? t[..63] : t;
        _tray.Icon = _icons[s];
    }

    static Icon MakeIcon(DeckStatus s)
    {
        var accent = s switch
        {
            DeckStatus.Connected => Color.FromArgb(52, 199, 89),
            DeckStatus.WaitingForApp => Color.FromArgb(255, 159, 10),
            DeckStatus.WaitingForIphone => Color.FromArgb(142, 142, 147),
            _ => Color.FromArgb(255, 69, 58),
        };
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var body = new SolidBrush(Color.FromArgb(235, 235, 240));
            using var dot = new SolidBrush(accent);
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 3; c++)
                    g.FillRectangle(r == 1 && c == 2 ? dot : body, 2 + c * 10, 7 + r * 10, 8, 8);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    static void Open(string path, bool notepad = false)
    {
        try
        {
            if (notepad) Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "iPhone Deck"); }
    }

    void Quit()
    {
        SendSleepNow();
        _cts.Cancel();
        _tray.Visible = false;
        _tray.Dispose();
        _watcher.Dispose();
        Paths.Log("Agent arrêté");
        ExitThread();
    }
}
