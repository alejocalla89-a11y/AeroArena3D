using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Xna.Framework;

namespace AeroArena3D;

internal enum OnlineRole
{
    Offline = 0,
    Host = 1,
    Client = 2
}

internal enum OnlineGameType : byte
{
    CoopBosses = 0,
    PvpOpenMap = 1
}

internal enum PacketType : byte
{
    JoinRequest = 1,
    JoinAccept = 2,
    PlayerState = 3,
    FireShot = 4,
    FireMissile = 5,
    DeployFlares = 6,
    DamageEvent = 7,
    BossSync = 8,
    Disconnect = 9
}

internal struct RemotePlayerSnapshot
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

internal struct BossSyncSnapshot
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

internal struct NetShotEvent
{
    public int OwnerSlot;
    public Vector3 Position;
    public Vector3 Direction;
    public float Speed;
    public float Range;
    public int Damage;
    public Color Color;
}

internal struct NetMissileEvent
{
    public int OwnerSlot;
    public Vector3 Position;
    public Vector3 Direction;
    public int TargetSlot; // -1 = Boss, 0..5 = Player slot
}

internal struct NetDamageEvent
{
    public int AttackerSlot;
    public bool TargetIsBoss;
    public int TargetSlot;
    public int Damage;
}

/// <summary>
/// Lightweight non-blocking UDP Listen-Server / Client networking engine for up to 6 players
/// (Coop Boss Campaign & Open-Map PvP). Zero external dependencies; runs safely on the main game thread.
/// </summary>
internal sealed class NetworkSession : IDisposable
{
    public const int DefaultPort = 27015;
    public const int MaxPlayers = 6;
    private const float PeerTimeoutSeconds = 8.0f;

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
    private string pendingName = "PILOTO";
    private int pendingDesign;

    public OnlineRole Role { get; private set; } = OnlineRole.Offline;
    public OnlineGameType GameType { get; private set; } = OnlineGameType.CoopBosses;
    public int LocalSlot { get; private set; }
    public bool Connected { get; private set; }
    public string StatusMessage { get; private set; } = "DESCONECTADO";
    public int ConnectedPlayerCount => Role == OnlineRole.Offline ? 1 : (Role == OnlineRole.Host ? 1 + peersBySlot.Count : (Connected ? Math.Max(2, 1 + peersBySlot.Count) : 1));

    // Events drained each frame by FullFlightGame.Multiplayer.cs
    public event Action<int, OnlineGameType, int>? OnClientAccepted;
    public event Action<RemotePlayerSnapshot>? OnPlayerStateReceived;
    public event Action<int>? OnPlayerDisconnected;
    public event Action<NetShotEvent>? OnShotReceived;
    public event Action<NetMissileEvent>? OnMissileReceived;
    public event Action<int, Vector3, Vector3>? OnFlaresReceived;
    public event Action<NetDamageEvent>? OnDamageReceived;
    public event Action<BossSyncSnapshot>? OnBossSyncReceived;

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

    public bool StartHost(OnlineGameType type, int port = DefaultPort)
    {
        Stop();
        try
        {
            udp = new UdpClient(port);
            udp.Client.Blocking = false;
            Role = OnlineRole.Host;
            GameType = type;
            LocalSlot = 0;
            Connected = true;
            localClock = 0f;
            StatusMessage = $"SALA ACTIVA EN PUERTO {port}";
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"ERROR AL CREAR SALA: {ex.Message}";
            Stop();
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
            if (ip is null)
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
            StatusMessage = $"ERROR AL CONECTAR: {ex.Message}";
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        if (udp is not null && Role != OnlineRole.Offline)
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
        LocalSlot = 0;
    }

    public void Poll(float delta)
    {
        if (udp is null || Role == OnlineRole.Offline)
            return;

        localClock += delta;

        // Client retries JoinRequest every 0.6s until accepted
        if (Role == OnlineRole.Client && !Connected)
        {
            joinRetryTimer += delta;
            if (joinRetryTimer >= 0.6f)
            {
                joinRetryTimer = 0f;
                SendJoinRequest();
            }
        }

        // Drain all pending UDP datagrams without blocking
        int safety = 0;
        while (udp.Available > 0 && safety++ < 128)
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
        }

        // Expire timed-out peers on Host
        if (Role == OnlineRole.Host && peersBySlot.Count > 0)
        {
            var expired = new List<int>();
            foreach (PeerInfo peer in peersBySlot.Values)
            {
                if (localClock - peer.LastHeardTime > PeerTimeoutSeconds)
                    expired.Add(peer.Slot);
            }
            foreach (int slot in expired)
                RemovePeer(slot);
        }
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

        if (Role == OnlineRole.Host && peersByAddr.TryGetValue(addrKey, out PeerInfo? known))
            known.LastHeardTime = localClock;

        switch (type)
        {
            case PacketType.JoinRequest when Role == OnlineRole.Host:
            {
                int design = r.ReadByte();
                string name = r.ReadString();
                if (!peersByAddr.TryGetValue(addrKey, out PeerInfo? peer))
                {
                    int freeSlot = -1;
                    for (int s = 1; s < MaxPlayers; s++)
                    {
                        if (!peersBySlot.ContainsKey(s)) { freeSlot = s; break; }
                    }
                    if (freeSlot < 0) return; // Room full (6/6)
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
                });
                SafeSend(accept, sender);
                StatusMessage = $"SALA ACTIVA  ({ConnectedPlayerCount}/{MaxPlayers} PILOTOS)";
                break;
            }
            case PacketType.JoinAccept when Role == OnlineRole.Client:
            {
                int assigned = r.ReadByte();
                OnlineGameType gt = (OnlineGameType)r.ReadByte();
                int missionIdx = r.ReadByte();
                bool firstConnect = !Connected;
                LocalSlot = assigned;
                GameType = gt;
                Connected = true;
                StatusMessage = $"CONECTADO COMO PILOTO {LocalSlot + 1:00}";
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
                if (snap.Slot == LocalSlot) return;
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
                if (ev.OwnerSlot == LocalSlot) return;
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
                if (ev.OwnerSlot == LocalSlot) return;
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
                if (slot == LocalSlot) return;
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
                else
                    OnPlayerDisconnected?.Invoke(slot);
                break;
            }
        }
    }

    private void RemovePeer(int slot)
    {
        if (!peersBySlot.Remove(slot, out PeerInfo? peer))
            return;
        peersByAddr.Remove(peer.EndPoint.ToString());
        OnPlayerDisconnected?.Invoke(slot);
        byte[] pkt = BuildPacket(PacketType.Disconnect, w => w.Write((byte)slot));
        BroadcastToPeers(pkt, exceptSlot: slot);
        StatusMessage = $"SALA ACTIVA  ({ConnectedPlayerCount}/{MaxPlayers} PILOTOS)";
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
