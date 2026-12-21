using System.Globalization;

namespace AeroArena3D;

public sealed record NetworkConfiguration
{
    public int Port { get; init; } = NetworkSession.DefaultPort;
    public int MinimumParticipants { get; init; } = 6;
    public int MaximumParticipants { get; init; } = NetworkSession.MaxPlayers;
    public int TickRate { get; init; } = 30;
    public float PeerTimeoutSeconds { get; init; } = 8f;
    public int HealthPort { get; init; } = 27016;
    public float ReconnectDelaySeconds { get; init; } = 0.6f;

    public static NetworkConfiguration FromEnvironment()
    {
        var defaults = new NetworkConfiguration();
        return new NetworkConfiguration
        {
            Port = ReadInt("AEROARENA_PORT", defaults.Port),
            MinimumParticipants = ReadInt("AEROARENA_MIN_PLAYERS", defaults.MinimumParticipants),
            MaximumParticipants = ReadInt("AEROARENA_MAX_PLAYERS", defaults.MaximumParticipants),
            TickRate = ReadInt("AEROARENA_TICK_RATE", defaults.TickRate),
            PeerTimeoutSeconds = ReadFloat("AEROARENA_PEER_TIMEOUT", defaults.PeerTimeoutSeconds),
            HealthPort = ReadInt("AEROARENA_HEALTH_PORT", defaults.HealthPort),
            ReconnectDelaySeconds = ReadFloat("AEROARENA_RECONNECT_DELAY", defaults.ReconnectDelaySeconds)
        }.Validate();
    }

    public NetworkConfiguration Validate()
    {
        if (Port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port));
        if (HealthPort is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(HealthPort));
        if (MaximumParticipants is < 1 or >= NetworkSession.BotSlotBase) throw new ArgumentOutOfRangeException(nameof(MaximumParticipants));
        if (MinimumParticipants < 1 || MinimumParticipants > MaximumParticipants) throw new ArgumentOutOfRangeException(nameof(MinimumParticipants));
        if (TickRate is < 1 or > 240) throw new ArgumentOutOfRangeException(nameof(TickRate));
        if (!float.IsFinite(PeerTimeoutSeconds) || PeerTimeoutSeconds is < 0.1f or > 3600f) throw new ArgumentOutOfRangeException(nameof(PeerTimeoutSeconds));
        if (!float.IsFinite(ReconnectDelaySeconds) || ReconnectDelaySeconds is < 0.05f or > 60f) throw new ArgumentOutOfRangeException(nameof(ReconnectDelaySeconds));
        return this;
    }

    private static int ReadInt(string name, int fallback)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)) return result;
        throw new FormatException($"{name} debe ser un entero válido.");
    }

    private static float ReadFloat(string name, float fallback)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result)) return result;
        throw new FormatException($"{name} debe ser un número válido.");
    }
}
