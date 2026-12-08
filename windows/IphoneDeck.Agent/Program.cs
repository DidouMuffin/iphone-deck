namespace IphoneDeck.Agent;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "IphoneDeck.Agent.SingleInstance", out bool first);
        if (!first) return; // déjà lancé
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
