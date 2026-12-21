using Microsoft.Xna.Framework;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AeroArena3D;

internal static class Program
{
    internal static string DataDirectory => Environment.GetEnvironmentVariable("AEROARENA_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AeroArena3D");

    private static string CrashLogPath => Path.Combine(DataDirectory, "crash.log");
    private static string RendererLogPath => Path.Combine(DataDirectory, "renderer.log");
    private const string SoftwareRendererArgument = "--software-renderer";

    /// <summary>Se activa al dibujar el primer frame: a partir de ahi el OpenGL del equipo funciona.</summary>
    internal static volatile bool FirstFrameRendered;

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

        bool softwareRenderer = false;
        try
        {
            softwareRenderer = ConfigureSoftwareRenderer(args);
            using Game game = args.Any(argument =>
                string.Equals(argument, "--classic", StringComparison.OrdinalIgnoreCase))
                ? new ArenaGame()
                : new FullFlightGame();
            game.Run();
            return 0;
        }
        catch (Exception ex)
        {
            // Si falla antes del primer frame, el OpenGL del equipo no sirve (p. ej. una maquina
            // virtual sin aceleracion grafica): relanzar con el renderizador por software incluido.
            // Aqui el juego fallido ya libero su ventana (el using se cerro al salir del try).
            if (!softwareRenderer && !FirstFrameRendered && TryRestartWithSoftwareRenderer(args, ex))
                return 0;
            LogFatalException("MainLoop", ex);
            return 1;
        }
    }

    private static bool TryRestartWithSoftwareRenderer(string[] args, Exception cause)
    {
        if (!OperatingSystem.IsWindows()
            || args.Contains(SoftwareRendererArgument, StringComparer.OrdinalIgnoreCase)
            || !File.Exists(Path.Combine(AppContext.BaseDirectory, "SoftwareRenderer", "opengl32.dll"))
            || Environment.ProcessPath is not { } executable)
            return false;
        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory
            };
            foreach (string argument in args)
                startInfo.ArgumentList.Add(argument);
            startInfo.ArgumentList.Add(SoftwareRendererArgument);
            if (Process.Start(startInfo) is null)
                return false;
            WriteRendererLog($"OpenGL por hardware no disponible ({cause.GetType().Name}: {cause.Message}). "
                + "Reiniciado con el renderizador por software.");
            return true;
        }
        catch (Exception ex)
        {
            WriteRendererLog($"No se pudo reiniciar con el renderizador por software: {ex.Message}");
            return false;
        }
    }

    // Registro informativo aparte de crash.log: el cambio de renderizador no es un fallo del juego.
    private static void WriteRendererLog(string message)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.AppendAllText(RendererLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Nunca fallar por el registro.
        }
    }

    private static bool ConfigureSoftwareRenderer(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return false;
        bool requested = args.Contains(SoftwareRendererArgument, StringComparer.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("AEROARENA_SOFTWARE_RENDERER") == "1"
            || (Environment.GetEnvironmentVariable("SESSIONNAME")?.StartsWith("RDP-", StringComparison.OrdinalIgnoreCase) ?? false);
        if (!requested) return false;
        string folder = Path.Combine(AppContext.BaseDirectory, "SoftwareRenderer");
        string library = Path.Combine(folder, "opengl32.dll");
        if (!File.Exists(library)) return false;
        NativeLibrary.Load(Path.Combine(folder, "libgallium_wgl.dll"));
        Environment.SetEnvironmentVariable("SDL_OPENGL_LIBRARY", library);
        Environment.SetEnvironmentVariable("GALLIUM_DRIVER", "llvmpipe");
        Environment.SetEnvironmentVariable("LIBGL_ALWAYS_SOFTWARE", "true");
        return true;
    }
}
