using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private sealed class EscortDrone
    {
        public Vector3 Position { get; set; }
        public Vector3 Target { get; set; }
        public float TimeToRetarget { get; set; }
        public float RotorAngle { get; set; }
        public float RotorSpeed { get; set; }
    }

    private sealed class Aircraft(bool isPlayer, Color color)
    {
        public bool IsPlayer { get; } = isPlayer;
        public bool IsBoss { get; set; }
        public Color Color { get; } = color;
        public EnemyRole Role { get; set; } = EnemyRole.Raider;
        public int MaxHull { get; set; } = 65;
        public Vector3 Position { get; set; }
        public Vector3 Velocity { get; set; }
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float Roll { get; set; }
        public float TargetPitch { get; set; }
        public float Airspeed { get; set; } = isPlayer ? CruiseSpeed : 35f;
        public int Hull { get; set; } = isPlayer ? 100 : 65;
        public bool Alive { get; set; } = true;
        public float FireCooldown { get; set; }
        public float MissileCooldown { get; set; }
        public float RespawnRemaining { get; set; }
        public float InvulnerableRemaining { get; set; }
    }

    private sealed class FlightShot(
        Aircraft owner,
        Vector3 position,
        Vector3 direction,
        float speed,
        float range,
        Color color,
        int damage)
    {
        public Aircraft Owner { get; } = owner;
        public Vector3 Position { get; set; } = position;
        public Vector3 Direction { get; } = direction;
        public float Speed { get; } = speed;
        public float Range { get; } = range;
        public Color Color { get; } = color;
        public int Damage { get; } = damage;
        public float Travelled { get; set; }
        public float Lifetime { get; set; } = 2.5f;
        public bool IsNetworkReplica { get; init; }
    }

    private sealed class GuidedMissile(
        Aircraft owner,
        Vector3 position,
        Vector3 direction,
        Aircraft target)
    {
        public const int TrailCapacity = 24;
        public Aircraft Owner { get; } = owner;
        public Vector3 Position { get; set; } = position;
        public Vector3 Direction { get; set; } = direction;
        public Aircraft? Target { get; set; } = target;
        public Flare? DecoyTarget { get; set; }
        public float Age { get; set; }
        public readonly Vector3[] Trail = new Vector3[TrailCapacity];
        public int TrailCount { get; set; }
        public float TrailTimer { get; set; }
        public bool IsNetworkReplica { get; init; }
    }

    private sealed class Flare(Vector3 position, Vector3 velocity)
    {
        public const int TrailCapacity = 18;
        public Vector3 Position { get; set; } = position;
        public Vector3 Velocity { get; set; } = velocity;
        public float Age { get; set; }
        public bool IsActive => Age < FlareLifetime;
        public readonly Vector3[] Trail = new Vector3[TrailCapacity];
        public int TrailCount { get; set; }
        public float TrailTimer { get; set; }
    }

    private sealed class CrashEffect(
        Vector3 position,
        Vector3 velocity,
        float yaw,
        float pitch,
        float roll,
        bool isPlayer)
    {
        public Vector3 Position { get; } = position;
        public Vector3 Velocity { get; } = velocity;
        public float Yaw { get; } = yaw;
        public float Pitch { get; } = pitch;
        public float Roll { get; } = roll;
        public bool IsPlayer { get; } = isPlayer;
        public float Age { get; set; }
        public float Seed { get; } = position.X * 0.13f + position.Z * 0.27f + yaw * 19f;
    }

    private sealed class BulletImpactEffect(
        Vector3 position,
        Vector3 normal,
        Color color,
        float seed)
    {
        public const float Lifetime = 0.42f;
        public Vector3 Position { get; } = position;
        public Vector3 Normal { get; } = normal.LengthSquared() > 0.001f
            ? Vector3.Normalize(normal)
            : Vector3.Up;
        public Color Color { get; } = color;
        public float Seed { get; } = seed;
        public float Age { get; set; }
    }

    private sealed class MissileImpactEffect(
        Vector3 position,
        Vector3 direction,
        float seed)
    {
        public const float Lifetime = 1.15f;
        public Vector3 Position { get; } = position;
        public Vector3 Direction { get; } = direction.LengthSquared() > 0.001f
            ? Vector3.Normalize(direction)
            : Vector3.Up;
        public float Seed { get; } = seed + position.X * 0.17f
            + position.Y * 0.31f + position.Z * 0.13f;
        public float Age { get; set; }
    }

    private enum MenuScreen
    {
        Intro,
        Main,
        Settings,
        AircraftSelection,
        OnlineLobby,
        Playing,
        Paused,
        RoundOver
    }

    private enum EnemyRole
    {
        Raider,
        Interceptor,
        Gunship,
        MissileBoat
    }

    private readonly record struct EnemyProfile(
        string Name,
        Color Color,
        float Scale,
        int Hull,
        float Speed,
        float TurnRate,
        float FireRange,
        float FireCooldownMin,
        float FireCooldownMax,
        int Damage,
        float ShotSpeed,
        float ShotRange,
        float MissileCooldownMin,
        float MissileCooldownMax);

    private readonly record struct AircraftDesign(
        string Name,
        string ModelFile,
        string Role,
        float[] EngineOffsets,
        Color Armor,
        Color DarkArmor,
        Color Accent,
        Color Canopy,
        Color ExhaustColor,
        float ExhaustZ = -4.82f,
        float ExhaustY = -0.16f,
        float MuzzleZ = 6.05f,
        float FlightCameraDistance = 28f,
        float FlightCameraLookAhead = 22f,
        float FlightCameraHeight = 9f,
        float Speed = 1f,
        float Agility = 1f,
        int ArmorRating = 100,
        int Magazine = 12,
        float Reload = 2.2f,
        int Damage = 28,
        string SpecialTrait = "STANDARD LOADOUT",
        Color? ShotColor = null,
        float[]? GunOffsets = null,
        float ShotSpeedMultiplier = 1f,
        float ShotRangeMultiplier = 1f,
        float FireRateMultiplier = 1f,
        int MissileSalvo = 1,
        float MissileCooldownMultiplier = 1f,
        float FlareCooldownMultiplier = 1f,
        float TurboDurationMultiplier = 1f,
        float TurboRechargeMultiplier = 1f);

    private readonly record struct FlightArch(
        Vector3 Center,
        Vector3 Forward,
        Vector3 Right,
        float BaseHeight,
        float HalfDepth,
        float FloorHeight,
        float OuterRadius,
        float InnerRadius,
        float SpringHeight);

    private readonly record struct TerrainChunkRange(
        int StartVertex,
        int VertexCount,
        BoundingSphere Bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct TerrainVertex(
        Vector3 position, Color color, Vector3 normal, Vector2 textureCoordinate) : IVertexType
    {
        public static readonly VertexDeclaration Declaration = new(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Color, VertexElementUsage.Color, 0),
            new VertexElement(16, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(28, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));

        public Vector3 Position = position;
        public Color Color = color;
        public Vector3 Normal = normal;
        public Vector2 TextureCoordinate = textureCoordinate;
        public readonly VertexDeclaration VertexDeclaration => Declaration;
    }
}
