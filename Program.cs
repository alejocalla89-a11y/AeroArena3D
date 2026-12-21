using Microsoft.Xna.Framework;
using System.Runtime.InteropServices;

namespace AeroArena3D;

internal static class Program
{
    internal static string DataDirectory => Environment.GetEnvironmentVariable("AEROARENA_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AeroArena3D");

    private static string CrashLogPath => Path.Combine(DataDirectory, "crash.log");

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
    private static int Main(string[] args)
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
            ConfigureSoftwareRenderer(args);
            using Game game = args.Any(argument =>
                string.Equals(argument, "--classic", StringComparison.OrdinalIgnoreCase))
                ? new ArenaGame()
                : new FullFlightGame();
            game.Run();
            return 0;
        }
        catch (Exception ex)
        {
            LogFatalException("MainLoop", ex);
            return 1;
        }
    }

    private static void ConfigureSoftwareRenderer(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return;
        bool requested = args.Contains("--software-renderer", StringComparer.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("AEROARENA_SOFTWARE_RENDERER") == "1"
            || (Environment.GetEnvironmentVariable("SESSIONNAME")?.StartsWith("RDP-", StringComparison.OrdinalIgnoreCase) ?? false);
        if (!requested) return;
        string folder = Path.Combine(AppContext.BaseDirectory, "SoftwareRenderer");
        string library = Path.Combine(folder, "opengl32.dll");
        if (!File.Exists(library)) return;
        NativeLibrary.Load(Path.Combine(folder, "libgallium_wgl.dll"));
        Environment.SetEnvironmentVariable("SDL_OPENGL_LIBRARY", library);
        Environment.SetEnvironmentVariable("GALLIUM_DRIVER", "llvmpipe");
        Environment.SetEnvironmentVariable("LIBGL_ALWAYS_SOFTWARE", "true");
    }
}
