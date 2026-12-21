using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Xna.Framework;

namespace AeroArena3D;

public enum OnlineRole
{
    Offline = 0,
    Host = 1,
    Client = 2
}

public enum OnlineGameType : byte
{
    CoopBosses = 0,
    PvpOpenMap = 1
}

public enum PacketType : byte
{
    JoinRequest = 1,
    JoinAccept = 2,
    PlayerState = 3,
    FireShot = 4,
    FireMissile = 5,
    DeployFlares = 6,
    DamageEvent = 7,
    BossSync = 8,
    Disconnect = 9,
    RoomState = 10,
    BotState = 11
}

public struct BotSnapshot
{
    public int Role;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Yaw;
    public float Pitch;
    public float Roll;
    public int Hull;
    public int MaxHull;
    public bool Alive;
}

public struct RemotePlayerSnapshot
{
    public int Slot;
    public int DesignIndex;
    public Vector3 Position;
    public Vector3 Velocity;
    public float Yaw;
    public float Pitch;
    public float Roll;
    public int Hull;
    public bool Alive;
    public bool TurboActive;
    public int Kills;
    public int Score;
    public string Name;
}

public struct BossSyncSnapshot
{
    public int MissionIndex;
    public int CampaignPhaseInt;
    public int VanguardKills;
    public bool BossAlive;
    public Vector3 BossPos;
    public float BossYaw;
    public float BossPitch;
    public float BossRoll;
    public int BossHull;
    public int BossMaxHull;
    public int BossCombatPhase;
    public float BossSpecialCharge;
    public int BossSpecialSlot;
    public float BossActiveSpecialTimer;
}

public struct NetShotEvent
{
    public int OwnerSlot;
    public Vector3 Position;
    public Vector3 Direction;
    public float Speed;
    public float Range;
    public int Damage;
    public Color Color;
}

public struct NetMissileEvent
{
    public int OwnerSlot;
    public Vector3 Position;
    public Vector3 Direction;
    public int TargetSlot; // -1 = Boss; player or bot slot otherwise.
}

public struct NetDamageEvent
{
    public int AttackerSlot;
    public bool TargetIsBoss;
    public int TargetSlot;
    public int Damage;
}

/// <summary>
/// Non-blocking UDP transport for clients, graphical hosts and dedicated servers.
/// Drive Poll from a single game or server thread.
/// </summary>
public sealed class NetworkSession : IDisposable
{
    public const int DefaultPort = 27015;
    public const int MaxPlayers = 6;
    public const int BotSlotBase = 32;

    private sealed class PeerInfo
    {
        public int Slot;
        public IPEndPoint EndPoint = null!;
        public string Name = "";
        public int DesignIndex;
        public float LastHeardTime;
    }

    private UdpClient? udp;
    private readonly Dictionary<int, PeerInfo> peersBySlot = new();
    private readonly Dictionary<string, PeerInfo> peersByAddr = new();
    private IPEndPoint? hostEndPoint;
    private float localClock;
    private float joinRetryTimer;
    private int roomHumanCount;
    private int roomMinimumParticipants;
    private int roomMaximumParticipants;
    private uint roomSequence;
    private uint receivedRoomSequence;
    private float lastHostPacketTime;
    private string pendingName = "PILOTO";
    private int pendingDesign;

    public NetworkSession(NetworkConfiguration? configuration = null)
    {
        Configuration = (configuration ?? NetworkConfiguration.FromEnvironment()).Validate();
        ResetRoomMetadata();
    }

    public NetworkConfiguration Configuration { get; }
    public bool IsDedicatedServer { get; private set; }
    public int MinimumParticipants => Role == OnlineRole.Host ? Configuration.MinimumParticipants : roomMinimumParticipants;
    public int MaximumParticipants => Role == OnlineRole.Host ? Configuration.MaximumParticipants : roomMaximumParticipants;
    public OnlineRole Role { get; private set; } = OnlineRole.Offline;
    public OnlineGameType GameType { get; private set; } = OnlineGameType.CoopBosses;
    public int LocalSlot { get; private set; }
    public bool Connected { get; private set; }
    public string StatusMessage { get; private set; } = "DESCONECTADO";
    public int ConnectedPlayerCount => Role == OnlineRole.Host ? peersBySlot.Count + (IsDedicatedServer ? 0 : 1) : roomHumanCount;

