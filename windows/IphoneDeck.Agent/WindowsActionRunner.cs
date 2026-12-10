using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using IphoneDeck.Core;

namespace IphoneDeck.Agent;

/// <summary>Exécute les actions sous Windows.</summary>
sealed class WindowsActionRunner : IActionRunner
{
    public Task RunAsync(string type, JsonObject a, CancellationToken ct)
    {
        string? S(string k) => a[k]?.GetValue<string>();
        switch (type)
        {
            case "hotkey":
                Keyboard.SendCombo(S("keys") ?? throw new ArgumentException("« keys » manquant"));
                break;
            case "media":
                Keyboard.Tap(S("key")?.ToLowerInvariant() switch
                {
                    "playpause" or "play" or "pause" => 0xB3,
                    "next" => 0xB0,
                    "previous" or "prev" => 0xB1,
                    "stop" => 0xB2,
                    "volumeup" => 0xAF,
                    "volumedown" => 0xAE,
                    "mute" => 0xAD,
                    var k => throw new ArgumentException($"Touche média inconnue : {k}"),
                });
                break;
            case "text":
                Keyboard.TypeText(S("text") ?? "");
                break;
            case "launch":
                Process.Start(new ProcessStartInfo(S("path") ?? throw new ArgumentException("« path » manquant"))
                {
                    Arguments = S("args") ?? "",
                    WorkingDirectory = S("cwd") ?? "",
                    UseShellExecute = true,
                });
                break;
            case "url":
                Process.Start(new ProcessStartInfo(S("url") ?? throw new ArgumentException("« url » manquant")) { UseShellExecute = true });
                break;
            case "powershell":
                Process.Start(new ProcessStartInfo("powershell.exe",
                    $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"{(S("command") ?? "").Replace("\"", "\\\"")}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                break;
            case "volume":
                {
                    // { "set": 30 } ou { "delta": -5 } ou { "mute": true } (sans valeur : bascule)
                    var cur = SystemVolume.Get() ?? throw new InvalidOperationException("Aucune sortie audio");
                    if (a["mute"] is JsonValue mv)
                        SystemVolume.SetMuted(mv.TryGetValue<bool>(out var m) ? m : !cur.Item2);
                    else if (a["set"] is JsonValue sv && sv.TryGetValue<double>(out var set))
                        SystemVolume.Set(set);
                    else
                        SystemVolume.Set(cur.Item1 + (a["delta"] is JsonValue dv && dv.TryGetValue<double>(out var d) ? d : 5));
                    break;
                }
            case "lock":
                if (!LockWorkStation()) throw new InvalidOperationException("Impossible de verrouiller la session");
                break;
            default:
                throw new ArgumentException($"Type d'action inconnu : {type}");
        }
        return Task.CompletedTask;
    }

    [DllImport("user32.dll")] static extern bool LockWorkStation();
}

static class Keyboard
{
    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi; // garantit la bonne taille de l'union
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    const uint INPUT_KEYBOARD = 1, KEYUP = 0x2, UNICODE = 0x4, EXTENDED = 0x1;

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint n, INPUT[] inputs, int size);

    static INPUT Key(ushort vk, bool up, ushort scan = 0, uint extra = 0) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = (up ? KEYUP : 0) | extra } },
    };

    static void Send(List<INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        if (SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>()) == 0)
            throw new InvalidOperationException($"SendInput a échoué ({Marshal.GetLastWin32Error()})");
    }

    // Touches qui ont besoin du drapeau « étendu »
    static readonly HashSet<ushort> Extended = new() { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0xA3, 0xA5, 0x6F, 0x90 };

    public static void Tap(int vk)
    {
        uint ext = Extended.Contains((ushort)vk) ? EXTENDED : 0;
        Send(new() { Key((ushort)vk, false, 0, ext), Key((ushort)vk, true, 0, ext) });
    }

    /// <summary>« CTRL+SHIFT+M », « WIN+D », « ALT+F4 », « F13 »…</summary>
    public static void SendCombo(string combo)
    {
        var keys = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Select(ParseKey).ToList();
        var inputs = new List<INPUT>();
        foreach (var k in keys) inputs.Add(Key(k, false, 0, Extended.Contains(k) ? EXTENDED : 0));
        for (int i = keys.Count - 1; i >= 0; i--) inputs.Add(Key(keys[i], true, 0, Extended.Contains(keys[i]) ? EXTENDED : 0));
        Send(inputs);
    }

    public static void TypeText(string text)
    {
        var inputs = new List<INPUT>();
        foreach (char c in text)
        {
            if (c == '\n') { inputs.Add(Key(0x0D, false)); inputs.Add(Key(0x0D, true)); continue; }
            if (c == '\r') continue;
            inputs.Add(Key(0, false, c, UNICODE));
            inputs.Add(Key(0, true, c, UNICODE));
        }
        Send(inputs);
    }

    static ushort ParseKey(string name)
    {
        var n = name.ToUpperInvariant();
        if (n.Length == 1 && char.IsAsciiLetterOrDigit(n[0])) return n[0];
        if (n.Length >= 2 && n[0] == 'F' && int.TryParse(n.AsSpan(1), out int f) && f is >= 1 and <= 24) return (ushort)(0x70 + f - 1);
        if (n.StartsWith("NUM") && n.Length == 4 && char.IsDigit(n[3])) return (ushort)(0x60 + (n[3] - '0'));
        return n switch
        {
            "CTRL" or "CONTROL" => 0xA2,
            "SHIFT" => 0xA0,
            "ALT" => 0xA4,
            "ALTGR" => 0xA5,
            "WIN" or "WINDOWS" or "META" => 0x5B,
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "TAB" => 0x09,
            "SPACE" or "ESPACE" => 0x20,
            "BACKSPACE" => 0x08,
            "DELETE" or "DEL" or "SUPPR" => 0x2E,
            "INSERT" or "INS" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "LEFT" => 0x25, "UP" => 0x26, "RIGHT" => 0x27, "DOWN" => 0x28,
            "PRINTSCREEN" or "PRTSC" => 0x2C,
            "PAUSE" => 0x13,
            "CAPSLOCK" => 0x14,
            "NUMLOCK" => 0x90,
            "SCROLLLOCK" => 0x91,
            "MENU" or "APPS" => 0x5D,
            _ => throw new ArgumentException($"Touche inconnue : {name}"),
        };
    }
}
