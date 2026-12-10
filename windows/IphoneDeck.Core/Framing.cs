using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>Trames : 4 octets de longueur big-endian + JSON UTF-8.</summary>
public static class Framing
{
    /// <summary>8 Mio : de quoi passer un fond d'écran et des icônes.</summary>
    public const int MaxFrame = 8 << 20;

    public static async Task WriteAsync(Stream stream, JsonNode message, CancellationToken ct = default)
    {
        var payload = Encoding.UTF8.GetBytes(message.ToJsonString());
        var frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);
        await stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Lit une trame. Renvoie null si la connexion est fermée proprement.</summary>
    public static async Task<JsonObject?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false)) return null;
        int len = BinaryPrimitives.ReadInt32BigEndian(header);
        if (len < 0 || len > MaxFrame) throw new InvalidDataException($"Trame invalide ({len} octets)");
        var payload = new byte[len];
        if (!await ReadExactAsync(stream, payload, ct).ConfigureAwait(false))
            throw new EndOfStreamException("Connexion coupée au milieu d'une trame");
        return JsonNode.Parse(payload) as JsonObject
               ?? throw new InvalidDataException("Le message n'est pas un objet JSON");
    }

    internal static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0) return false;
                throw new EndOfStreamException();
            }
            read += n;
        }
        return true;
    }
}
