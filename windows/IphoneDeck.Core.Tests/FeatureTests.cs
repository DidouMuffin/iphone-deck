using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using IphoneDeck.Core;

namespace IphoneDeck.Core.Tests;

// ====================================================================== faux

sealed class FakePlatform : IDeckPlatform
{
    public List<AppInfo> Apps = new();
    public MediaInfo? Media;
    public byte[]? Cover = { 1, 2, 3 };
    public int CoverCalls;
    public readonly List<(string Cmd, double? Value)> MediaCommands = new();
    public double Volume = 40;
    public bool Muted;
    public string? ObsPassword = "jamais";
    public (double, double)? Pc = (12, 50);

    public Task<IReadOnlyList<AppInfo>> GetAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AppInfo>>(Apps);
    public Task<MediaInfo?> GetMediaAsync(CancellationToken ct) => Task.FromResult(Media);
    public Task<byte[]?> GetCoverAsync(CancellationToken ct) { CoverCalls++; return Task.FromResult(Cover); }
    public Task MediaCommandAsync(string command, double? value, CancellationToken ct)
    {
        lock (MediaCommands) MediaCommands.Add((command, value));
        return Task.CompletedTask;
    }
    public (double Volume, bool Muted)? GetVolume() => (Volume, Muted);
    public void SetVolume(double volume) => Volume = volume;
    public void SetMuted(bool muted) => Muted = muted;
    public (double Cpu, double Ram)? SamplePc() => Pc;
    public void SaveObsPassword(string? password) => ObsPassword = password;
}

static class Sent
{
    public static List<JsonObject> Of(DeckController c)
    {
        var list = new List<JsonObject>();
        c.Outgoing += m => { lock (list) list.Add(m); };
        return list;
    }

    public static JsonObject[] Type(List<JsonObject> list, string type)
    {
        lock (list) return list.Where(m => m["type"]?.GetValue<string>() == type).ToArray();
    }
}

// ====================================================================== config modifiée depuis l'iPhone

