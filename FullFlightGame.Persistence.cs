using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private static Color Rgb(byte r, byte g, byte b) => new(r, g, b);
    private static Color Rgba(byte r, byte g, byte b, byte a) => new(r, g, b, a);

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AeroArena3D", "settings.json");

    private void ApplySavedSettings()
    {
        GameSettings settings = LoadSettings();
        mouseBankSensitivity = Math.Clamp(settings.MouseSensitivity, 0.003f, 0.015f);
        invertMouseY = settings.InvertMouseY;
        fullScreen = settings.FullScreen;
        graphics.IsFullScreen = fullScreen;
        aircraftDesignSelection = Math.Clamp(settings.AircraftDesign, 0, AircraftDesigns.Length - 1);
        bestScore = Math.Max(0, settings.BestScore);
        graphicsQuality = Math.Clamp(settings.GraphicsQuality, 0, 2);
        ApplyQualityPreset();
    }

    private static GameSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new GameSettings();

            return JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(SettingsPath))
                ?? new GameSettings();
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or JsonException)
        {
            return new GameSettings();
        }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var settings = new GameSettings
            {
                MouseSensitivity = mouseBankSensitivity,
                InvertMouseY = invertMouseY,
                FullScreen = fullScreen,
                AircraftDesign = aircraftDesignSelection,
                BestScore = bestScore,
                GraphicsQuality = graphicsQuality
            };
            File.WriteAllText(SettingsPath,
                JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or JsonException)
        {
            // Settings persistence is optional: never block gameplay if it fails.
        }
    }

    private sealed class GameSettings
    {
        public GameSettings()
        {
        }

        public float MouseSensitivity { get; set; } = MouseBankSensitivity;
        public bool InvertMouseY { get; set; }
        public bool FullScreen { get; set; } = true;
        public int AircraftDesign { get; set; }
        public int BestScore { get; set; }
        public int GraphicsQuality { get; set; } = 2;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            netSession.Dispose();
            audio?.Dispose();
            battlefield?.Dispose();
            enemyModel?.Dispose();
            foreach (ShipMesh? cachedModel in playerModelCache)
                cachedModel?.Dispose();
            foreach (ShipMesh? bossMesh in bossModels)
                bossMesh?.Dispose();
            skyBuffer?.Dispose();
            sunBuffer?.Dispose();
            cloudBuffer?.Dispose();
            missileBodyBuffer?.Dispose();
            droneBodyBuffer?.Dispose();
            bossDroneBuffer?.Dispose();
            spaceStarBuffer?.Dispose();
            spaceNebulaBuffer?.Dispose();
            spacePlanetBuffer?.Dispose();
            meteoriteMeshBuffer?.Dispose();
            snowTerrainBuffer?.Dispose();
            snowObstaclesBuffer?.Dispose();
            terrainBuffer?.Dispose();
            terrainDetailBuffer?.Dispose();
            flightArchBuffer?.Dispose();
            waterfallBuffer?.Dispose();
            mountainWaterBuffer?.Dispose();
            terrainTexture?.Dispose();
            terrainPatchTexture?.Dispose();
            aircraftTexture?.Dispose();
            terrainEffect?.Dispose();
            aircraftEffect?.Dispose();
            postEffect?.Dispose();
            bloomEffect?.Dispose();
            sceneTarget?.Dispose();
            bloomTargetA?.Dispose();
            bloomTargetB?.Dispose();
            effect?.Dispose();
            spriteBatch?.Dispose();
            pixel?.Dispose();
            lobbyGlow?.Dispose();
            introLogo?.Dispose();
        }
        base.Dispose(disposing);
    }
}
