using System.Diagnostics;
using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using IphoneDeck.Core;
using Windows.Media.Control;

namespace IphoneDeck.Agent;

/// <summary>Ce que Windows fournit au Deck : programmes, musique, volume, stats, mot de passe OBS.</summary>
sealed class WindowsPlatform : IDeckPlatform
{
    GlobalSystemMediaTransportControlsSessionManager? _media;
    DateTime _mediaRetry;

    // ------------------------------------------------------------------ programmes installés

    static readonly string[] Junk = { "uninstall", "désinstaller", "desinstaller", "readme", "lisez-moi", "help", "aide", "documentation", "website", "site web", "license", "licence", "release notes" };

    public Task<IReadOnlyList<AppInfo>> GetAppsAsync(CancellationToken ct)
    {
        // les icônes du Shell se lisent sur un fil STA
        var tcs = new TaskCompletionSource<IReadOnlyList<AppInfo>>();
        var t = new Thread(() =>
        {
            try { tcs.SetResult(ScanApps()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }) { IsBackground = true, Name = "Apps" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    static List<AppInfo> ScanApps()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        };
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Where(r => r.Length > 0 && Directory.Exists(r)))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 })
                                 .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".url", StringComparison.OrdinalIgnoreCase));
            }
            catch { continue; }
            foreach (var f in files)
            {
                var name = Path.GetFileNameWithoutExtension(f).Trim();
                if (name.Length == 0) continue;
                var low = name.ToLowerInvariant();
                if (Junk.Any(low.Contains)) continue;
                byName.TryAdd(name, f);
            }
        }
        return byName.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(kv => new AppInfo(kv.Key, kv.Value, ShellIcons.Png(kv.Value, 96) is { } png ? Convert.ToBase64String(png) : null))
            .ToList();
    }

    // ------------------------------------------------------------------ musique (contrôles média de Windows)

    async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync()
    {
        if (_media is null)
        {
            if (DateTime.UtcNow < _mediaRetry) return null;
            try { _media = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
            catch { _mediaRetry = DateTime.UtcNow.AddSeconds(30); return null; }
        }
        try { return _media.GetCurrentSession(); }
        catch { _media = null; return null; }
    }

    public async Task<MediaInfo?> GetMediaAsync(CancellationToken ct)
    {
        var s = await SessionAsync();
        if (s is null) return null;
        var props = await s.TryGetMediaPropertiesAsync();
        if (props is null || string.IsNullOrEmpty(props.Title)) return null;
        var info = s.GetPlaybackInfo();
        bool playing = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var tl = s.GetTimelineProperties();
        double pos = tl.Position.TotalSeconds, dur = (tl.EndTime - tl.StartTime).TotalSeconds;
        if (playing && tl.LastUpdatedTime.Year > 2000) pos += (DateTimeOffset.Now - tl.LastUpdatedTime).TotalSeconds;
        if (dur > 0) pos = Math.Clamp(pos, 0, dur);
        string app = s.SourceAppUserModelId ?? "";
        return new MediaInfo(playing, props.Title ?? "", props.Artist ?? "", props.AlbumTitle ?? "", app,
                             Math.Max(0, pos), Math.Max(0, dur), $"{props.Title}|{props.Artist}|{props.AlbumTitle}");
    }

    public async Task<byte[]?> GetCoverAsync(CancellationToken ct)
    {
        var s = await SessionAsync();
        if (s is null) return null;
        var props = await s.TryGetMediaPropertiesAsync();
        if (props?.Thumbnail is null) return null;
        using var ras = await props.Thumbnail.OpenReadAsync();
        using var stream = ras.AsStreamForRead();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return Shrink(ms.ToArray(), 300);
    }

    /// <summary>Réduit une image à « max » pixels de côté, en JPEG.</summary>
    internal static byte[]? Shrink(byte[] data, int max)
    {
        try
        {
            using var src = Image.FromStream(new MemoryStream(data));
            double k = Math.Min(1.0, (double)max / Math.Max(src.Width, src.Height));
            int w = Math.Max(1, (int)(src.Width * k)), h = Math.Max(1, (int)(src.Height * k));
            using var dst = new Bitmap(w, h);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, w, h);
            }
            using var ms = new MemoryStream();
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            var p = new EncoderParameters(1) { Param = { [0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L) } };
            dst.Save(ms, jpeg, p);
            return ms.ToArray();
        }
        catch { return null; }
    }

    public async Task MediaCommandAsync(string command, double? value, CancellationToken ct)
    {
        var s = await SessionAsync();
        if (s is null)
        {
            // aucun lecteur ne s'annonce à Windows : touches multimédia classiques
            switch (command)
            {
                case "playpause": Keyboard.Tap(0xB3); break;
                case "next": Keyboard.Tap(0xB0); break;
                case "previous": Keyboard.Tap(0xB1); break;
            }
            return;
        }
        switch (command)
        {
            case "playpause": await s.TryTogglePlayPauseAsync(); break;
            case "next": await s.TrySkipNextAsync(); break;
            case "previous": await s.TrySkipPreviousAsync(); break;
            case "seek": await s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(Math.Max(0, value ?? 0)).Ticks); break;
        }
    }

    // ------------------------------------------------------------------ volume, stats

    public (double Volume, bool Muted)? GetVolume() => SystemVolume.Get();
    public void SetVolume(double volume) => SystemVolume.Set(volume);
    public void SetMuted(bool muted) => SystemVolume.SetMuted(muted);
    public (double Cpu, double Ram)? SamplePc() => PcStats.Sample();

    // ------------------------------------------------------------------ OBS

    static readonly string ObsSecretFile = Path.Combine(Paths.Dir, "obs.bin");
    static readonly string ObsWebsocketConfig = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio", "plugin_config", "obs-websocket", "config.json");

    public void SaveObsPassword(string? password)
    {
        if (password is null) { try { File.Delete(ObsSecretFile); } catch { } return; }
        Directory.CreateDirectory(Paths.Dir);
        File.WriteAllBytes(ObsSecretFile, Dpapi.Protect(System.Text.Encoding.UTF8.GetBytes(password)));
    }

    /// <summary>
    /// Port et mot de passe d'obs-websocket : celui saisi sur l'iPhone (chiffré DPAPI) d'abord,
    /// sinon celui de la config locale d'OBS. Jamais écrit dans le journal.
    /// </summary>
    public static (int Port, string? Password) ObsSettings(int configuredPort)
    {
        int port = configuredPort;
        string? password = null;
        try
        {
            if (File.Exists(ObsSecretFile))
                password = System.Text.Encoding.UTF8.GetString(Dpapi.Unprotect(File.ReadAllBytes(ObsSecretFile)));
        }
        catch { password = null; }
        try
        {
            if (File.Exists(ObsWebsocketConfig) && JsonNode.Parse(File.ReadAllText(ObsWebsocketConfig)) is JsonObject o)
            {
                if (port <= 0 && o["server_port"] is JsonValue pv && pv.TryGetValue<int>(out var p)) port = p;
                bool auth = o["auth_required"] is JsonValue av && av.TryGetValue<bool>(out var a) && a;
                if (password is null && auth && o["server_password"] is JsonValue sv && sv.TryGetValue<string>(out var s)) password = s;
            }
        }
        catch { }
        return (port > 0 ? port : ObsClient.DefaultPort, password);
    }

    public static bool ObsRunning()
    {
        foreach (var n in new[] { "obs64", "obs32", "obs" })
        {
            var ps = Process.GetProcessesByName(n);
            bool any = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
            if (any) return true;
        }
        return false;
    }
}
