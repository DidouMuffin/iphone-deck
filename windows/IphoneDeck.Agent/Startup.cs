using Microsoft.Win32;

namespace IphoneDeck.Agent;

/// <summary>Lancement automatique à l'ouverture de session (registre utilisateur, sans droits admin).</summary>
static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "IphoneDeck";

    static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string v && v.Equals(Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>Au tout premier lancement, active le démarrage automatique.</summary>
    public static void EnableOnFirstRun()
    {
        var marker = Path.Combine(Paths.Dir, ".startup-configured");
        if (File.Exists(marker)) return;
        Directory.CreateDirectory(Paths.Dir);
        Set(true);
        File.WriteAllText(marker, DateTime.Now.ToString("O"));
    }
}