    // Events drained each frame by FullFlightGame.Multiplayer.cs
    public event Action<int, OnlineGameType, int>? OnClientAccepted;
    public event Action<RemotePlayerSnapshot>? OnPlayerStateReceived;
    public event Action<int>? OnPlayerDisconnected;
    public event Action<NetShotEvent>? OnShotReceived;
    public event Action<NetMissileEvent>? OnMissileReceived;
    public event Action<int, Vector3, Vector3>? OnFlaresReceived;
    public event Action<NetDamageEvent>? OnDamageReceived;
    public event Action<BossSyncSnapshot>? OnBossSyncReceived;
    public event Action<BotSnapshot[]>? OnRoomStateReceived;
    public event Action? OnHostDisconnected;

    public static string GetLocalIPv4Summary()
    {
        var ips = new List<string>();
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                foreach (UnicastIPAddressInformation ip in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string s = ip.Address.ToString();
                        if (!s.StartsWith("169.254."))
                            ips.Add(s);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Ignore interface enumeration errors
        }
        return ips.Count > 0 ? string.Join("  /  ", ips.Take(2)) : "127.0.0.1";
    }

    public bool StartHost(OnlineGameType type, int? port = null, bool dedicated = false)
    {
        Stop();
        try
        {
            int listenPort = port ?? Configuration.Port;
            udp = new UdpClient(listenPort);
            udp.Client.Blocking = false;
            Role = OnlineRole.Host;
            IsDedicatedServer = dedicated;
            GameType = type;
            LocalSlot = 0;
            Connected = true;
            localClock = 0f;
            StatusMessage = $"SALA ACTIVA EN PUERTO {listenPort}";
            return true;
        }
        catch (Exception ex)
        {
            Stop();
            StatusMessage = $"ERROR AL CREAR SALA: {ex.Message}";
            return false;
        }
    }

    public bool StartClient(string hostAddress, int port, string pilotName, int designIndex)
    {
        Stop();
        try
        {
            if (!IPAddress.TryParse(hostAddress.Trim(), out IPAddress? ip))
            {
                IPAddress[] resolved = Dns.GetHostAddresses(hostAddress.Trim());
                ip = resolved.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            }
            if (ip is null || ip.AddressFamily != AddressFamily.InterNetwork)
            {
                StatusMessage = "IP INVALIDA";
                return false;
            }

            udp = new UdpClient(0);
            udp.Client.Blocking = false;
            hostEndPoint = new IPEndPoint(ip, port);
            Role = OnlineRole.Client;
            Connected = false;
            LocalSlot = -1;
            localClock = 0f;
            joinRetryTimer = 0f;
            pendingName = string.IsNullOrWhiteSpace(pilotName) ? "PILOTO" : pilotName;
            pendingDesign = designIndex;
            StatusMessage = $"CONECTANDO A {ip}:{port}...";
            SendJoinRequest();
            return true;
        }
        catch (Exception ex)
        {
            Stop();
            StatusMessage = $"ERROR AL CONECTAR: {ex.Message}";
            return false;
        }
    }

    public void Stop()
    {
        if (udp is not null && (Role == OnlineRole.Host || (Role == OnlineRole.Client && Connected)))
        {
            try
            {
                byte[] pkt = BuildPacket(PacketType.Disconnect, w => w.Write((byte)Math.Max(0, LocalSlot)));
                if (Role == OnlineRole.Client && hostEndPoint is not null)
                    udp.Send(pkt, pkt.Length, hostEndPoint);
                else if (Role == OnlineRole.Host)
                    BroadcastToPeers(pkt, exceptSlot: -1);
            }
            catch (Exception)
            {
                // Best-effort disconnect notify
            }
        }

        udp?.Dispose();
        udp = null;
        peersBySlot.Clear();
        peersByAddr.Clear();
        hostEndPoint = null;
        Role = OnlineRole.Offline;
        Connected = false;
        StatusMessage = "DESCONECTADO";
        LocalSlot = 0;
        ResetRoomMetadata();
        roomSequence = 0;
        receivedRoomSequence = 0;
        lastHostPacketTime = 0;
        localClock = 0;
        joinRetryTimer = 0;
    }

