using System.Net;
using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

public enum DeckStatus { NoService, WaitingForIphone, WaitingForApp, Connected }

/// <summary>
/// Surveille les branchements USB, se connecte automatiquement à l'app iPhone
/// et maintient la session. Relance tout seul en cas de coupure.
/// </summary>
public sealed class DeviceManager
{
    public const int DevicePort = 2345;
    readonly DeckController _controller;
    readonly UsbmuxClient _usbmux;
    readonly TimeSpan _retry;
    readonly object _lock = new();
    readonly Dictionary<long, UsbDevice> _devices = new();
    DeckSession? _session;
    DeckStatus _status = DeckStatus.NoService;

    public event Action<DeckStatus>? StatusChanged;
    public event Action<string>? Log;

    public DeviceManager(DeckController controller, IPEndPoint? usbmuxEndpoint = null, TimeSpan? retry = null)
    {
        _controller = controller;
        _usbmux = new UsbmuxClient(usbmuxEndpoint);
        _retry = retry ?? TimeSpan.FromSeconds(2);
        _controller.Outgoing += msg => _session?.Post(msg);
    }

    public DeckStatus Status => _status;

    void SetStatus(DeckStatus s)
    {
        if (_status == s) return;
        _status = s;
        StatusChanged?.Invoke(s);
    }

    /// <summary>Envoie un message à l'iPhone s'il est connecté (ex. sleep à l'extinction).</summary>
    public Task SendAsync(JsonObject msg) => _session?.SendAsync(msg) ?? Task.CompletedTask;

    public async Task RunAsync(CancellationToken ct)
    {
        var connector = ConnectLoopAsync(ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await foreach (var ev in _usbmux.ListenAsync(ct).ConfigureAwait(false))
                {
                    lock (_lock)
                    {
                        switch (ev)
                        {
                            case DeviceAttached a when a.Device.ConnectionType == "USB":
                                _devices[a.Device.DeviceId] = a.Device;
                                Log?.Invoke($"iPhone branché ({a.Device.Serial})");
                                break;
                            case DeviceDetached d:
                                if (_devices.Remove(d.DeviceId)) Log?.Invoke("iPhone débranché");
                                break;
                        }
                    }
                    if (_session is null) SetStatus(_devices.Count > 0 ? DeckStatus.WaitingForApp : DeckStatus.WaitingForIphone);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                if (_status != DeckStatus.NoService)
                    Log?.Invoke($"Service Apple Mobile Device injoignable : {ex.Message}");
            }
            lock (_lock) _devices.Clear();
            SetStatus(DeckStatus.NoService);
            try { await Task.Delay(_retry * 2, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
        try { await connector.ConfigureAwait(false); } catch (OperationCanceledException) { }
    }

    async Task ConnectLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UsbDevice? device;
            lock (_lock) device = _devices.Values.FirstOrDefault();
            if (device is not null)
            {
                Stream? stream = null;
                try { stream = await _usbmux.ConnectAsync(device.DeviceId, DevicePort, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch { /* l'app n'est pas (encore) ouverte sur l'iPhone */ }

                if (stream is not null)
                {
                    var session = new DeckSession(stream, _controller);
                    session.Log += m => Log?.Invoke(m);
                    _session = session;
                    SetStatus(DeckStatus.Connected);
                    try { await session.RunAsync(ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                    catch (Exception ex) { Log?.Invoke($"Connexion perdue : {ex.Message}"); }
                    finally
                    {
                        _session = null;
                        await session.DisposeAsync().ConfigureAwait(false);
                        lock (_lock) SetStatus(_devices.Count > 0 ? DeckStatus.WaitingForApp : DeckStatus.WaitingForIphone);
                    }
                }
            }
            await Task.Delay(_retry, ct).ConfigureAwait(false);
        }
    }
}
