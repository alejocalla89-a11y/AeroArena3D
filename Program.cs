using Microsoft.Xna.Framework;

namespace AeroArena3D;

internal static class Program
{
    private static string CrashLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AeroArena3D", "crash.log");

    private static void LogFatalException(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";
            File.AppendAllText(CrashLogPath, entry);
        }
        catch
        {
            // Never throw from the crash logger itself.
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogFatalException("UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogFatalException("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        try
        {
            using Game game = args.Any(argument =>
                string.Equals(argument, "--classic", StringComparison.OrdinalIgnoreCase))
                ? new ArenaGame()
                : new FullFlightGame();
            game.Run();
        }
        catch (Exception ex)
        {
            LogFatalException("MainLoop", ex);
        }
    }
}
