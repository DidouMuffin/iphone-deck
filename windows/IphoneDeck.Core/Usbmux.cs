using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace IphoneDeck.Core;

public sealed record UsbDevice(long DeviceId, string Serial, string ConnectionType);

public abstract record UsbmuxEvent;
public sealed record DeviceAttached(UsbDevice Device) : UsbmuxEvent;
public sealed record DeviceDetached(long DeviceId) : UsbmuxEvent;

public sealed class UsbmuxException(string message) : Exception(message);

/// <summary>
/// Client usbmuxd (protocole plist, version 1). Sous Windows, c'est le service
/// « Apple Mobile Device » qui écoute sur 127.0.0.1:27015.
/// </summary>
public sealed class UsbmuxClient
{
    public static readonly IPEndPoint DefaultEndpoint = new(IPAddress.Loopback, 27015);
    readonly IPEndPoint _endpoint;
    int _tag;

    public UsbmuxClient(IPEndPoint? endpoint = null) => _endpoint = endpoint ?? DefaultEndpoint;

    async Task<NetworkStream> OpenAsync(CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(_endpoint, ct).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        return new NetworkStream(socket, ownsSocket: true);
    }

    static Dictionary<string, object> Request(string type) => new()
    {
        ["MessageType"] = type,
        ["ClientVersionString"] = "IphoneDeck",
        ["ProgName"] = "IphoneDeck",
        ["kLibUSBMuxVersion"] = 3,
    };

    async Task SendAsync(Stream s, Dictionary<string, object> msg, CancellationToken ct)
    {
        var body = Plist.Serialize(msg);
        var header = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0), (uint)(16 + body.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1); // version plist
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), 8); // message plist
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)Interlocked.Increment(ref _tag));
        await s.WriteAsync(header, ct).ConfigureAwait(false);
        await s.WriteAsync(body, ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);
    }

    static async Task<Dictionary<string, object>?> ReceiveAsync(Stream s, CancellationToken ct)
    {
        var header = new byte[16];
        if (!await Framing.ReadExactAsync(s, header, ct).ConfigureAwait(false)) return null;
        uint len = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (len < 16 || len > (1 << 20)) throw new UsbmuxException($"Réponse usbmuxd invalide ({len})");
        var body = new byte[len - 16];
        if (!await Framing.ReadExactAsync(s, body, ct).ConfigureAwait(false)) return null;
        return Plist.Parse(body);
    }

    static void EnsureOk(Dictionary<string, object>? reply, string what)
    {
        if (reply is null) throw new UsbmuxException($"{what} : usbmuxd a fermé la connexion");
        if (reply.TryGetValue("MessageType", out var t) && (string)t == "Result")
        {
            long code = reply.TryGetValue("Number", out var n) ? (long)n : -1;
            if (code != 0) throw new UsbmuxException($"{what} : refusé (code {code})");
            return;
        }
        throw new UsbmuxException($"{what} : réponse inattendue");
    }

    /// <summary>Flux des branchements / débranchements d'appareils Apple.</summary>
    public async IAsyncEnumerable<UsbmuxEvent> ListenAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var s = await OpenAsync(ct).ConfigureAwait(false);
        await SendAsync(s, Request("Listen"), ct).ConfigureAwait(false);
        EnsureOk(await ReceiveAsync(s, ct).ConfigureAwait(false), "Listen");
        while (!ct.IsCancellationRequested)
        {
            var msg = await ReceiveAsync(s, ct).ConfigureAwait(false);
            if (msg is null) yield break;
            var type = msg.GetValueOrDefault("MessageType") as string;
            if (type == "Attached" && msg.GetValueOrDefault("Properties") is Dictionary<string, object> props)
            {
                yield return new DeviceAttached(new UsbDevice(
                    (long)msg["DeviceID"],
                    props.GetValueOrDefault("SerialNumber") as string ?? "?",
                    props.GetValueOrDefault("ConnectionType") as string ?? "?"));
            }
            else if (type == "Detached")
            {
                yield return new DeviceDetached((long)msg["DeviceID"]);
            }
        }
    }

    /// <summary>Ouvre un tunnel TCP vers un port de l'iPhone, à travers le câble.</summary>
    public async Task<Stream> ConnectAsync(long deviceId, int port, CancellationToken ct = default)
    {
        var s = await OpenAsync(ct).ConfigureAwait(false);
        try
        {
            var req = Request("Connect");
            req["DeviceID"] = deviceId;
            req["PortNumber"] = (int)BinaryPrimitives.ReverseEndianness((ushort)port); // ordre réseau
            await SendAsync(s, req, ct).ConfigureAwait(false);
            EnsureOk(await ReceiveAsync(s, ct).ConfigureAwait(false), "Connect");
            return s; // à partir d'ici, le flux est un tunnel brut vers l'iPhone
        }
        catch
        {
            await s.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
