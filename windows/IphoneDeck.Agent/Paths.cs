namespace IphoneDeck.Agent;

static class Paths
{
    public static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IphoneDeck");
    public static readonly string Config = Path.Combine(Dir, "config.json");
    public static readonly string LogFile = Path.Combine(Dir, "agent.log");

    static readonly object LogLock = new();

    public static void Log(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Dir);
                var info = new FileInfo(LogFile);
                if (info.Exists && info.Length > 1_000_000) info.Delete();
                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch { /* le journal ne doit jamais faire planter l'agent */ }
    }
}
