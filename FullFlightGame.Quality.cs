using System.Diagnostics;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace AeroArena3D;

internal sealed partial class FullFlightGame
{
    // Optional read-only diagnostic output for the external pre-production test suite.
    private readonly string? qualityStatePath = Environment.GetEnvironmentVariable("AEROARENA_QA_STATE");
    private long qualityLastWrite;
    private int qualityPlayerShots;
    private int qualityBotShots;
    private int qualityBoundaryHits;

    private void PrepareQualityBoundaryScenario()
    {
        // Place the aircraft near the real map edge for a repeatable boundary test.
        if (string.IsNullOrWhiteSpace(qualityStatePath) || currentGameMode != GameMode.SoloArena
            || Environment.GetEnvironmentVariable("AEROARENA_QA_SCENARIO") != "boundary") return;
        player.Position = new Vector3(WorldHalfSize - 40f, 1000f, 0f);
        player.Yaw = MathHelper.PiOver2;
        player.Airspeed = PlayerCruiseSpeed;
        player.Velocity = Forward(player.Yaw, 0f) * player.Airspeed;
    }

    private void PrepareQualityNetworkScenario()
    {
        // Arrange a repeatable in-range encounter; the normal AI still moves and fires.
        if (string.IsNullOrWhiteSpace(qualityStatePath)
            || Environment.GetEnvironmentVariable("AEROARENA_QA_SCENARIO") != "network") return;
        player.Position = new Vector3(0f, 1000f, 0f);
        player.Yaw = 0f;
        player.Velocity = Forward(0f, 0f) * player.Airspeed;
        for (int i = 0; i < onlineBackfillBots.Count; i++)
        {
            Aircraft bot = onlineBackfillBots[i];
            bot.Position = player.Position + new Vector3((i - 2) * 18f, 0f, 70f + 12f * i);
            bot.Yaw = 0f;
            bot.Velocity = Forward(0f, 0f) * bot.Airspeed;
            bot.FireCooldown = 0.3f;
        }
    }

    private void WriteQualityState()
    {
        if (string.IsNullOrWhiteSpace(qualityStatePath)) return;
        long now = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(qualityLastWrite, now).TotalSeconds < 0.15) return;
        qualityLastWrite = now;

        object Position(Vector3 vector) => new { x = vector.X, y = vector.Y, z = vector.Z };
        var state = new
        {
            elapsed, ready = terrainReady, screen = menuScreen.ToString(), mode = currentGameMode.ToString(),
            active = IsActive, width = GraphicsDevice.Viewport.Width, height = GraphicsDevice.Viewport.Height,
            pointerMode = flightPointerMode, control = pressedFlightControl.ToString(),
            player = new { position = Position(player.Position), player.Airspeed, player.Roll, player.Yaw, player.Alive,
                ammunition, shots = qualityPlayerShots, boundaryHits = qualityBoundaryHits },
            limits = new { horizontal = WorldHalfSize, minAltitude = MinimumAltitude, maxAltitude = MaximumAltitude },
            network = new { role = netSession.Role.ToString(), netSession.Connected, humans = netSession.ConnectedPlayerCount,
                dedicated = netSession.IsDedicatedServer, localSlot = netSession.LocalSlot, port = netSession.Configuration.Port,
                host = onlineIpInput, status = netSession.StatusMessage, reconnecting = onlineReconnecting,
                remoteCount = remotePilots.Count, remoteSlots = remotePilots.Keys.Order().ToArray(),
                minimumParticipants = netSession.MinimumParticipants, maximumParticipants = netSession.MaximumParticipants,
                botCount = onlineBackfillBots.Count, botShots = qualityBotShots,
                bots = onlineBackfillBots.Select(b => new { position = Position(b.Position), b.Alive }).ToArray() },
            buttons = FlightControls.Select((c, i) => new { name = c.Control.ToString(), bounds = GetFlightControlBounds(i) })
                .Concat(new[] { new { name = "Mode", bounds = GetLobbyModeButton() },
                    new { name = "Start", bounds = GetLobbyStartButton() }, new { name = "Online", bounds = GetLobbyOnlineTab() },
                    new { name = "ServerAddress", bounds = GetOnlineLobbyOptionBounds(2) }, new { name = "JoinServer", bounds = GetOnlineLobbyOptionBounds(3) } })
                .ToDictionary(c => c.name, c => new { x = c.bounds.X, y = c.bounds.Y, width = c.bounds.Width, height = c.bounds.Height })
        };

        try
        {
            string temporary = qualityStatePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(state));
            File.Move(temporary, qualityStatePath, overwrite: true);
        }
        catch (IOException)
        {
            // A reader may temporarily hold the file open. Retry on the next frame.
        }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }
}
