using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using IphoneDeck.Core;

namespace IphoneDeck.Core.Tests;

sealed class FakeRunner : IActionRunner
{
    public readonly List<(string Type, JsonObject Action)> Calls = new();
    public readonly TaskCompletionSource<bool> First = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task RunAsync(string type, JsonObject action, CancellationToken ct)
    {
        lock (Calls) Calls.Add((type, action));
        First.TrySetResult(true);
        return Task.CompletedTask;
    }
}

public class FramingAndPlistTests
{
    [Fact]
    public async Task Framing_roundtrip()
    {
        var ms = new MemoryStream();
        await Framing.WriteAsync(ms, new JsonObject { ["type"] = "ping", ["n"] = 3 });
        await Framing.WriteAsync(ms, new JsonObject { ["type"] = "pong" });
        ms.Position = 0;
        Assert.Equal(0, ms.ToArray()[0]);
        var a = await Framing.ReadAsync(ms);
        var b = await Framing.ReadAsync(ms);
        Assert.Equal("ping", a!["type"]!.GetValue<string>());
        Assert.Equal(3, a["n"]!.GetValue<int>());
        Assert.Equal("pong", b!["type"]!.GetValue<string>());
        Assert.Null(await Framing.ReadAsync(ms));
    }

    [Fact]
    public void Plist_roundtrip()
    {
        var bytes = Plist.Serialize(new Dictionary<string, object>
        {
            ["MessageType"] = "Connect", ["DeviceID"] = 7L, ["PortNumber"] = 10505, ["Flag"] = true,
            ["Props"] = new Dictionary<string, object> { ["SerialNumber"] = "abc" },
        });
        var d = Plist.Parse(bytes);
        Assert.Equal("Connect", d["MessageType"]);
        Assert.Equal(7L, d["DeviceID"]);
        Assert.Equal(10505L, d["PortNumber"]);
        Assert.Equal(true, d["Flag"]);
        Assert.Equal("abc", ((Dictionary<string, object>)d["Props"])["SerialNumber"]);
    }
}

