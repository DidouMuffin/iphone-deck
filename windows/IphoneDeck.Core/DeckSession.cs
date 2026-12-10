using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>Une connexion active avec l'app iPhone.</summary>
public sealed class DeckSession : IAsyncDisposable
{
    public const int Version = 1;
    readonly Stream _stream;
    readonly DeckController _controller;
    readonly SemaphoreSlim _writeLock = new(1, 1);
    readonly CancellationTokenSource _cts = new();
    readonly TimeSpan _pingInterval;
    readonly TimeSpan _timeout;
    DateTime _lastSeen = DateTime.UtcNow;

    public string? DeviceName { get; private set; }
    public event Action<string>? Log;

    public DeckSession(Stream stream, DeckController controller, TimeSpan? pingInterval = null, TimeSpan? timeout = null)
    {
        _stream = stream;
        _controller = controller;
        _pingInterval = pingInterval ?? TimeSpan.FromSeconds(2);
        _timeout = timeout ?? TimeSpan.FromSeconds(6);
    }

    public async Task SendAsync(JsonObject message)
    {
        await _writeLock.WaitAsync(_cts.Token).ConfigureAwait(false);
        try { await Framing.WriteAsync(_stream, message, _cts.Token).ConfigureAwait(false); }
        finally { _writeLock.Release(); }
    }

    /// <summary>Envoie un message sans attendre (ignore les erreurs : la boucle de lecture les verra).</summary>
    public void Post(JsonObject message) => _ = SendAsync(message).ContinueWith(_ => { }, TaskScheduler.Default);

    /// <summary>Tourne jusqu'à la déconnexion.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        var token = linked.Token;
        await SendAsync(new JsonObject { ["type"] = "hello", ["agent"] = "IphoneDeck", ["version"] = Version }).ConfigureAwait(false);
        await SendAsync(_controller.BuildLayout()).ConfigureAwait(false);
        await SendAsync(new JsonObject { ["type"] = "wake" }).ConfigureAwait(false);
        _controller.OnDeviceConnected();

        var pinger = PingLoopAsync(token);
        try
        {
            while (!token.IsCancellationRequested)
            {
                var msg = await Framing.ReadAsync(_stream, token).ConfigureAwait(false);
                if (msg is null) break;
                _lastSeen = DateTime.UtcNow;
                switch (msg["type"]?.GetValue<string>())
                {
                    case "hello":
                        DeviceName = msg["device"]?.GetValue<string>();
                        Log?.Invoke($"iPhone connecté ({DeviceName ?? "?"})");
                        break;
                    case "press":
                        var id = msg["id"]?.GetValue<string>();
                        bool isLong = msg["long"]?.GetValue<bool>() ?? false;
                        bool isDouble = msg["double"]?.GetValue<bool>() ?? false;
                        if (id is not null) _ = Task.Run(() => _controller.HandlePressAsync(id, isLong, isDouble, token), token);
                        break;
                    case "pageShown":
                        _controller.PageShownOnDevice(msg["index"]?.GetValue<int>() ?? 0);
                        break;
                    case "pong":
                        break;
                    default:
                        // config, apps, média, OBS… : traités par DeckHub
                        try { _controller.OnDeviceMessage(msg); }
                        catch (Exception ex) { Log?.Invoke($"Message « {msg["type"]} » en échec : {ex.Message}"); }
                        break;
                }
            }
        }
        finally
        {
            _cts.Cancel();
            try { await pinger.ConfigureAwait(false); } catch { }
        }
    }

    async Task PingLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(_pingInterval, ct).ConfigureAwait(false);
            if (DateTime.UtcNow - _lastSeen > _timeout)
            {
                Log?.Invoke("L'iPhone ne répond plus");
                _cts.Cancel();
                _stream.Dispose();
                return;
            }
            await SendAsync(new JsonObject { ["type"] = "ping" }).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        await _stream.DisposeAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}