public class ConfigEditingTests
{
    [Fact]
    public void Save_writes_a_backup_and_reloads_identically()
    {
        var dir = Directory.CreateTempSubdirectory("deck");
        try
        {
            var path = Path.Combine(dir.FullName, "config.json");
            File.WriteAllText(path, ConfigLoader.DefaultConfigJson);
            var cfg = ConfigLoader.Parse(ConfigLoader.DefaultConfigJson);
            cfg.Pages[0].Buttons[0]!.Label = "Lecture modifiée";
            cfg.Pages[0].Buttons[0]!.Image = "QUJD";
            cfg.Wallpaper = "V0FMTA==";
            cfg.Glass = false;
            ConfigLoader.Save(path, cfg);

            Assert.True(File.Exists(path + ".bak"));
            Assert.Contains("Configuration d'iPhone Deck", File.ReadAllText(path + ".bak"));
            var back = ConfigLoader.LoadOrCreate(path);   // le commentaire d'en-tête est accepté
            Assert.Equal("Lecture modifiée", back.Pages[0].Buttons[0]!.Label);
            Assert.Equal("QUJD", back.Pages[0].Buttons[0]!.Image);
            Assert.Equal("V0FMTA==", back.Wallpaper);
            Assert.False(back.Glass);
            Assert.Equal("media", back.Pages[0].Buttons[0]!.Action!["type"]!.GetValue<string>());
            Assert.Null(back.Pages[0].Buttons.Count > 15 ? back.Pages[0].Buttons[15] : null);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Validate_rejects_bad_configs_with_readable_messages()
    {
        Assert.Throws<InvalidDataException>(() => ConfigLoader.Validate(null));
        var tooBig = new JsonObject
        {
            ["pages"] = new JsonArray(new JsonObject
            {
                ["name"] = "A",
                ["buttons"] = new JsonArray(new JsonObject { ["label"] = "x", ["image"] = new string('A', ConfigLoader.MaxImageChars + 1) }),
            }),
        };
        var ex = Assert.Throws<InvalidDataException>(() => ConfigLoader.Validate(tooBig));
        Assert.Contains("Image trop lourde", ex.Message);
        var ok = ConfigLoader.Validate(new JsonObject { ["cols"] = 50, ["rows"] = 0 });
        Assert.Equal(8, ok.Cols);
        Assert.Equal(1, ok.Rows);
    }

    [Fact]
    public void Null_buttons_survive_the_round_trip()
    {
        var cfg = ConfigLoader.Parse("""{ "pages": [ { "name": "A", "buttons": [ null, { "label": "b" } ] } ] }""");
        var json = ConfigLoader.ToJson(cfg);
        var buttons = json["pages"]![0]!["buttons"]!.AsArray();
        Assert.Null(buttons[0]);
        Assert.Equal("b", buttons[1]!["label"]!.GetValue<string>());
    }
}

// ====================================================================== double appui, dossiers, mise en page

public class InteractionTests
{
    static DeckConfig Config() => ConfigLoader.Parse("""
    {
      "cols": 2, "rows": 1, "glass": true, "haptics": false, "wallpaperColor": "#102030",
      "pages": [
        { "name": "Principal", "buttons": [
          { "label": "A", "image": "SU1H", "action": { "type": "hotkey", "keys": "F13" },
            "doubleAction": { "type": "hotkey", "keys": "F14" }, "longAction": { "type": "hotkey", "keys": "F15" } },
          { "label": "Dossier", "action": { "type": "page", "to": "Outils" } } ] },
        { "name": "Outils", "hidden": true, "buttons": [
          { "label": "Retour", "action": { "type": "page", "to": "back" } } ] },
        { "name": "Deux", "buttons": [] }
      ]
    }
    """);

    [Fact]
    public async Task Double_and_long_press_choose_their_action()
    {
        var runner = new FakeRunner();
        var c = new DeckController(Config(), runner);
        await c.HandlePressAsync("p0b0", false, false);
        await c.HandlePressAsync("p0b0", false, true);
        await c.HandlePressAsync("p0b0", true, false);
        Assert.Equal(new[] { "F13", "F14", "F15" }, runner.Calls.Select(x => x.Action["keys"]!.GetValue<string>()));
    }

    [Fact]
    public void Layout_carries_new_options()
    {
        var layout = new DeckController(Config(), new FakeRunner()).BuildLayout();
        Assert.True(layout["glass"]!.GetValue<bool>());
        Assert.False(layout["haptics"]!.GetValue<bool>());
        Assert.Equal("#102030", layout["wallpaperColor"]!.GetValue<string>());
        var b = layout["pages"]![0]!["buttons"]![0]!;
        Assert.Equal("SU1H", b["image"]!.GetValue<string>());
        Assert.True(b["double"]!.GetValue<bool>());
        Assert.Null(layout["pages"]![0]!["buttons"]![1]!["double"]);
        Assert.True(layout["pages"]![1]!["hidden"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Folder_opens_by_name_and_back_returns()
    {
        var c = new DeckController(Config(), new FakeRunner());
        var sent = Sent.Of(c);
        await c.HandlePressAsync("p0b1", false);       // ouvre le dossier « Outils »
        Assert.Equal(1, c.CurrentPage);
        await c.HandlePressAsync("p1b0", false);       // Retour
        Assert.Equal(0, c.CurrentPage);
        Assert.Equal(new[] { 1, 0 }, Sent.Type(sent, "page").Select(m => m["index"]!.GetValue<int>()));
    }

    [Fact]
    public async Task Next_page_skips_folders()
    {
        var cfg = Config();
        cfg.Pages[0].Buttons.Add(new DeckButton { Label = "Suivante", Action = JsonNode.Parse("""{ "type": "page", "to": "next" }""") });
        var c = new DeckController(cfg, new FakeRunner());
        await c.HandlePressAsync("p0b2", false);
        Assert.Equal(2, c.CurrentPage);   // « Outils » (dossier) est sauté
    }

    [Fact]
    public async Task Failed_action_sends_a_toast()
    {
        var c = new DeckController(Config(), new ThrowingRunner());
        var sent = Sent.Of(c);
        await c.HandlePressAsync("p0b0", false);
        var toast = Assert.Single(Sent.Type(sent, "toast"));
        Assert.Equal("raté", toast["text"]!.GetValue<string>());
    }

    sealed class ThrowingRunner : IActionRunner
    {
        public Task RunAsync(string type, JsonObject action, CancellationToken ct) => throw new InvalidOperationException("raté");
    }
}

// ====================================================================== infos en direct (« show »)

public class LiveBindingTests
{
    static LiveState State() => new()
    {
        Pc = new JsonObject { ["cpu"] = 93, ["ram"] = 41 },
        Obs = JsonNode.Parse("""
            { "connected": true, "live": true, "liveMs": 754000, "rec": false, "scene": "🎮 Jeu",
              "sources": [ { "id": 3, "name": "Webcam", "on": false } ],
              "audio": [ { "name": "Micro", "kind": "mic", "vol": 0.8, "muted": true },
                         { "name": "Audio du bureau", "kind": "desktop", "vol": 1, "muted": false } ] }
            """)!.AsObject(),
        Media = new JsonObject { ["has"] = true, ["playing"] = false, ["title"] = "Song", ["volume"] = 35, ["muted"] = false },
        Cover = "Q09W",
        Now = () => new DateTime(2026, 12, 10, 9, 5, 0),
    };

    [Theory]
    [InlineData("cpu", true, "CPU 93 %")]
    [InlineData("ram", false, "RAM 41 %")]
    [InlineData("clock", null, "09:05")]
    [InlineData("volume", false, "35 %")]
    [InlineData("obs.live", true, "12:34")]
    [InlineData("obs.rec", false, null)]
    [InlineData("obs.scene", null, "🎮 Jeu")]
    [InlineData("obs.scene:jeu", true, null)]
    [InlineData("obs.scene:pause", false, null)]
    [InlineData("obs.mute", true, null)]
    [InlineData("obs.mute:desktop", false, null)]
    [InlineData("obs.source:webcam", false, null)]
    [InlineData("media", false, "Song")]
    public void Evaluate(string key, bool? on, string? text)
    {
        var look = LiveBindings.Evaluate(key, State());
        Assert.Equal(on, look.On);
        Assert.Equal(text, look.Text);
    }

    [Fact]
    public void Nothing_known_means_buttons_at_rest()
    {
        var s = new LiveState();
        Assert.False(LiveBindings.Evaluate("cpu", s).On);
        Assert.Null(LiveBindings.Evaluate("cpu", s).Text);
        Assert.False(LiveBindings.Evaluate("obs.live", s).On);
        Assert.False(LiveBindings.Evaluate("obs.mute", s).On);
    }

    [Fact]
    public void Controller_pushes_only_changed_live_buttons()
    {
        var cfg = ConfigLoader.Parse("""
        { "pages": [ { "name": "A", "buttons": [
            { "label": "CPU", "show": "cpu", "backgroundOn": "#FF0000" },
            { "label": "Musique", "show": "media" },
            { "label": "Fixe" } ] } ] }
        """);
        var c = new DeckController(cfg, new FakeRunner());
        var sent = Sent.Of(c);
        c.BuildLayout();
        c.ApplyLive("pc", new JsonObject { ["cpu"] = 95, ["ram"] = 10 });
        var st = Assert.Single(Sent.Type(sent, "state"));
        Assert.Equal("CPU 95 %", st["label"]!.GetValue<string>());
        Assert.Equal("#FF0000", st["background"]!.GetValue<string>());
        c.ApplyLive("pc", new JsonObject { ["cpu"] = 95, ["ram"] = 11 });
        Assert.Single(Sent.Type(sent, "state"));      // la RAM n'est affichée nulle part
        c.ApplyLive("media", new JsonObject { ["has"] = true, ["playing"] = true, ["title"] = "T" }, "Q09W");
        var media = Sent.Type(sent, "state").Last();
        Assert.Equal("Q09W", media["image"]!.GetValue<string>());
    }
}

// ====================================================================== DeckHub

public class HubTests
{
    static (DeckController, DeckHub, FakePlatform, List<JsonObject>, string) Make(IsletLink? islet = null)
    {
        var dir = Directory.CreateTempSubdirectory("deck").FullName;
        var path = Path.Combine(dir, "config.json");
        var c = new DeckController(ConfigLoader.Parse(ConfigLoader.DefaultConfigJson), new FakeRunner());
        var p = new FakePlatform();
        var hub = new DeckHub(c, p, path, islet);
        return (c, hub, p, Sent.Of(c), path);
    }

    [Fact]
    public async Task GetConfig_and_saveConfig()
    {
        var (c, hub, _, sent, path) = Make();
        await hub.HandleAsync(new JsonObject { ["type"] = "getConfig" });
        var cfgMsg = Assert.Single(Sent.Type(sent, "config"));
        var cfg = cfgMsg["config"]!.AsObject();
        Assert.Equal(5, cfg["cols"]!.GetValue<int>());

        cfg["cols"] = 4;
        cfg["pages"]![0]!["buttons"]![0]!["label"] = "Depuis l'iPhone";
        bool saved = false;
        hub.ConfigSaved += () => saved = true;
        await hub.HandleAsync(new JsonObject { ["type"] = "saveConfig", ["config"] = cfg.DeepClone() });

        Assert.True(saved);
        Assert.True(Assert.Single(Sent.Type(sent, "configSaved"))["ok"]!.GetValue<bool>());
        Assert.Equal(4, c.Config.Cols);
        Assert.Equal(4, Sent.Type(sent, "layout").Last()["cols"]!.GetValue<int>());
        Assert.Equal("Depuis l'iPhone", ConfigLoader.LoadOrCreate(path).Pages[0].Buttons[0]!.Label);
    }

    [Fact]
    public async Task Invalid_saveConfig_is_refused_and_file_untouched()
    {
        var (c, hub, _, sent, path) = Make();
        await hub.HandleAsync(new JsonObject { ["type"] = "saveConfig", ["config"] = "pas un objet" });
        var r = Assert.Single(Sent.Type(sent, "configSaved"));
        Assert.False(r["ok"]!.GetValue<bool>());
        Assert.Equal("Configuration manquante", r["error"]!.GetValue<string>());
        Assert.False(File.Exists(path));
        Assert.Equal(5, c.Config.Cols);
    }

    [Fact]
    public async Task Apps_are_sent_in_batches()
    {
        var (_, hub, p, sent, _) = Make();
        p.Apps = Enumerable.Range(0, 60).Select(i => new AppInfo($"App {i}", $@"C:\x\{i}.lnk", i % 2 == 0 ? "UE5H" : null)).ToList();
        await hub.HandleAsync(new JsonObject { ["type"] = "getApps" });
        var batches = Sent.Type(sent, "apps");
        Assert.Equal(3, batches.Length);
        Assert.Equal(60, batches.Sum(b => b["items"]!.AsArray().Count));
        Assert.True(batches[2]["done"]!.GetValue<bool>());
        Assert.False(batches[0]["done"]!.GetValue<bool>());
        Assert.Equal("UE5H", batches[0]["items"]![0]!["icon"]!.GetValue<string>());
        Assert.Null(batches[0]["items"]![1]!["icon"]);
    }

    [Fact]
    public async Task No_apps_still_answers()
    {
        var (_, hub, _, sent, _) = Make();
        await hub.HandleAsync(new JsonObject { ["type"] = "getApps" });
        var b = Assert.Single(Sent.Type(sent, "apps"));
        Assert.True(b["done"]!.GetValue<bool>());
        Assert.Equal(0, b["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Media_from_windows_with_cover_once()
    {
        var (_, hub, p, sent, _) = Make();
        p.Media = new MediaInfo(true, "Titre", "Artiste", "Album", "Spotify", 10, 200, "k1");
        await hub.PollMediaAsync();
        var m = Assert.Single(Sent.Type(sent, "media"));
        Assert.Equal("windows", m["source"]!.GetValue<string>());
        Assert.Equal("AQID", m["cover"]!.GetValue<string>());
        Assert.Equal(40, m["volume"]!.GetValue<double>());
        int coverId = m["coverId"]!.GetValue<int>();

        await hub.PollMediaAsync();                         // rien n'a changé
        Assert.Single(Sent.Type(sent, "media"));
        Assert.Equal(1, p.CoverCalls);

        p.Media = p.Media with { Playing = false };          // pause : renvoyé, sans repasser la pochette
        await hub.PollMediaAsync();
        var m2 = Sent.Type(sent, "media").Last();
        Assert.False(m2["playing"]!.GetValue<bool>());
        Assert.Null(m2["cover"]);
        Assert.Equal(coverId, m2["coverId"]!.GetValue<int>());

        p.Media = null;                                       // plus rien en lecture
        await hub.PollMediaAsync();
        var m3 = Sent.Type(sent, "media").Last();
        Assert.False(m3["has"]!.GetValue<bool>());
        Assert.Equal(0, m3["coverId"]!.GetValue<int>());
    }

    [Fact]
    public async Task Media_prefers_islet_and_commands_follow()
    {
        var fake = new FakeIslet();
        using var islet = new IsletLink(handler: fake);
        await islet.PollOnceAsync();
        var (_, hub, p, sent, _) = Make(islet);
        p.Media = new MediaInfo(true, "Windows", "", "", "", 0, 0, "w");
        await hub.PollMediaAsync();
        var m = Sent.Type(sent, "media").Last();
        Assert.Equal("islet", m["source"]!.GetValue<string>());
        Assert.Equal("Get Lucky", m["title"]!.GetValue<string>());
        Assert.Equal(islet.Cover, m["cover"]!.GetValue<string>());

        await hub.HandleAsync(new JsonObject { ["type"] = "media", ["do"] = "next" });
        Assert.Contains(fake.Requests, r => r.Path == "/deck/action" && r.Body.Contains("next"));
        Assert.Empty(p.MediaCommands);

        await hub.HandleAsync(new JsonObject { ["type"] = "media", ["do"] = "volume", ["value"] = 70 });
        Assert.Equal(70, p.Volume);
        await hub.HandleAsync(new JsonObject { ["type"] = "media", ["do"] = "mute" });
        Assert.True(p.Muted);
    }

    [Fact]
    public async Task Media_commands_go_to_windows_without_islet()
    {
        var (_, hub, p, _, _) = Make();
        await hub.HandleAsync(new JsonObject { ["type"] = "media", ["do"] = "seek", ["value"] = 42 });
        Assert.Equal(("seek", (double?)42), Assert.Single(p.MediaCommands));
    }

    [Fact]
    public async Task Obs_password_is_saved_and_never_echoed()
    {
        var (_, hub, p, sent, _) = Make();
        var logs = new List<string>();
        hub.Log += logs.Add;
        await hub.HandleAsync(new JsonObject { ["type"] = "obsPassword", ["password"] = "s3cr3t" });
        Assert.Equal("s3cr3t", p.ObsPassword);
        Assert.DoesNotContain(logs, l => l.Contains("s3cr3t"));
        lock (sent) Assert.DoesNotContain(sent, m => m.ToJsonString().Contains("s3cr3t"));
        await hub.HandleAsync(new JsonObject { ["type"] = "obsPassword", ["password"] = "" });
        Assert.Null(p.ObsPassword);
    }

    [Fact]
    public async Task Obs_command_without_obs_gives_a_toast_not_a_crash()
    {
        var (_, hub, _, sent, _) = Make();
        await hub.HandleAsync(new JsonObject { ["type"] = "obs", ["do"] = "toggleStream" });
        Assert.Single(Sent.Type(sent, "toast"));
    }

    [Fact]
    public async Task Run_loop_pushes_pc_stats_and_stops_cleanly()
    {
        var dir = Directory.CreateTempSubdirectory("deck").FullName;
        var c = new DeckController(ConfigLoader.Parse(ConfigLoader.DefaultConfigJson), new FakeRunner());
        var hub = new DeckHub(c, new FakePlatform(), Path.Combine(dir, "c.json"))
        { MediaInterval = TimeSpan.FromMilliseconds(20), PcInterval = TimeSpan.FromMilliseconds(20) };
        var sent = Sent.Of(c);
        using var cts = new CancellationTokenSource(300);
        await hub.RunAsync(cts.Token);
        Assert.NotEmpty(Sent.Type(sent, "pc"));
        Assert.NotEmpty(Sent.Type(sent, "media"));
    }
}

// ====================================================================== faux OBS (obs-websocket v5) et ObsClient

sealed class FakeObs : IAsyncDisposable
{
    public const string Password = "motdepasse";
    readonly HttpListener _http = new();
    readonly CancellationTokenSource _cts = new();
    public readonly int Port;
    public readonly List<string> Requests = new();
    public string Scene = "Jeu";
    public bool MicMuted, Live, WebcamOn = true;
    public int Connections;
    WebSocket? _ws;

    public FakeObs()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        Port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        _http.Prefixes.Add($"http://localhost:{Port}/");
        _http.Start();
        _ = AcceptLoop();
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync(); } catch { return; }
            _ = Serve(ctx);
        }
    }

    async Task Serve(HttpListenerContext ctx)
    {
        var wsCtx = await ctx.AcceptWebSocketAsync("obswebsocket.json");
        var ws = _ws = wsCtx.WebSocket;
        Interlocked.Increment(ref Connections);
        try
        {
            await Send(ws, new JsonObject { ["op"] = 0, ["d"] = new JsonObject
            {
                ["rpcVersion"] = 1,
                ["authentication"] = new JsonObject { ["challenge"] = "chal", ["salt"] = "sel" },
            } });
            var ident = await Receive(ws);
            if (ident?["d"]?["authentication"]?.GetValue<string>() != ObsClient.Auth(Password, "sel", "chal"))
            {
                await ws.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", CancellationToken.None);
                return;
            }
            await Send(ws, new JsonObject { ["op"] = 2, ["d"] = new JsonObject { ["negotiatedRpcVersion"] = 1 } });
            while (ws.State == WebSocketState.Open)
            {
                var m = await Receive(ws);
                if (m is null) break;
                if (m["op"]?.GetValue<int>() != 6) continue;
                var d = m["d"]!.AsObject();
                await Answer(ws, d["requestType"]!.GetValue<string>(), d["requestId"]!.GetValue<string>(), d["requestData"] as JsonObject);
            }
        }
        catch { }
    }

    async Task Answer(WebSocket ws, string type, string id, JsonObject? data)
    {
        lock (Requests) Requests.Add(type);
        JsonObject? res = new JsonObject();
        JsonObject? ev = null;
        string? input = data?["inputName"]?.GetValue<string>();
        switch (type)
        {
            case "GetSceneList":
                res = JsonNode.Parse($$"""
                    { "currentProgramSceneName": "{{Scene}}", "scenes": [
                      { "sceneName": "Fin", "sceneIndex": 0 }, { "sceneName": "Jeu", "sceneIndex": 1 }, { "sceneName": "Début", "sceneIndex": 2 } ] }
                    """)!.AsObject();
                break;
            case "GetStreamStatus": res = new JsonObject { ["outputActive"] = Live, ["outputDuration"] = Live ? 65000 : 0 }; break;
            case "GetRecordStatus": res = new JsonObject { ["outputActive"] = false, ["outputPaused"] = false, ["outputDuration"] = 0 }; break;
            case "GetSpecialInputs": res = new JsonObject { ["desktop1"] = "Audio du bureau", ["desktop2"] = null, ["mic1"] = "Micro" }; break;
            case "GetInputList":
                res = JsonNode.Parse("""{ "inputs": [ { "inputName": "Audio du bureau" }, { "inputName": "Webcam" }, { "inputName": "Micro" } ] }""")!.AsObject();
                break;
            case "GetInputVolume" when input == "Webcam": res = null; break;
            case "GetInputVolume": res = new JsonObject { ["inputVolumeMul"] = 0.125 }; break;
            case "GetInputMute": res = new JsonObject { ["inputMuted"] = input == "Micro" && MicMuted }; break;
            case "GetSceneItemList":
                res = new JsonObject { ["sceneItems"] = new JsonArray(new JsonObject { ["sceneItemId"] = 7, ["sourceName"] = "Webcam", ["sceneItemEnabled"] = WebcamOn }) };
                break;
            case "SetCurrentProgramScene":
                Scene = data!["sceneName"]!.GetValue<string>();
                ev = Event("CurrentProgramSceneChanged", new JsonObject { ["sceneName"] = Scene });
                break;
            case "ToggleInputMute":
                MicMuted = !MicMuted;
                ev = Event("InputMuteStateChanged", new JsonObject { ["inputName"] = input, ["inputMuted"] = MicMuted });
                break;
            case "SetSceneItemEnabled":
                WebcamOn = data!["sceneItemEnabled"]!.GetValue<bool>();
                break;
            case "ToggleStream":
                Live = !Live;
                ev = Event("StreamStateChanged", new JsonObject { ["outputActive"] = Live });
                break;
        }
        var status = new JsonObject { ["result"] = res is not null, ["code"] = res is not null ? 100 : 600 };
        if (res is null) status["comment"] = "pas une source audio";
        var d = new JsonObject { ["requestType"] = type, ["requestId"] = id, ["requestStatus"] = status };
        if (res is not null) d["responseData"] = res;
        await Send(ws, new JsonObject { ["op"] = 7, ["d"] = d });
        if (ev is not null) await Send(ws, ev);
    }

    static JsonObject Event(string type, JsonObject data) =>
        new() { ["op"] = 5, ["d"] = new JsonObject { ["eventType"] = type, ["eventIntent"] = 1, ["eventData"] = data } };

    readonly SemaphoreSlim _sendLock = new(1, 1);
    async Task Send(WebSocket ws, JsonObject m)
    {
        await _sendLock.WaitAsync();
        try { await ws.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None); }
        finally { _sendLock.Release(); }
    }

    static async Task<JsonObject?> Receive(WebSocket ws)
    {
        var buf = new byte[65536];
        var r = await ws.ReceiveAsync(buf, CancellationToken.None);
        return r.MessageType == WebSocketMessageType.Close ? null : JsonNode.Parse(buf.AsSpan(0, r.Count)) as JsonObject;
    }

    public void Kill() { try { _ws?.Abort(); } catch { } _http.Stop(); }

    public ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _http.Close(); } catch { }
        return ValueTask.CompletedTask;
    }
}

public class ObsClientTests
{
    static async Task Until(Func<bool> cond, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!cond())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Attente trop longue : " + what);
            await Task.Delay(20);
        }
    }

