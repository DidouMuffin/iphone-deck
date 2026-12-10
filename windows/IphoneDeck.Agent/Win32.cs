using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace IphoneDeck.Agent;

/// <summary>Volume de Windows (Core Audio, périphérique de sortie par défaut).</summary>
static class SystemVolume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int NotImpl1();
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out int count);
        int SetMasterVolumeLevel(float levelDb, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float levelDb);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid ctx);
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
        int GetChannelVolumeLevel(uint channel, out float levelDb);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // l'interface est rouverte à chaque fois : le périphérique par défaut peut changer (casque branché…)
    static IAudioEndpointVolume? Endpoint()
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(0, 1, out var dev) != 0 || dev is null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var o) != 0) return null;
            return (IAudioEndpointVolume)o;
        }
        catch { return null; }
    }

    /// <summary>Volume (0 à 100) et sourdine, ou null si aucun périphérique.</summary>
    public static (double, bool)? Get()
    {
        var ep = Endpoint();
        if (ep is null) return null;
        try
        {
            if (ep.GetMasterVolumeLevelScalar(out var v) != 0) return null;
            ep.GetMute(out var m);
            return (v * 100.0, m);
        }
        catch { return null; }
    }

    public static void Set(double volume)
    {
        var ep = Endpoint() ?? throw new InvalidOperationException("Aucune sortie audio");
        var g = Guid.Empty;
        ep.SetMasterVolumeLevelScalar((float)Math.Clamp(volume / 100.0, 0, 1), ref g);
        if (volume > 0) ep.SetMute(false, ref g);
    }

    public static void SetMuted(bool muted)
    {
        var ep = Endpoint() ?? throw new InvalidOperationException("Aucune sortie audio");
        var g = Guid.Empty;
        ep.SetMute(muted, ref g);
    }
}

/// <summary>Charge du processeur et de la mémoire.</summary>
static class PcStats
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    static long _idle, _kernel, _user;
    static readonly object Lock = new();

    public static (double, double)? Sample()
    {
        lock (Lock)
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
            double cpu = 0;
            if (_kernel != 0)
            {
                long di = idle - _idle, total = (kernel - _kernel) + (user - _user);
                cpu = total > 0 ? Math.Clamp(100.0 * (1.0 - (double)di / total), 0, 100) : 0;
            }
            _idle = idle; _kernel = kernel; _user = user;
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            double ram = GlobalMemoryStatusEx(ref m) ? m.dwMemoryLoad : 0;
            return (cpu, ram);
        }
    }
}

/// <summary>Chiffrement DPAPI : seul ce compte Windows peut relire le secret.</summary>
static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    struct DATA_BLOB { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref DATA_BLOB data, string? desc, ref DATA_BLOB entropy, IntPtr reserved, IntPtr prompt, int flags, out DATA_BLOB output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref DATA_BLOB data, IntPtr desc, ref DATA_BLOB entropy, IntPtr reserved, IntPtr prompt, int flags, out DATA_BLOB output);

    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    static readonly byte[] Entropy = "IphoneDeck.v1"u8.ToArray();
    const int UiForbidden = 1;

    static byte[] Run(byte[] input, bool protect)
    {
        var inH = GCHandle.Alloc(input, GCHandleType.Pinned);
        var enH = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        try
        {
            var data = new DATA_BLOB { cbData = input.Length, pbData = inH.AddrOfPinnedObject() };
            var ent = new DATA_BLOB { cbData = Entropy.Length, pbData = enH.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref data, "IphoneDeck", ref ent, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref data, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new InvalidOperationException("DPAPI a échoué");
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally { LocalFree(output.pbData); }
        }
        finally { inH.Free(); enH.Free(); }
    }

    public static byte[] Protect(byte[] data) => Run(data, true);
    public static byte[] Unprotect(byte[] data) => Run(data, false);
}

/// <summary>Icônes des programmes (grandes et nettes, avec transparence), via le Shell de Windows.</summary>
static class ShellIcons
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
    }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bindCtx, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
                                                   [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP bmp);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    /// <summary>Icône du fichier en PNG (taille × taille), ou null. À appeler sur un fil STA.</summary>
    public static byte[]? Png(string path, int size)
    {
        IntPtr h = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out h) != 0 || h == IntPtr.Zero) return null;
            if (GetObject(h, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return null;
            // DIB 32 bits avec alpha prémultiplié, lignes de bas en haut
            using var src = new Bitmap(bm.bmWidth, bm.bmHeight, bm.bmWidthBytes, PixelFormat.Format32bppPArgb, bm.bmBits);
            using var copy = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(copy))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);
                if (BottomUp) src.RotateFlip(RotateFlipType.RotateNoneFlipY);
                g.DrawImage(src, 0, 0, size, size);
            }
            using var ms = new MemoryStream();
            copy.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        catch { return null; }
        finally { if (h != IntPtr.Zero) DeleteObject(h); }
    }

    /// <summary>Sens des lignes du bitmap renvoyé par le Shell (vérifié sur Windows 11).</summary>
    internal static bool BottomUp = true;
}