    private void ResetRoomMetadata()
    {
        IsDedicatedServer = false;
        roomHumanCount = 0;
        roomMinimumParticipants = Configuration.MinimumParticipants;
        roomMaximumParticipants = Configuration.MaximumParticipants;
    }

    private void BeginReconnect()
    {
        if (Role != OnlineRole.Client || !Connected) return;
        Connected = false;
        LocalSlot = -1;
        roomHumanCount = 0;
        receivedRoomSequence = 0;
        joinRetryTimer = 0;
        StatusMessage = "SERVIDOR DESCONECTADO. RECONECTANDO...";
        OnHostDisconnected?.Invoke();
    }

    public void Poll(float delta)
    {
        if (udp is null || Role == OnlineRole.Offline)
            return;

        localClock += delta;

        // Client retries JoinRequest at its configured interval until accepted.
        if (Role == OnlineRole.Client && !Connected)
        {
            joinRetryTimer += delta;
            if (joinRetryTimer >= Configuration.ReconnectDelaySeconds)
            {
                joinRetryTimer = 0f;
                SendJoinRequest();
            }
        }

        // Drain all pending UDP datagrams without blocking
        int safety = 0;
        while (udp is not null && udp.Available > 0 && safety++ < 128)
        {
            try
            {
                IPEndPoint remote = new(IPAddress.Any, 0);
                byte[] data = udp.Receive(ref remote);
                if (data.Length > 0)
                    HandlePacket(data, remote);
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (IOException)
            {
                // An incomplete or malformed datagram must not stop the game loop.
            }
            catch (ArgumentException)
            {
                // Invalid packet data is ignored.
            }
        }

        // Expire timed-out peers on Host
        if (Role == OnlineRole.Host && peersBySlot.Count > 0)
        {
            var expired = new List<int>();
            foreach (PeerInfo peer in peersBySlot.Values)
            {
                if (localClock - peer.LastHeardTime > Configuration.PeerTimeoutSeconds)
                    expired.Add(peer.Slot);
            }
            foreach (int slot in expired)
                RemovePeer(slot);
        }
        else if (Role == OnlineRole.Client && Connected && localClock - lastHostPacketTime > Configuration.PeerTimeoutSeconds)
        {
            BeginReconnect();
        }
    }

    public void SendRoomState(IReadOnlyList<BotSnapshot> bots)
    {
        if (Role != OnlineRole.Host || peersBySlot.Count == 0)
            return;
        if (bots.Count > MaximumParticipants - ConnectedPlayerCount)
            throw new ArgumentException("La cantidad de bots excede la capacidad de la sala.", nameof(bots));
        byte[] packet = BuildPacket(IsDedicatedServer ? PacketType.BotState : PacketType.RoomState, w =>
        {
            w.Write(++roomSequence);
            w.Write((byte)ConnectedPlayerCount);
            w.Write((byte)bots.Count);
            foreach (BotSnapshot bot in bots)
            {
                w.Write((byte)bot.Role);
                WriteVec3(w, bot.Position);
                WriteVec3(w, bot.Velocity);
                w.Write(bot.Yaw);
                w.Write(bot.Pitch);
                w.Write(bot.Roll);
                w.Write(bot.Hull);
                w.Write(bot.MaxHull);
                w.Write(bot.Alive);
            }
        });
        BroadcastToPeers(packet, exceptSlot: -1);
    }

    private void SendJoinRequest()
    {
        if (udp is null || hostEndPoint is null)
            return;
        byte[] pkt = BuildPacket(PacketType.JoinRequest, w =>
        {
            w.Write((byte)pendingDesign);
            w.Write(pendingName);
        });
        SafeSend(pkt, hostEndPoint);
    }

    public void SendPlayerState(RemotePlayerSnapshot state)
    {
        if (udp is null || Role == OnlineRole.Offline || (Role == OnlineRole.Client && !Connected))
            return;

        byte[] pkt = BuildPacket(PacketType.PlayerState, w =>
        {
            w.Write((byte)state.Slot);
            w.Write((byte)state.DesignIndex);
            WriteVec3(w, state.Position);
            WriteVec3(w, state.Velocity);
            w.Write(state.Yaw);
            w.Write(state.Pitch);
            w.Write(state.Roll);
            w.Write((short)state.Hull);
            w.Write(state.Alive);
            w.Write(state.TurboActive);
            w.Write((short)state.Kills);
            w.Write(state.Score);
            w.Write(state.Name ?? $"PILOTO {state.Slot + 1:00}");
        });

        if (Role == OnlineRole.Host)
            BroadcastToPeers(pkt, exceptSlot: state.Slot);
        else if (hostEndPoint is not null)
            SafeSend(pkt, hostEndPoint);
    }

    public void SendFireShot(NetShotEvent ev)
    {
        if (udp is null || Role == OnlineRole.Offline || (Role == OnlineRole.Client && !Connected))
            return;

        byte[] pkt = BuildPacket(PacketType.FireShot, w =>
        {
            w.Write((byte)ev.OwnerSlot);
            WriteVec3(w, ev.Position);
            WriteVec3(w, ev.Direction);
            w.Write(ev.Speed);
            w.Write(ev.Range);
            w.Write((short)ev.Damage);
            w.Write(ev.Color.R);
            w.Write(ev.Color.G);
            w.Write(ev.Color.B);
        });

        if (Role == OnlineRole.Host)
            BroadcastToPeers(pkt, exceptSlot: ev.OwnerSlot);
        else if (hostEndPoint is not null)
            SafeSend(pkt, hostEndPoint);
    }

    public void SendFireMissile(NetMissileEvent ev)
    {
        if (udp is null || Role == OnlineRole.Offline || (Role == OnlineRole.Client && !Connected))
            return;

        byte[] pkt = BuildPacket(PacketType.FireMissile, w =>
        {
            w.Write((byte)ev.OwnerSlot);
            WriteVec3(w, ev.Position);
            WriteVec3(w, ev.Direction);
            w.Write((sbyte)ev.TargetSlot);
        });

        if (Role == OnlineRole.Host)
            BroadcastToPeers(pkt, exceptSlot: ev.OwnerSlot);
        else if (hostEndPoint is not null)
            SafeSend(pkt, hostEndPoint);
    }

    public void SendDeployFlares(int slot, Vector3 pos, Vector3 vel)
    {
        if (udp is null || Role == OnlineRole.Offline || (Role == OnlineRole.Client && !Connected))
            return;

        byte[] pkt = BuildPacket(PacketType.DeployFlares, w =>
        {
            w.Write((byte)slot);
            WriteVec3(w, pos);
            WriteVec3(w, vel);
        });

        if (Role == OnlineRole.Host)
            BroadcastToPeers(pkt, exceptSlot: slot);
        else if (hostEndPoint is not null)
            SafeSend(pkt, hostEndPoint);
    }

    public void SendDamage(NetDamageEvent ev)
    {
        if (udp is null || Role == OnlineRole.Offline || (Role == OnlineRole.Client && !Connected))
            return;

        byte[] pkt = BuildPacket(PacketType.DamageEvent, w =>
        {
            w.Write((byte)ev.AttackerSlot);
            w.Write(ev.TargetIsBoss);
            w.Write((byte)Math.Max(0, ev.TargetSlot));
            w.Write((short)ev.Damage);
        });

        if (Role == OnlineRole.Host)
            BroadcastToPeers(pkt, exceptSlot: -1);
        else if (hostEndPoint is not null)
            SafeSend(pkt, hostEndPoint);
    }

    public void SendBossSync(BossSyncSnapshot sync)
    {
        if (udp is null || Role != OnlineRole.Host || peersBySlot.Count == 0)
            return;

        byte[] pkt = BuildPacket(PacketType.BossSync, w =>
        {
            w.Write((byte)sync.MissionIndex);
            w.Write((byte)sync.CampaignPhaseInt);
            w.Write((byte)sync.VanguardKills);
            w.Write(sync.BossAlive);
            WriteVec3(w, sync.BossPos);
            w.Write(sync.BossYaw);
            w.Write(sync.BossPitch);
            w.Write(sync.BossRoll);
            w.Write(sync.BossHull);
            w.Write(sync.BossMaxHull);
            w.Write((byte)sync.BossCombatPhase);
            w.Write(sync.BossSpecialCharge);
            w.Write((byte)sync.BossSpecialSlot);
            w.Write(sync.BossActiveSpecialTimer);
        });

        BroadcastToPeers(pkt, exceptSlot: -1);
    }

    private void HandlePacket(byte[] data, IPEndPoint sender)
    {
        using var ms = new MemoryStream(data);
        using var r = new BinaryReader(ms);
        PacketType type = (PacketType)r.ReadByte();
        string addrKey = sender.ToString();

        if (Role == OnlineRole.Client)
        {
            if (!sender.Equals(hostEndPoint) || (!Connected && type != PacketType.JoinAccept)) return;
            lastHostPacketTime = localClock;
        }
        if (Role == OnlineRole.Host && type != PacketType.JoinRequest)
        {
            if (!peersByAddr.TryGetValue(addrKey, out PeerInfo? known)) return;
            // All client-originated gameplay packets begin with the sender's assigned slot.
            if (type is not (PacketType.PlayerState or PacketType.FireShot or PacketType.FireMissile
                or PacketType.DeployFlares or PacketType.DamageEvent or PacketType.Disconnect)) return;
            if (data.Length < 2 || data[1] != known.Slot) return;
            known.LastHeardTime = localClock;
        }

        switch (type)
        {
            case PacketType.JoinRequest when Role == OnlineRole.Host:
            {
                int design = r.ReadByte();
                string name = r.ReadString();
                if (!peersByAddr.TryGetValue(addrKey, out PeerInfo? peer))
                {
                    int freeSlot = -1;
                    int highestSlot = IsDedicatedServer ? MaximumParticipants : MaximumParticipants - 1;
                    for (int s = 1; s <= highestSlot; s++)
                    {
                        if (!peersBySlot.ContainsKey(s)) { freeSlot = s; break; }
                    }
                    if (freeSlot < 0) return; // Room full.
                    peer = new PeerInfo
                    {
                        Slot = freeSlot,
                        EndPoint = sender,
                        Name = string.IsNullOrWhiteSpace(name) ? $"PILOTO {freeSlot + 1:00}" : name,
                        DesignIndex = design,
                        LastHeardTime = localClock
                    };
                    peersBySlot[freeSlot] = peer;
                    peersByAddr[addrKey] = peer;
                }
                else
                {
                    peer.DesignIndex = design;
                    peer.LastHeardTime = localClock;
                }

                byte[] accept = BuildPacket(PacketType.JoinAccept, w =>
                {
                    w.Write((byte)peer.Slot);
                    w.Write((byte)GameType);
                    w.Write((byte)0);
                    w.Write(IsDedicatedServer);
                    w.Write((byte)MinimumParticipants);
                    w.Write((byte)MaximumParticipants);
                });
                SafeSend(accept, sender);
                StatusMessage = $"SALA ACTIVA  ({ConnectedPlayerCount}/{MaximumParticipants} PILOTOS)";
                break;
            }
            case PacketType.JoinAccept when Role == OnlineRole.Client:
            {
                int assigned = r.ReadByte();
                OnlineGameType gt = (OnlineGameType)r.ReadByte();
                int missionIdx = r.ReadByte();
                bool dedicated = false;
                int minimum = 6;
                int maximum = MaxPlayers;
                if (ms.Position < ms.Length)
                {
                    dedicated = r.ReadBoolean();
                    minimum = r.ReadByte();
                    maximum = r.ReadByte();
                }
                int highestSlot = dedicated ? maximum : maximum - 1;
                if (!Enum.IsDefined(gt) || maximum < 1 || maximum >= BotSlotBase || minimum < 1
                    || minimum > maximum || assigned < 1 || assigned > highestSlot) return;
                if (Connected) return; // Ignore delayed duplicate acknowledgements.
                bool firstConnect = !Connected;
                LocalSlot = assigned;
                GameType = gt;
                Connected = true;
                IsDedicatedServer = dedicated;
                roomMinimumParticipants = minimum;
                roomMaximumParticipants = maximum;
                roomHumanCount = Math.Max(roomHumanCount, dedicated ? 1 : 2);
                StatusMessage = $"CONECTADO COMO PILOTO {LocalSlot + (IsDedicatedServer ? 0 : 1):00}";
                if (firstConnect)
                    OnClientAccepted?.Invoke(assigned, gt, missionIdx);
                break;
            }
            case PacketType.PlayerState:
            {
                var snap = new RemotePlayerSnapshot
                {
                    Slot = r.ReadByte(),
                    DesignIndex = r.ReadByte(),
                    Position = ReadVec3(r),
                    Velocity = ReadVec3(r),
                    Yaw = r.ReadSingle(),
                    Pitch = r.ReadSingle(),
                    Roll = r.ReadSingle(),
                    Hull = r.ReadInt16(),
                    Alive = r.ReadBoolean(),
                    TurboActive = r.ReadBoolean(),
                    Kills = r.ReadInt16(),
                    Score = r.ReadInt32(),
                    Name = r.ReadString()
                };
                if (snap.Slot == LocalSlot || !IsPlayerSlot(snap.Slot)) return;
                OnPlayerStateReceived?.Invoke(snap);
                if (Role == OnlineRole.Host)
                    BroadcastToPeers(data, exceptSlot: snap.Slot);
                break;
            }
            case PacketType.FireShot:
            {
                var ev = new NetShotEvent
                {
                    OwnerSlot = r.ReadByte(),
                    Position = ReadVec3(r),
                    Direction = ReadVec3(r),
                    Speed = r.ReadSingle(),
                    Range = r.ReadSingle(),
                    Damage = r.ReadInt16(),
                    Color = new Color(r.ReadByte(), r.ReadByte(), r.ReadByte())
                };
                if (ev.OwnerSlot == LocalSlot || !IsAircraftSlot(ev.OwnerSlot)) return;
                OnShotReceived?.Invoke(ev);
                if (Role == OnlineRole.Host)
                    BroadcastToPeers(data, exceptSlot: ev.OwnerSlot);
                break;
            }
            case PacketType.FireMissile:
            {
                var ev = new NetMissileEvent
                {
                    OwnerSlot = r.ReadByte(),
                    Position = ReadVec3(r),
                    Direction = ReadVec3(r),
                    TargetSlot = r.ReadSByte()
                };
                if (ev.OwnerSlot == LocalSlot || !IsAircraftSlot(ev.OwnerSlot)
                    || (ev.TargetSlot != -1 && !IsAircraftSlot(ev.TargetSlot))) return;
                OnMissileReceived?.Invoke(ev);
                if (Role == OnlineRole.Host)
                    BroadcastToPeers(data, exceptSlot: ev.OwnerSlot);
                break;
            }
            case PacketType.DeployFlares:
            {
                int slot = r.ReadByte();
                Vector3 pos = ReadVec3(r);
                Vector3 vel = ReadVec3(r);
                if (slot == LocalSlot || !IsAircraftSlot(slot)) return;
                OnFlaresReceived?.Invoke(slot, pos, vel);
                if (Role == OnlineRole.Host)
                    BroadcastToPeers(data, exceptSlot: slot);
                break;
            }
            case PacketType.DamageEvent:
            {
                var ev = new NetDamageEvent
                {
                    AttackerSlot = r.ReadByte(),
                    TargetIsBoss = r.ReadBoolean(),
                    TargetSlot = r.ReadByte(),
                    Damage = r.ReadInt16()
                };
                if (!IsAircraftSlot(ev.AttackerSlot) || (!ev.TargetIsBoss && !IsAircraftSlot(ev.TargetSlot))) return;
                OnDamageReceived?.Invoke(ev);
                if (Role == OnlineRole.Host)
                    BroadcastToPeers(data, exceptSlot: ev.AttackerSlot);
                break;
            }
            case PacketType.BossSync when Role == OnlineRole.Client:
            {
                var sync = new BossSyncSnapshot
                {
                    MissionIndex = r.ReadByte(),
                    CampaignPhaseInt = r.ReadByte(),
                    VanguardKills = r.ReadByte(),
                    BossAlive = r.ReadBoolean(),
                    BossPos = ReadVec3(r),
                    BossYaw = r.ReadSingle(),
                    BossPitch = r.ReadSingle(),
                    BossRoll = r.ReadSingle(),
                    BossHull = r.ReadInt32(),
                    BossMaxHull = r.ReadInt32(),
                    BossCombatPhase = r.ReadByte(),
                    BossSpecialCharge = r.ReadSingle(),
                    BossSpecialSlot = r.ReadByte(),
                    BossActiveSpecialTimer = r.ReadSingle()
                };
                OnBossSyncReceived?.Invoke(sync);
                break;
            }
            case PacketType.Disconnect:
            {
                int slot = r.ReadByte();
                if (Role == OnlineRole.Host)
                    RemovePeer(slot);
                else if (slot == 0)
                {
                    BeginReconnect();
                }
                else if (IsPlayerSlot(slot))
                    OnPlayerDisconnected?.Invoke(slot);
                break;
            }
            case PacketType.RoomState when Role == OnlineRole.Client && Connected && !IsDedicatedServer:
            case PacketType.BotState when Role == OnlineRole.Client && Connected && IsDedicatedServer:
            {
                uint sequence = r.ReadUInt32();
                int humans = r.ReadByte();
                int count = r.ReadByte();
                if (sequence <= receivedRoomSequence || humans < (IsDedicatedServer ? 0 : 1) || humans > MaximumParticipants
                    || count > MaximumParticipants - humans) return;
                var bots = new BotSnapshot[count];
                for (int i = 0; i < count; i++)
                {
                    bots[i] = new BotSnapshot
                    {
                        Role = r.ReadByte(), Position = ReadVec3(r), Velocity = ReadVec3(r),
                        Yaw = r.ReadSingle(), Pitch = r.ReadSingle(), Roll = r.ReadSingle(),
                        Hull = r.ReadInt32(), MaxHull = r.ReadInt32(), Alive = r.ReadBoolean()
                    };
                }
                receivedRoomSequence = sequence;
                roomHumanCount = humans;
                OnRoomStateReceived?.Invoke(bots);
                break;
            }
        }
    }

    private bool IsPlayerSlot(int slot)
    {
        int firstSlot = IsDedicatedServer ? 1 : 0;
        int lastSlot = IsDedicatedServer ? MaximumParticipants : MaximumParticipants - 1;
        return slot >= firstSlot && slot <= lastSlot;
    }

    private bool IsAircraftSlot(int slot) => IsPlayerSlot(slot)
        || (slot >= BotSlotBase && slot < BotSlotBase + MaximumParticipants);

    private void RemovePeer(int slot)
    {
        if (!peersBySlot.Remove(slot, out PeerInfo? peer))
            return;
        peersByAddr.Remove(peer.EndPoint.ToString());
        OnPlayerDisconnected?.Invoke(slot);
        byte[] pkt = BuildPacket(PacketType.Disconnect, w => w.Write((byte)slot));
        BroadcastToPeers(pkt, exceptSlot: slot);
        StatusMessage = $"SALA ACTIVA  ({ConnectedPlayerCount}/{MaximumParticipants} PILOTOS)";
    }

    private void BroadcastToPeers(byte[] data, int exceptSlot)
    {
        foreach (PeerInfo peer in peersBySlot.Values)
        {
            if (peer.Slot == exceptSlot)
                continue;
            SafeSend(data, peer.EndPoint);
        }
    }

    private void SafeSend(byte[] data, IPEndPoint target)
    {
        try
        {
            udp?.Send(data, data.Length, target);
        }
        catch (Exception)
        {
            // Ignore transient UDP socket send errors
        }
    }

    private static byte[] BuildPacket(PacketType type, Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream(96);
        using var w = new BinaryWriter(ms);
        w.Write((byte)type);
        write(w);
        return ms.ToArray();
    }

    private static void WriteVec3(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    private static Vector3 ReadVec3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    public void Dispose() => Stop();
}