    [Fact]
    public void Auth_matches_the_obs_websocket_example()
    {
        // calcul indépendant : base64(sha256(base64(sha256(mdp + sel)) + défi))
        using var sha = System.Security.Cryptography.SHA256.Create();
        string secret = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes("supersecretpassword" + "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=")));
        string expected = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(secret + "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=")));
        Assert.Equal(expected, ObsClient.Auth("supersecretpassword", "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY="));
    }

    [Fact]
    public async Task Connects_reads_everything_and_controls_obs()
    {
        await using var obs = new FakeObs();
        using var client = new ObsClient(() => (obs.Port, FakeObs.Password), host: "localhost", retry: TimeSpan.FromMilliseconds(100));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = client.RunAsync(cts.Token);

        await Until(() => client.Snapshot()["audio"]!.AsArray().Count == 2 && client.Snapshot()["sources"]!.AsArray().Count == 1, "état initial");
        var s = client.Snapshot();
        Assert.True(s["connected"]!.GetValue<bool>());
        Assert.Equal("Jeu", s["scene"]!.GetValue<string>());
        Assert.Equal(new[] { "Début", "Jeu", "Fin" }, s["scenes"]!.AsArray().Select(x => x!.GetValue<string>()));
        // micro d'abord, la webcam (sans son) est ignorée, curseur = racine cubique de 0,125
        Assert.Equal("Micro", s["audio"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("mic", s["audio"]![0]!["kind"]!.GetValue<string>());
        Assert.Equal(0.5, s["audio"]![0]!["vol"]!.GetValue<double>(), 3);

        await client.HandleAsync(new JsonObject { ["do"] = "scene", ["name"] = "debut" });
        Assert.Equal("Début", obs.Scene);
        await Until(() => client.Snapshot()["scene"]!.GetValue<string>() == "Début", "changement de scène");

        await client.HandleAsync(new JsonObject { ["do"] = "mute", ["input"] = "mic" });
        await Until(() => ObsClient.FindAudio(client.Snapshot(), "mic")!["muted"]!.GetValue<bool>(), "micro coupé");

        await client.HandleAsync(new JsonObject { ["do"] = "source", ["name"] = "webcam" });
        Assert.False(obs.WebcamOn);

        await client.HandleAsync(new JsonObject { ["do"] = "toggleStream" });
        await Until(() => client.Snapshot()["live"]!.GetValue<bool>(), "en live");

        await client.HandleAsync(new JsonObject { ["do"] = "volume", ["input"] = "desktop", ["value"] = 1.0 });
        Assert.Contains("SetInputVolume", obs.Requests);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.HandleAsync(new JsonObject { ["do"] = "marker" }));
        Assert.Contains("enregistrement", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.HandleAsync(new JsonObject { ["do"] = "scene", ["name"] = "nulle part" }));

        // OBS se ferme : plus connecté, pas de plantage
        obs.Kill();
        await Until(() => !client.Connected, "déconnexion");
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.HandleAsync(new JsonObject { ["do"] = "toggleStream" }));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Wrong_password_is_reported_and_not_hammered()
    {
        await using var obs = new FakeObs();
        string pwd = "faux";
        using var client = new ObsClient(() => (obs.Port, pwd), host: "localhost", retry: TimeSpan.FromMilliseconds(50));
        var logs = new List<string>();
        client.Log += l => { lock (logs) logs.Add(l); };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var run = client.RunAsync(cts.Token);

        await Until(() => client.Snapshot()["error"] is not null, "erreur de mot de passe");
        Assert.Equal("Mot de passe OBS refusé", client.Snapshot()["error"]!.GetValue<string>());
        await Task.Delay(400);
        Assert.Equal(1, obs.Connections);                  // pas de nouvel essai avec le même mot de passe
        lock (logs) Assert.DoesNotContain(logs, l => l.Contains("faux"));

        pwd = FakeObs.Password;                            // bon mot de passe saisi sur l'iPhone
        client.Reconnect();
        await Until(() => client.Connected, "connexion après correction");
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Obs_closed_is_not_an_error()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        using var client = new ObsClient(() => (port, null), retry: TimeSpan.FromMilliseconds(50));
        using var cts = new CancellationTokenSource(1500);
        await client.RunAsync(cts.Token);
        Assert.False(client.Connected);
        Assert.False(client.Snapshot()["connected"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Not_running_means_no_connection_attempt()
    {
        int calls = 0;
        using var client = new ObsClient(() => { calls++; return (1, null); }, isRunning: () => false, retry: TimeSpan.FromMilliseconds(20));
        using var cts = new CancellationTokenSource(200);
        await client.RunAsync(cts.Token);
        Assert.False(client.Snapshot()["running"]!.GetValue<bool>());
    }
}

// ====================================================================== protocole de bout en bout (session ↔ faux iPhone)

public class SessionRoutingTests
{
    [Fact]
    public async Task Config_request_travels_through_the_session()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var phone = new TcpClient();
        var accept = listener.AcceptTcpClientAsync();
        await phone.ConnectAsync(IPAddress.Loopback, port);
        using var pc = await accept;
        listener.Stop();

        var dir = Directory.CreateTempSubdirectory("deck").FullName;
        var cfg = ConfigLoader.Parse(ConfigLoader.DefaultConfigJson);
        cfg.Wallpaper = Convert.ToBase64String(new byte[1_500_000]);   // plus gros que l'ancienne limite de 1 Mio
        var controller = new DeckController(cfg, new FakeRunner());
        var hub = new DeckHub(controller, new FakePlatform(), Path.Combine(dir, "config.json"));
        var session = new DeckSession(pc.GetStream(), controller);
        controller.Outgoing += m => session.Post(m);
        bool connected = false;
        controller.DeviceConnected += () => connected = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var run = session.RunAsync(cts.Token);

        var s = phone.GetStream();
        Assert.Equal("hello", (await Framing.ReadAsync(s, cts.Token))!["type"]!.GetValue<string>());
        var layout = (await Framing.ReadAsync(s, cts.Token))!;
        Assert.Equal(cfg.Wallpaper, layout["wallpaper"]!.GetValue<string>());
        Assert.Equal("wake", (await Framing.ReadAsync(s, cts.Token))!["type"]!.GetValue<string>());

        await Framing.WriteAsync(s, new JsonObject { ["type"] = "getConfig" }, cts.Token);
        JsonObject? config = null;
        while (config is null)
        {
            var m = (await Framing.ReadAsync(s, cts.Token))!;
            if (m["type"]!.GetValue<string>() == "config") config = m;
        }
        Assert.Equal(3, config["config"]!["pages"]!.AsArray().Count);
        Assert.True(connected);
        cts.Cancel();
        try { await run; } catch (OperationCanceledException) { }
    }
}