public class ControllerTests
{
    [Fact]
    public void Default_config_parses_and_builds_layout()
    {
        var cfg = ConfigLoader.Parse(ConfigLoader.DefaultConfigJson);
        Assert.Equal(5, cfg.Cols);
        Assert.Equal(3, cfg.Pages.Count);
        var layout = new DeckController(cfg, new FakeRunner()).BuildLayout();
        Assert.Equal("layout", layout["type"]!.GetValue<string>());
        Assert.Equal("p0b0", layout["pages"]![0]!["buttons"]![0]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Toggle_sends_state_and_runs_action()
    {
        var runner = new FakeRunner();
        var c = new DeckController(ConfigLoader.Parse(ConfigLoader.DefaultConfigJson), runner);
        var sent = new List<JsonObject>();
        c.Outgoing += sent.Add;
        await c.HandlePressAsync("p0b6", false); // Micro
        Assert.Single(runner.Calls);
        Assert.Equal("hotkey", runner.Calls[0].Type);
        Assert.Equal("state", sent[0]["type"]!.GetValue<string>());
        Assert.True(sent[0]["on"]!.GetValue<bool>());
        Assert.Equal("mic.slash.fill", sent[0]["icon"]!.GetValue<string>());
        await c.HandlePressAsync("p0b6", false);
        Assert.False(sent[1]["on"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Page_actions_are_handled_internally()
    {
        var runner = new FakeRunner();
        var c = new DeckController(ConfigLoader.Parse(ConfigLoader.DefaultConfigJson), runner);
        var sent = new List<JsonObject>();
        c.Outgoing += sent.Add;
        await c.HandlePressAsync("p0b14", false);
        Assert.Equal(1, c.CurrentPage);
        Assert.Equal(1, sent[0]["index"]!.GetValue<int>());
        await c.HandlePressAsync("p1b0", false);
        Assert.Equal(0, c.CurrentPage);
        Assert.Empty(runner.Calls);
        await c.HandlePressAsync("p9b9", false); // id inconnu : ignoré
        await c.HandlePressAsync("nimporte", false);
    }
}

/// <summary>Faux usbmuxd + faux iPhone : vérifie toute la chaîne de connexion.</summary>
public class EndToEndTests
{
    static async Task<Dictionary<string, object>> ReadMux(Stream s)
    {
        var h = new byte[16];
        await s.ReadExactlyAsync(h);
        var body = new byte[BinaryPrimitives.ReadUInt32LittleEndian(h) - 16];
        await s.ReadExactlyAsync(body);
        return Plist.Parse(body);
    }

    static async Task WriteMux(Stream s, Dictionary<string, object> msg)
    {
        var body = Plist.Serialize(msg);
        var h = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(h, (uint)(16 + body.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), 8);
        await s.WriteAsync(h);
        await s.WriteAsync(body);
    }

    [Fact]
    public async Task Connects_through_usbmux_and_handles_press()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        var phoneGotLayout = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        int connectAttempts = 0;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(cts.Token);
                _ = Task.Run(async () =>
                {
                    var s = client.GetStream();
                    var req = await ReadMux(s);
                    var ok = new Dictionary<string, object> { ["MessageType"] = "Result", ["Number"] = 0 };
                    if ((string)req["MessageType"] == "Listen")
                    {
                        await WriteMux(s, ok);
                        await WriteMux(s, new Dictionary<string, object>
                        {
                            ["MessageType"] = "Attached", ["DeviceID"] = 42,
                            ["Properties"] = new Dictionary<string, object> { ["ConnectionType"] = "USB", ["SerialNumber"] = "TEST" },
                        });
                        await Task.Delay(Timeout.Infinite, cts.Token);
                    }
                    else // Connect
                    {
                        Assert.Equal(42L, req["DeviceID"]);
                        Assert.Equal(2345, BinaryPrimitives.ReverseEndianness((ushort)(long)req["PortNumber"]));
                        // 1re tentative refusée : l'app n'est pas encore ouverte
                        if (Interlocked.Increment(ref connectAttempts) == 1)
                        {
                            await WriteMux(s, new Dictionary<string, object> { ["MessageType"] = "Result", ["Number"] = 3 });
                            client.Dispose();
                            return;
                        }
                        await WriteMux(s, ok);
                        // à partir d'ici on joue le rôle de l'app iPhone
                        Assert.Equal("hello", (await Framing.ReadAsync(s))!["type"]!.GetValue<string>());
                        var layout = (await Framing.ReadAsync(s))!;
                        Assert.Equal("wake", (await Framing.ReadAsync(s))!["type"]!.GetValue<string>());
                        await Framing.WriteAsync(s, new JsonObject { ["type"] = "hello", ["app"] = "Deck", ["device"] = "iPhone12,3" });
                        await Framing.WriteAsync(s, new JsonObject { ["type"] = "press", ["id"] = "p0b0", ["page"] = 0 });
                        phoneGotLayout.TrySetResult(layout);
                        while (await Framing.ReadAsync(s, cts.Token) is { } m)
                            if (m["type"]!.GetValue<string>() == "ping")
                                await Framing.WriteAsync(s, new JsonObject { ["type"] = "pong" });
                    }
                });
            }
        });

        var runner = new FakeRunner();
        var controller = new DeckController(ConfigLoader.Parse(ConfigLoader.DefaultConfigJson), runner);
        var manager = new DeviceManager(controller, endpoint, TimeSpan.FromMilliseconds(100));
        var statuses = new List<DeckStatus>();
        manager.StatusChanged += statuses.Add;
        var run = manager.RunAsync(cts.Token);

        var layout = await phoneGotLayout.Task.WaitAsync(cts.Token);
        Assert.Equal(5, layout["cols"]!.GetValue<int>());
        await runner.First.Task.WaitAsync(cts.Token);
        Assert.Equal("media", runner.Calls[0].Type);
        Assert.Equal("playpause", runner.Calls[0].Action["key"]!.GetValue<string>());
        Assert.Equal(DeckStatus.Connected, manager.Status);
        Assert.Contains(DeckStatus.WaitingForApp, statuses);
        Assert.True(connectAttempts >= 2);

        cts.Cancel();
        try { await run; } catch (OperationCanceledException) { }
        listener.Stop();
    }
}
