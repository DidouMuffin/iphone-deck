using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using IphoneDeck.Core;

namespace IphoneDeck.Core.Tests;

/// <summary>Faux Islet : répond comme son mini serveur local (/deck/state, /deck/cover, /deck/action).</summary>
sealed class FakeIslet : HttpMessageHandler
{
    public bool Up = true;
    public JsonObject State = SampleState();
    public byte[] Cover = { 0xFF, 0xD8, 0xFF, 0xD9 };
    public readonly List<(string Path, string? Header, string Body)> Requests = new();
    public string? ActionError;

    public static JsonObject SampleState() => new()
    {
        ["ok"] = true,
        ["v"] = 1,
        ["media"] = new JsonObject { ["has"] = true, ["playing"] = true, ["title"] = "Get Lucky", ["artist"] = "Daft Punk", ["coverId"] = 1 },
        ["spotify"] = new JsonObject { ["liked"] = true },
        ["obs"] = new JsonObject { ["connected"] = true, ["live"] = true, ["liveMs"] = 3_900_000, ["scene"] = "🎮 Jeu - ce PC" },
        ["discord"] = new JsonObject { ["voice"] = true, ["channel"] = "Général", ["mute"] = false, ["deaf"] = false },
        ["films"] = new JsonObject { ["last"] = "Dune", ["year"] = 12 },
        ["timer"] = new JsonObject { ["active"] = false, ["left"] = "5:00" },
        ["volume"] = new JsonObject { ["level"] = 42, ["muted"] = false },
        ["island"] = new JsonObject { ["open"] = false, ["page"] = "music" },
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        string body = req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct);
        string path = req.RequestUri!.AbsolutePath;
        string? header = req.Headers.TryGetValues("X-Islet-Deck", out var v) ? v.First() : null;
        lock (Requests) Requests.Add((path, header, body));
        if (!Up) throw new HttpRequestException("Connexion refusée");
        if (header != "1") return new HttpResponseMessage(HttpStatusCode.Forbidden);
        return path switch
        {
            "/deck/state" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(State.ToJsonString()) },
            "/deck/cover" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Cover) },
            "/deck/action" when ActionError is null => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true}") },
            "/deck/action" => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent(new JsonObject { ["ok"] = false, ["error"] = ActionError }.ToJsonString(), Encoding.UTF8, "application/json"),
            },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }
}

public class IsletBindingTests
{
    [Fact]
    public void Media_shows_title_cover_and_playing()
    {
        var look = IsletBindings.Evaluate("media", FakeIslet.SampleState());
        Assert.True(look.On);
        Assert.Equal("Get Lucky", look.Text);
        Assert.True(look.Cover);
    }

    [Fact]
    public void Scene_matching_ignores_emoji_accents_and_case()
    {
        var s = FakeIslet.SampleState();
        Assert.True(IsletBindings.Evaluate("scene:jeu", s).On);
        Assert.False(IsletBindings.Evaluate("scene: Début", s).On);
        Assert.Equal("🎮 Jeu - ce PC", IsletBindings.Evaluate("scene", s).Text);
        Assert.True(IsletBindings.SceneMatches("⏸️ Pause", "pause"));
        Assert.True(IsletBindings.SceneMatches("Début", "debut"));
    }

    [Fact]
    public void Other_bindings()
    {
        var s = FakeIslet.SampleState();
        Assert.True(IsletBindings.Evaluate("liked", s).On);
        Assert.Equal("1h05", IsletBindings.Evaluate("live", s).Text);
        Assert.Equal("Général", IsletBindings.Evaluate("discord.voice", s).Text);
        Assert.False(IsletBindings.Evaluate("discord.mute", s).On);
        Assert.Equal("Dune", IsletBindings.Evaluate("film", s).Text);
        Assert.Equal("42 %", IsletBindings.Evaluate("volume", s).Text);
        Assert.Null(IsletBindings.Evaluate("timer", s).Text);
        Assert.Null(IsletBindings.Evaluate("title", s).On);           // n'impose pas d'état
        Assert.Equal(new IsletLook(null, null, false), IsletBindings.Evaluate("nimporte", s));
    }

    [Fact]
    public void Islet_closed_puts_buttons_at_rest()
    {
        Assert.False(IsletBindings.Evaluate("media", null).On);
        Assert.Null(IsletBindings.Evaluate("media", null).Text);
        Assert.False(IsletBindings.Evaluate("media", null).Cover);
        Assert.False(IsletBindings.Evaluate("islet", null).On);
        Assert.Null(IsletBindings.Evaluate("title", null).On);
    }
}

public class IsletControllerTests
{
    static DeckConfig Config() => ConfigLoader.Parse("""
    {
      "cols": 3, "rows": 1,
      "pages": [ { "name": "Islet", "buttons": [
        { "label": "Musique", "icon": "music.note", "islet": "media", "action": { "type": "islet", "do": "playpause" } },
        { "label": "J'aime", "icon": "heart", "iconOn": "heart.fill", "islet": "liked", "action": { "type": "islet", "do": "like" } },
        { "label": "Normal", "action": { "type": "media", "key": "next" } }
      ] } ]
    }
    """);

