using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using AeroArena3D;

namespace AeroArena3D.Server;

internal static class Program
{
    private static async Task<int> Main()
    {
        using var shutdown = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, args) =>
        {
            args.Cancel = true;
            shutdown.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;
        using var termination = OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()
            ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                shutdown.Cancel();
            })
            : null;

        TcpListener? health = null;
        Task? healthTask = null;
        try
        {
            NetworkConfiguration config = NetworkConfiguration.FromEnvironment();
            using var session = new NetworkSession(config);
            if (!session.StartHost(OnlineGameType.PvpOpenMap, dedicated: true))
                throw new InvalidOperationException(session.StatusMessage);

            health = new TcpListener(IPAddress.Any, config.HealthPort);
            health.Start();
            healthTask = ServeHealthAsync(health, shutdown.Token);
            var simulation = new BotSimulation(session);
            Log($"Servidor dedicado iniciado UDP {config.Port}, salud TCP {config.HealthPort}, {config.TickRate} Hz, participantes {config.MinimumParticipants}/{config.MaximumParticipants}.");

            int previousHumans = -1;
            int previousBots = -1;
            float delta = 1f / config.TickRate;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(delta));
            try
            {
                while (await timer.WaitForNextTickAsync(shutdown.Token))
                {
                    session.Poll(delta);
                    simulation.Tick(delta);
                    if (session.ConnectedPlayerCount != previousHumans || simulation.Count != previousBots)
                    {
                        previousHumans = session.ConnectedPlayerCount;
                        previousBots = simulation.Count;
                        Log($"Sala: humanos={previousHumans}, bots={previousBots}.");
                    }
                    if (healthTask.IsFaulted)
                        await healthTask;
                }
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // The signal handler requested an ordinary shutdown.
            }

            Log("Servidor detenido.");
            return 0;
        }
        catch (Exception ex)
        {
            Log($"Error: {ex.Message}");
            return 1;
        }
        finally
        {
            shutdown.Cancel();
            health?.Stop();
            if (healthTask != null)
            {
                try { await healthTask; }
                catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
                catch (SocketException) when (shutdown.IsCancellationRequested) { }
                catch (Exception ex) { Log($"Error de salud: {ex.Message}"); }
            }
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static async Task ServeHealthAsync(TcpListener listener, CancellationToken cancellation)
    {
        byte[] response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: 3\r\nConnection: close\r\n\r\nok\n");
        while (!cancellation.IsCancellationRequested)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(cancellation);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                using NetworkStream stream = client.GetStream();
                byte[] request = new byte[1024];
                int read = await stream.ReadAsync(request, timeout.Token);
                if (read > 0)
                    await stream.WriteAsync(response, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
            catch (IOException) { }
        }
    }

    private static void Log(string message) => Console.WriteLine($"[{DateTimeOffset.UtcNow:O}] {message}");
}
