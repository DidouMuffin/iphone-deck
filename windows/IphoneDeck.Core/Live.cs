using System.Globalization;
using System.Text.Json.Nodes;

namespace IphoneDeck.Core;

/// <summary>Dernières infos en direct connues (null = indisponible).</summary>
public sealed class LiveState
{
    /// <summary>{ cpu, ram } en pourcentage.</summary>
    public JsonObject? Pc;
    /// <summary>Instantané d'<see cref="ObsClient"/> (connected, live, rec, scene, audio…).</summary>
    public JsonObject? Obs;
    /// <summary>Message « media » (title, artist, playing, volume, muted…).</summary>
    public JsonObject? Media;
    /// <summary>Pochette en base64.</summary>
    public string? Cover;
    /// <summary>Heure affichée (remplaçable dans les tests).</summary>
    public Func<DateTime> Now = () => DateTime.Now;
}

/// <summary>
/// Propriété <c>"show"</c> d'un bouton : affiche une info en direct, même sans Islet.
/// Mêmes règles que <see cref="IsletBindings"/> : <c>On</c> pilote iconOn / labelOn / backgroundOn.
/// </summary>
public static class LiveBindings
{
    public static IsletLook Evaluate(string binding, LiveState s)
    {
        string key = binding.Trim(), arg = "";
        int colon = key.IndexOf(':');
        if (colon >= 0) { arg = key[(colon + 1)..].Trim(); key = key[..colon].Trim(); }
        key = key.ToLowerInvariant();

        switch (key)
        {
            case "clock": return new(null, s.Now().ToString("HH:mm", CultureInfo.InvariantCulture), false);
            case "date": return new(null, s.Now().ToString("ddd d MMM", new CultureInfo("fr-FR")), false);
            case "cpu" or "ram":
                {
                    var v = IsletLink.Num(s.Pc, key);
                    return v is double d ? new(d >= 90, $"{key.ToUpperInvariant()} {d:0} %", false) : new(false, null, false);
                }
            case "volume":
                {
                    var v = IsletLink.Num(s.Media, "volume");
                    return new(Bool(s.Media, "muted"), v is double d ? $"{d:0} %" : null, false);
                }
            case "media" or "nowplaying":
                return new(Bool(s.Media, "playing"), Bool(s.Media, "has") ? NonEmpty(Str(s.Media, "title")) : null, true);
            case "cover": return new(Bool(s.Media, "playing"), null, true);
            case "playing": return new(Bool(s.Media, "playing"), null, false);
            case "title": return new(null, Bool(s.Media, "has") ? NonEmpty(Str(s.Media, "title")) : null, false);
            case "artist": return new(null, Bool(s.Media, "has") ? NonEmpty(Str(s.Media, "artist")) : null, false);

            case "obs": return new(Bool(s.Obs, "connected"), null, false);
            case "obs.live":
                return Bool(s.Obs, "live") ? new(true, Duration(IsletLink.Num(s.Obs, "liveMs")), false) : new(false, null, false);
            case "obs.rec":
                return Bool(s.Obs, "rec") ? new(true, Duration(IsletLink.Num(s.Obs, "recMs")), false) : new(false, null, false);
            case "obs.scene" when arg.Length == 0: return new(null, NonEmpty(Str(s.Obs, "scene")), false);
            case "obs.scene": return new(Bool(s.Obs, "connected") && IsletBindings.SceneMatches(Str(s.Obs, "scene"), arg), null, false);
            case "obs.mute":
                {
                    var input = ObsClient.FindAudio(s.Obs, arg.Length == 0 ? "mic" : arg);
                    return new(input is not null && Bool(input, "muted"), null, false);
                }
            case "obs.source":
                {
                    var src = (IsletLink.Get(s.Obs, "sources") as JsonArray)?.OfType<JsonObject>()
                        .FirstOrDefault(x => IsletBindings.SceneMatches(Str(x, "name"), arg));
                    return new(src is not null && Bool(src, "on"), null, false);
                }
            default: return new(null, null, false);
        }
    }

    static string Duration(double? ms)
    {
        var t = TimeSpan.FromMilliseconds(ms ?? 0);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    internal static string? Str(JsonObject? s, params string[] path) =>
        IsletLink.Get(s, path) is JsonValue v && v.TryGetValue<string>(out var str) ? str : null;

    internal static bool Bool(JsonObject? s, params string[] path) =>
        IsletLink.Get(s, path) is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