    [Fact]
    public void ApplyIslet_sends_only_changed_buttons()
    {
        var c = new DeckController(Config(), new FakeRunner());
        var sent = new List<JsonObject>();
        c.Outgoing += sent.Add;
        c.BuildLayout();

        var state = FakeIslet.SampleState();
        c.ApplyIslet(state, "QUJD");
        Assert.Equal(2, sent.Count);
        var media = sent.Single(m => m["id"]!.GetValue<string>() == "p0b0");
        Assert.Equal("state", media["type"]!.GetValue<string>());
        Assert.Equal("Get Lucky", media["label"]!.GetValue<string>());
        Assert.Equal("QUJD", media["image"]!.GetValue<string>());
        var like = sent.Single(m => m["id"]!.GetValue<string>() == "p0b1");
        Assert.Equal("heart.fill", like["icon"]!.GetValue<string>());

        // même état : rien n'est renvoyé
        sent.Clear();
        c.ApplyIslet(state, "QUJD");
        Assert.Empty(sent);

        // le titre change : seul le bouton musique part
        state["media"]!["title"] = "Instant Crush";
        c.ApplyIslet(state, "QUJD");
        Assert.Single(sent);
        Assert.Equal("Instant Crush", sent[0]["label"]!.GetValue<string>());

        // Islet se ferme : retour au texte de la config, sans pochette
        sent.Clear();
        c.ApplyIslet(null, null);
        Assert.Equal(2, sent.Count);
        Assert.Equal("Musique", sent[0]["label"]!.GetValue<string>());
        Assert.Null(sent[0]["image"]);
        Assert.False(sent[1]["on"]!.GetValue<bool>());
    }

    [Fact]
    public void Layout_includes_islet_state_after_reconnect()
    {
        var c = new DeckController(Config(), new FakeRunner());
        c.ApplyIslet(FakeIslet.SampleState(), "QUJD");
        var b = c.BuildLayout()["pages"]![0]!["buttons"]![0]!;
        Assert.Equal("Get Lucky", b["label"]!.GetValue<string>());
        Assert.Equal("QUJD", b["image"]!.GetValue<string>());
        Assert.True(b["on"]!.GetValue<bool>());
    }

    [Fact]
    public void Default_config_has_an_islet_page()
    {
        var cfg = ConfigLoader.Parse(ConfigLoader.DefaultConfigJson);
        var page = cfg.Pages.Single(p => p.Name == "Islet");
        Assert.Contains(page.Buttons, b => b?.Islet == "media");
        Assert.Equal(cfg.Cols * cfg.Rows, page.Buttons.Count);
    }
}

public class IsletLinkTests
{
    [Fact]
    public async Task Polls_state_and_cover_then_survives_islet_closing()
    {
        var fake = new FakeIslet();
        using var link = new IsletLink(handler: fake);
        int changes = 0;
        link.Changed += () => Interlocked.Increment(ref changes);

        Assert.True(await link.PollOnceAsync());
        Assert.True(link.Connected);
        Assert.Equal("Get Lucky", link.State!["media"]!["title"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(fake.Cover), link.Cover);
        Assert.All(fake.Requests, r => Assert.Equal("1", r.Header));
        Assert.Equal(1, changes);

        // rien de neuf : pas de nouvel événement, pochette pas retéléchargée
        await link.PollOnceAsync();
        Assert.Equal(1, changes);
        Assert.Single(fake.Requests, r => r.Path == "/deck/cover");

        // Islet fermé : état null, aucune exception
        fake.Up = false;
        Assert.False(await link.PollOnceAsync());
        Assert.False(link.Connected);
        Assert.Null(link.Cover);
        Assert.Equal(2, changes);

        // Islet relancé : reconnexion automatique
        fake.Up = true;
        Assert.True(await link.PollOnceAsync());
        Assert.True(link.Connected);
        Assert.Equal(3, changes);
    }

    [Fact]
    public async Task Action_runner_sends_islet_actions_and_forwards_the_rest()
    {
        var fake = new FakeIslet();
        using var link = new IsletLink(handler: fake);
        var inner = new FakeRunner();
        var runner = new IsletActionRunner(link, inner);

        await runner.RunAsync("islet", new JsonObject { ["type"] = "islet", ["do"] = "vinyl", ["title"] = "Discovery" }, default);
        var post = fake.Requests.Single(r => r.Path == "/deck/action");
        var body = JsonNode.Parse(post.Body)!.AsObject();
        Assert.Equal("vinyl", body["do"]!.GetValue<string>());
        Assert.Equal("Discovery", body["title"]!.GetValue<string>());
        Assert.Null(body["type"]);

        await runner.RunAsync("hotkey", new JsonObject { ["type"] = "hotkey", ["keys"] = "F13" }, default);
        Assert.Equal("hotkey", Assert.Single(inner.Calls).Type);

        fake.ActionError = "vinyle introuvable";
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync("islet", new JsonObject { ["do"] = "vinyl", ["title"] = "?" }, default));
        Assert.Contains("vinyle introuvable", ex.Message);

        await Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync("islet", new JsonObject(), default));
    }

    [Fact]
    public async Task Islet_not_running_on_a_real_socket_is_not_an_error()
    {
        // un port libre sur lequel personne n'écoute
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();

        using var link = new IsletLink(port, TimeSpan.FromMilliseconds(50));
        Assert.False(await link.PollOnceAsync());
        Assert.Null(link.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => link.SendAsync(new JsonObject { ["do"] = "next" }));

        // la boucle tourne sans planter puis s'arrête proprement
        using var cts = new CancellationTokenSource(300);
        await link.RunAsync(cts.Token);
    }

    [Fact]
    public async Task Press_on_islet_button_reaches_islet()
    {
        var fake = new FakeIslet();
        using var link = new IsletLink(handler: fake);
        var c = new DeckController(ConfigLoader.Parse(ConfigLoader.DefaultConfigJson), new IsletActionRunner(link, new FakeRunner()));
        await c.HandlePressAsync("p2b0", false);   // page Islet, bouton Musique
        var body = JsonNode.Parse(fake.Requests.Single(r => r.Path == "/deck/action").Body)!;
        Assert.Equal("playpause", body["do"]!.GetValue<string>());
    }
}
