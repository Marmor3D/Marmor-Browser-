namespace Marmor;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject?.ToString());
        Application.ThreadException += (_, e) => Log(e.Exception.ToString());
        ApplicationConfiguration.Initialize();
        ToolStripManager.Renderer = new DarkRenderer();
        Application.Run(new MainForm(args));
    }

    public static void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(Settings.Dir);
            File.AppendAllText(Path.Combine(Settings.Dir, "crash.log"), $"[{DateTime.Now:s}] {text}\n\n");
        }
        catch { }
    }
}
