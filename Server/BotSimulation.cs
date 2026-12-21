using Microsoft.Xna.Framework;

namespace AeroArena3D.Server;

/// <summary>Runs the dedicated PvP room's computer-controlled pilots without a graphics or audio device.</summary>
internal sealed class BotSimulation
{
    private const int BotHull = 100;
    private const float BotSpeed = 140f;
    private const float ShotRange = 500f;
    private const float ShotSpeed = 550f;
    private const int ShotDamage = 6;
    private readonly NetworkSession session;
    private readonly Dictionary<int, RemotePlayerSnapshot> humans = new();
    private readonly List<Bot> bots = new();

    private sealed class Bot
    {
        public BotSnapshot Snapshot;
        public float ShotCooldown;
        public float RespawnCooldown;
    }

    public int Count => bots.Count;

    public BotSimulation(NetworkSession session)
    {
        this.session = session;
        session.OnPlayerStateReceived += RecordPilot;
        session.OnPlayerDisconnected += RemovePilot;
        session.OnDamageReceived += ReceiveDamage;
    }

    public void Tick(float delta)
    {
        int desired = session.ConnectedPlayerCount == 0
            ? 0
            : Math.Max(0, session.MinimumParticipants - session.ConnectedPlayerCount);
        while (bots.Count > desired)
            bots.RemoveAt(bots.Count - 1);
        while (bots.Count < desired)
            bots.Add(CreateBot(bots.Count));

        for (int index = 0; index < bots.Count; index++)
            UpdateBot(bots[index], index, delta);

        session.SendRoomState(bots.Select(bot => bot.Snapshot).ToArray());
    }

    private void RecordPilot(RemotePlayerSnapshot pilot)
    {
        if (pilot.Slot > 0 && pilot.Slot < NetworkSession.BotSlotBase
            && float.IsFinite(pilot.Position.X) && float.IsFinite(pilot.Position.Y)
            && float.IsFinite(pilot.Position.Z))
            humans[pilot.Slot] = pilot;
    }

    private void RemovePilot(int slot) => humans.Remove(slot);

    private void ReceiveDamage(NetDamageEvent damage)
    {
        int index = damage.TargetSlot - NetworkSession.BotSlotBase;
        if (damage.TargetIsBoss || index < 0 || index >= bots.Count || damage.Damage <= 0)
            return;

        Bot bot = bots[index];
        if (!bot.Snapshot.Alive)
            return;

        bot.Snapshot.Hull = Math.Max(0, bot.Snapshot.Hull - damage.Damage);
        if (bot.Snapshot.Hull == 0)
        {
            bot.Snapshot.Alive = false;
            bot.Snapshot.Velocity = Vector3.Zero;
            bot.RespawnCooldown = 3f;
        }
    }

    private Bot CreateBot(int index)
    {
        float angle = MathHelper.TwoPi * index / session.MinimumParticipants;
        Vector3 center = humans.Values.FirstOrDefault(pilot => pilot.Alive).Position;
        Vector3 position = center + new Vector3(MathF.Sin(angle) * 440f, 160f, MathF.Cos(angle) * 440f);
        return new Bot
        {
            Snapshot = new BotSnapshot
            {
                Role = index % 4,
                Position = ClampPosition(position),
                Hull = BotHull,
                MaxHull = BotHull,
                Alive = true
            },
            ShotCooldown = 1.5f + index * 0.2f
        };
    }

    private static Vector3 ClampPosition(Vector3 position) => new(
        Math.Clamp(position.X, -3500f, 3500f),
        Math.Clamp(position.Y, 150f, 1700f),
        Math.Clamp(position.Z, -3500f, 3500f));

    private void UpdateBot(Bot bot, int index, float delta)
    {
        if (!bot.Snapshot.Alive)
        {
            bot.RespawnCooldown -= delta;
            if (bot.RespawnCooldown <= 0f)
                bots[index] = CreateBot(index);
            return;
        }

        RemotePlayerSnapshot? target = null;
        float nearestDistance = float.MaxValue;
        foreach (RemotePlayerSnapshot pilot in humans.Values)
        {
            if (!pilot.Alive)
                continue;
            float distance = Vector3.DistanceSquared(bot.Snapshot.Position, pilot.Position);
            if (distance < nearestDistance)
            {
                target = pilot;
                nearestDistance = distance;
            }
        }

        Vector3 waypoint = target?.Position ?? new Vector3(0f, 200f, 0f);
        Vector3 offset = waypoint - bot.Snapshot.Position;
        float distanceToTarget = offset.Length();
        Vector3 direction = distanceToTarget > 0.01f ? offset / distanceToTarget : Vector3.Forward;
        Vector3 flightDirection = direction;

        // Bank past nearby pilots and circle back rather than flying through them.
        if (distanceToTarget < 220f)
            flightDirection = Vector3.Normalize(new Vector3(-direction.Z + 0.01f, 0.2f, direction.X));

        bot.Snapshot.Velocity = flightDirection * BotSpeed;
        bot.Snapshot.Position = ClampPosition(bot.Snapshot.Position + bot.Snapshot.Velocity * delta);
        bot.Snapshot.Yaw = MathF.Atan2(flightDirection.X, -flightDirection.Z);
        bot.Snapshot.Pitch = MathF.Asin(Math.Clamp(flightDirection.Y, -1f, 1f));
        bot.Snapshot.Roll = 0f;

        bot.ShotCooldown = Math.Max(0f, bot.ShotCooldown - delta);
        if (target is { } enemy && distanceToTarget is > 220f and < ShotRange && bot.ShotCooldown <= 0f)
        {
            int slot = NetworkSession.BotSlotBase + index;
            session.SendFireShot(new NetShotEvent
            {
                OwnerSlot = slot,
                Position = bot.Snapshot.Position + direction * 8f,
                Direction = direction,
                Speed = ShotSpeed,
                Range = ShotRange,
                Damage = ShotDamage,
                Color = Color.OrangeRed
            });
            session.SendDamage(new NetDamageEvent
            {
                AttackerSlot = slot,
                TargetSlot = enemy.Slot,
                Damage = ShotDamage
            });
            bot.ShotCooldown = 2.8f;
        }
    }
}
