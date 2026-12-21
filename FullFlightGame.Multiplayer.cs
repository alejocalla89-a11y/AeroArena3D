using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private sealed class RemotePilot
    {
        public int Slot;
        public int DesignIndex;
        public string Name = "PILOTO";
        public Vector3 Position;
        public Vector3 TargetPosition;
        public Vector3 Velocity;
        public float Yaw;
        public float TargetYaw;
        public float Pitch;
        public float TargetPitch;
        public float Roll;
        public float TargetRoll;
        public int Hull = 100;
        public bool Alive;
        public bool TurboActive;
        public int Kills;
        public int Score;
        public Aircraft Proxy = null!;
    }

    private readonly NetworkSession netSession = new();
    private readonly Dictionary<int, RemotePilot> remotePilots = new();
    private readonly List<Aircraft> onlineBackfillBots = new();
    private float netStateSendTimer;
    private float netBossSyncTimer;
    private string onlineIpInput = "127.0.0.1";
    private string onlineLocalIpDisplay = "";
    private int onlineMenuSelection;
    private bool onlineEditingIp;
    private bool onlineReconnecting;

    private bool IsOnline => netSession.Role != OnlineRole.Offline;
    private bool IsOnlineHost => netSession.Role == OnlineRole.Host;
    private bool IsOnlineClient => netSession.Role == OnlineRole.Client;
    private bool IsOnlinePvp => IsOnline && netSession.GameType == OnlineGameType.PvpOpenMap;
    private bool IsRemoteProxy(Aircraft ship)
    {
        foreach (RemotePilot rp in remotePilots.Values)
            if (rp.Proxy == ship) return true;
        return false;
    }

    private int PilotDisplayNumber => netSession.LocalSlot + (netSession.IsDedicatedServer ? 0 : 1);
    private bool IsOnlineCoop => IsOnline && netSession.GameType == OnlineGameType.CoopBosses;

    private void InitializeMultiplayer()
    {
        onlineLocalIpDisplay = NetworkSession.GetLocalIPv4Summary();
        netSession.OnClientAccepted += HandleClientAccepted;
        netSession.OnPlayerStateReceived += HandleRemotePlayerState;
        netSession.OnPlayerDisconnected += HandleRemotePlayerDisconnected;
        netSession.OnShotReceived += HandleRemoteShot;
        netSession.OnMissileReceived += HandleRemoteMissile;
        netSession.OnFlaresReceived += HandleRemoteFlares;
        netSession.OnDamageReceived += HandleRemoteDamage;
        netSession.OnBossSyncReceived += HandleRemoteBossSync;
        netSession.OnRoomStateReceived += HandleRoomState;
        netSession.OnHostDisconnected += HandleHostDisconnected;
    }

    private void StartOnlineHost(OnlineGameType gameType)
    {
        DisconnectOnline();
        if (!netSession.StartHost(gameType))
            return;

        currentGameMode = gameType == OnlineGameType.CoopBosses
            ? GameMode.Campaign
            : GameMode.SoloArena;
        menuScreen = MenuScreen.Playing;
        flightPointerMode = false;
        IsMouseVisible = false;
        CenterMouse();
        Restart();

        if (gameType == OnlineGameType.PvpOpenMap)
        {
            // Start with a clean open map and fill empty slots up to the configured room minimum.
            aircraft.RemoveAll(a => !a.IsPlayer);
            onlineBackfillBots.Clear();
            roundTimeRemaining = 600f; // 10-minute open PvP match
            SyncOnlineBackfillBots();
        }
        SpawnPlayerAtCarrierSlot(0);
        if (gameType == OnlineGameType.PvpOpenMap) PrepareQualityNetworkScenario();
    }

    private void StartOnlineJoin(string hostIp)
    {
        DisconnectOnline();
        string pilotName = $"PILOTO";
        netSession.StartClient(hostIp, netSession.Configuration.Port, pilotName, aircraftDesignSelection);
    }

    private void DisconnectOnline()
    {
        ClearNetworkActors();
        onlineReconnecting = false;
        netSession.Stop();
    }

    private void ClearNetworkActors()
    {
        foreach (RemotePilot rp in remotePilots.Values)
            aircraft.Remove(rp.Proxy);
        remotePilots.Clear();
        foreach (Aircraft bot in onlineBackfillBots)
            aircraft.Remove(bot);
        onlineBackfillBots.Clear();
        shots.Clear();
        missiles.Clear();
        flares.Clear();
        lockedTarget = null;
        netStateSendTimer = 0f;
        netBossSyncTimer = 0f;
    }

    private void SyncOnlineBackfillBots()
    {
        if (!IsOnlineHost || !IsOnlinePvp)
            return;

        // Clean out any references no longer in aircraft list
        onlineBackfillBots.RemoveAll(b => !aircraft.Contains(b));

        int humanCount = netSession.ConnectedPlayerCount;
        int neededBots = Math.Max(0, netSession.MinimumParticipants - humanCount);

        // Automatically activate bots when human count falls below the room minimum.
        while (onlineBackfillBots.Count < neededBots)
        {
            int idx = onlineBackfillBots.Count;
            EnemyRole role = (idx % 3) switch
            {
                0 => EnemyRole.Interceptor,
                1 => EnemyRole.Raider,
                _ => EnemyRole.Gunship
            };
            EnemyProfile profile = GetEnemyProfile(role);
            int carrierSlot = (humanCount + idx) % CityBattlefield.CarrierCount;
            CityBattlefield.CarrierSpawn spawn = CityBattlefield.GetCarrierSpawn(carrierSlot);
            var bot = new Aircraft(false, profile.Color)
            {
                Role = role,
                MaxHull = profile.Hull,
                Hull = profile.Hull,
                Position = spawn.Position + Vector3.Up * (10f + idx * 4f),
                Yaw = spawn.Yaw,
                Airspeed = profile.Speed,
                Velocity = Forward(spawn.Yaw, 0f) * profile.Speed,
                Alive = true,
                InvulnerableRemaining = 1.5f,
                FireCooldown = 1.8f,
                MissileCooldown = 8.0f
            };
            onlineBackfillBots.Add(bot);
            aircraft.Add(bot);
        }

        // Automatically replace excess bots when new human players join the room
        while (onlineBackfillBots.Count > neededBots)
        {
            Aircraft excess = onlineBackfillBots[^1];
            onlineBackfillBots.RemoveAt(onlineBackfillBots.Count - 1);
            aircraft.Remove(excess);
            shots.RemoveAll(s => s.Owner == excess);
            missiles.RemoveAll(m => m.Owner == excess || m.Target == excess);
        }
    }

    private void HandleRoomState(BotSnapshot[] bots)
    {
        if (!IsOnlineClient || !IsOnlinePvp) return;
        while (onlineBackfillBots.Count > bots.Length)
        {
            Aircraft removed = onlineBackfillBots[^1];
            onlineBackfillBots.RemoveAt(onlineBackfillBots.Count - 1);
            aircraft.Remove(removed);
            if (lockedTarget == removed) lockedTarget = null;
            shots.RemoveAll(s => s.Owner == removed);
            missiles.RemoveAll(m => m.Owner == removed || m.Target == removed);
        }
        for (int i = 0; i < bots.Length; i++)
        {
            BotSnapshot snapshot = bots[i];
            EnemyRole role = Enum.IsDefined(typeof(EnemyRole), snapshot.Role)
                ? (EnemyRole)snapshot.Role : EnemyRole.Interceptor;
            if (i == onlineBackfillBots.Count)
            {
                var bot = new Aircraft(false, GetEnemyProfile(role).Color);
                onlineBackfillBots.Add(bot);
                aircraft.Add(bot);
            }
            Aircraft proxy = onlineBackfillBots[i];
            proxy.Role = role;
            proxy.Position = snapshot.Position;
            proxy.Velocity = snapshot.Velocity;
            proxy.Yaw = snapshot.Yaw;
            proxy.Pitch = snapshot.Pitch;
            proxy.Roll = snapshot.Roll;
            proxy.Hull = snapshot.Hull;
            proxy.MaxHull = Math.Max(1, snapshot.MaxHull);
            proxy.Alive = snapshot.Alive;
        }
    }

    private void HandleHostDisconnected()
    {
        ClearNetworkActors();
        onlineReconnecting = true;
        onlineEditingIp = false;
        onlineMenuSelection = 3;
        menuScreen = MenuScreen.OnlineLobby;
        IsMouseVisible = true;
    }

    private int NetworkSlot(Aircraft ship)
    {
        if (ship.IsPlayer) return netSession.LocalSlot;
        int bot = onlineBackfillBots.IndexOf(ship);
        if (bot >= 0) return NetworkSession.BotSlotBase + bot;
        foreach (RemotePilot remote in remotePilots.Values)
            if (remote.Proxy == ship) return remote.Slot;
        return -1;
    }

    private Aircraft? NetworkAircraft(int slot)
    {
        if (slot == netSession.LocalSlot) return player;
        int bot = slot - NetworkSession.BotSlotBase;
        if (bot >= 0 && bot < onlineBackfillBots.Count) return onlineBackfillBots[bot];
        return remotePilots.TryGetValue(slot, out RemotePilot? pilot) ? pilot.Proxy : null;
    }

    private void SpawnPlayerAtCarrierSlot(int slot)
    {
        CityBattlefield.CarrierSpawn spawn = CityBattlefield.GetCarrierSpawn(slot % CityBattlefield.CarrierCount);
        player.Position = spawn.Position;
        player.Yaw = spawn.Yaw;
        player.Pitch = 0f;
        player.TargetPitch = 0f;
        player.Roll = 0f;
        mouseBankTarget = 0f;
        player.Airspeed = PlayerCruiseSpeed;
        player.Velocity = Forward(player.Yaw, 0f) * player.Airspeed;
        player.Hull = MaxHull;
        player.Alive = true;
        player.InvulnerableRemaining = 2.0f;
    }

    private void HandleClientAccepted(int assignedSlot, OnlineGameType gameType, int missionIdx)
    {
        onlineReconnecting = false;
        ClearNetworkActors();
        currentGameMode = gameType == OnlineGameType.CoopBosses
            ? GameMode.Campaign
            : GameMode.SoloArena;
        menuScreen = MenuScreen.Playing;
        flightPointerMode = false;
        IsMouseVisible = false;
        CenterMouse();

        if (gameType == OnlineGameType.CoopBosses)
        {
            StartCampaignMission(missionIdx, resetScore: true);
            // Clients skip briefing cinematic and jump straight into live Coop flight!
            campaignPhase = CampaignPhase.VanguardCombat;
            aircraft.RemoveAll(a => !a.IsPlayer);
        }
        else
        {
            Restart();
            aircraft.RemoveAll(a => !a.IsPlayer);
            roundTimeRemaining = 600f;
        }

        SpawnPlayerAtCarrierSlot(assignedSlot);
        audio?.PlayLevelUp();
    }

    private void HandleRemotePlayerState(RemotePlayerSnapshot snap)
    {
        if (!remotePilots.TryGetValue(snap.Slot, out RemotePilot? rp))
        {
            var proxy = new Aircraft(false, IsOnlinePvp ? Rgb(255, 86, 68) : Rgb(86, 232, 255))
            {
                Role = EnemyRole.Interceptor,
                MaxHull = MaxHull,
                Hull = snap.Hull,
                Position = snap.Position,
                Velocity = snap.Velocity,
                Yaw = snap.Yaw,
                Pitch = snap.Pitch,
                Roll = snap.Roll,
                Alive = snap.Alive
            };
            rp = new RemotePilot
            {
                Slot = snap.Slot,
                DesignIndex = Math.Clamp(snap.DesignIndex, 0, AircraftDesigns.Length - 1),
                Name = string.IsNullOrWhiteSpace(snap.Name) ? $"PILOTO {snap.Slot + 1:00}" : snap.Name,
                Position = snap.Position,
                TargetPosition = snap.Position,
                Velocity = snap.Velocity,
                Yaw = snap.Yaw,
                TargetYaw = snap.Yaw,
                Pitch = snap.Pitch,
                TargetPitch = snap.Pitch,
                Roll = snap.Roll,
                TargetRoll = snap.Roll,
                Hull = snap.Hull,
                Alive = snap.Alive,
                TurboActive = snap.TurboActive,
                Kills = snap.Kills,
                Score = snap.Score,
                Proxy = proxy
            };
            remotePilots[snap.Slot] = rp;
            // In PvP mode, add Proxy to aircraft list so guns, missiles & TAB lock can target rival players!
            if (IsOnlinePvp)
            {
                aircraft.Add(proxy);
                SyncOnlineBackfillBots();
            }
        }
        else
        {
            bool wasAlive = rp.Alive;
            rp.DesignIndex = Math.Clamp(snap.DesignIndex, 0, AircraftDesigns.Length - 1);
            rp.TargetPosition = snap.Position;
            rp.Velocity = snap.Velocity;
            rp.TargetYaw = snap.Yaw;
            rp.TargetPitch = snap.Pitch;
            rp.TargetRoll = snap.Roll;
            rp.Hull = snap.Hull;
            rp.Alive = snap.Alive;
            rp.TurboActive = snap.TurboActive;
            rp.Kills = snap.Kills;
            rp.Score = snap.Score;
            if (!string.IsNullOrWhiteSpace(snap.Name))
                rp.Name = snap.Name;

            if (wasAlive && !rp.Alive)
            {
                CreateMissileImpact(rp.Position, Vector3.Up, elapsed * 13f);
                audio?.PlayExplosion(rp.Position);
            }
        }
    }

    private void HandleRemotePlayerDisconnected(int slot)
    {
        if (remotePilots.Remove(slot, out RemotePilot? rp))
        {
            aircraft.Remove(rp.Proxy);
            shots.RemoveAll(s => s.Owner == rp.Proxy);
            missiles.RemoveAll(m => m.Owner == rp.Proxy || m.Target == rp.Proxy);
            if (lockedTarget == rp.Proxy) lockedTarget = null;
            SyncOnlineBackfillBots();
        }
    }

    private void HandleRemoteShot(NetShotEvent ev)
    {
        Aircraft? owner = NetworkAircraft(ev.OwnerSlot);
        if (owner is null || owner.IsPlayer)
            return;
        shots.Add(new FlightShot(owner, ev.Position, ev.Direction, ev.Speed, ev.Range, ev.Color, IsOnlinePvp ? ev.Damage : 0) { IsNetworkReplica = true });
        if (ev.OwnerSlot >= NetworkSession.BotSlotBase) qualityBotShots++;
        audio?.PlayEnemyShot(ev.Position);
    }

    private void HandleRemoteMissile(NetMissileEvent ev)
    {
        Aircraft? owner = NetworkAircraft(ev.OwnerSlot);
        if (owner is null || owner.IsPlayer)
            return;

        Aircraft? target = null;
        if (ev.TargetSlot == -1 && activeBoss is { Alive: true })
            target = activeBoss;
        else if (IsOnlinePvp)
            target = NetworkAircraft(ev.TargetSlot);

        if (target is not null)
        {
            missiles.Add(new GuidedMissile(owner, ev.Position, ev.Direction, target) { IsNetworkReplica = true });
            audio?.PlayMissileLaunch(ev.Position);
        }
    }

    private void HandleRemoteFlares(int slot, Vector3 pos, Vector3 vel)
    {
        if (!remotePilots.ContainsKey(slot))
            return;
        for (int i = 0; i < 4; i++)
        {
            Vector3 spread = new((i - 1.5f) * 14f, -6f, (i % 2 == 0 ? 1 : -1) * 10f);
            var launched = new Flare(pos, vel * 0.4f + spread);
            launched.Trail[0] = pos;
            launched.TrailCount = 1;
            flares.Add(launched);
        }
        audio?.PlayFlare(pos);
    }

    private void HandleRemoteDamage(NetDamageEvent ev)
    {
        if (IsOnlineHost && IsOnlinePvp && ev.TargetSlot >= NetworkSession.BotSlotBase
            && NetworkAircraft(ev.TargetSlot) is { Alive: true } bot && bot.InvulnerableRemaining <= 0)
        {
            bot.Hull -= Math.Max(0, ev.Damage);
            if (bot.Hull <= 0) CrashAircraft(bot, NetworkAircraft(ev.AttackerSlot));
            return;
        }
        // 1. Coop Boss Damage sent by a Client -> Host applies directly to Boss!
        if (ev.TargetIsBoss && IsOnlineHost && activeBoss is { Alive: true })
        {
            activeBoss.Hull = Math.Max(0, activeBoss.Hull - ev.Damage);
            if (activeBoss.Hull <= 0)
                CrashAircraft(activeBoss, player);
            return;
        }

        // 2. PvP Damage targeting the Local Player!
        if (!ev.TargetIsBoss && IsOnlinePvp && ev.TargetSlot == netSession.LocalSlot && player.Alive && player.InvulnerableRemaining <= 0f)
        {
            damageFlashRemaining = 0.42f;
            TriggerCameraShake(0.55f, 0.28f);
            audio?.PlayPlayerHit();
            player.Hull -= ev.Damage;
            if (player.Hull <= 0)
                CrashAircraft(player, null);
        }
    }

    private void HandleRemoteBossSync(BossSyncSnapshot sync)
    {
        if (!IsOnlineClient || !IsOnlineCoop)
            return;

        // Seamlessly switch dimension (Valley -> Frozen Peaks -> Deep Space) when Host advances mission!
        if (sync.MissionIndex != campaignMissionIndex)
        {
            campaignMissionIndex = Math.Clamp(sync.MissionIndex, 0, CampaignMissions.Length - 1);
            if (IsSnowMap) EnsureSnowWorldAssets();
            if (IsSpaceMap) ResetSpaceMeteoriteField();
            SpawnPlayerAtCarrierSlot(netSession.LocalSlot);
        }

        campaignVanguardKills = sync.VanguardKills;
        CampaignPhase hostPhase = (CampaignPhase)Math.Clamp(sync.CampaignPhaseInt, 0, (int)CampaignPhase.CampaignVictory);
        if (hostPhase == CampaignPhase.BossCombat || hostPhase == CampaignPhase.BossIntroCinematic)
            campaignPhase = CampaignPhase.BossCombat;
        else if (hostPhase == CampaignPhase.VanguardCombat)
            campaignPhase = CampaignPhase.VanguardCombat;

        if (sync.BossAlive)
        {
            if (activeBoss is null)
            {
                CampaignMission m = CurrentMission;
                activeBoss = new Aircraft(false, m.BossColor)
                {
                    Role = EnemyRole.Gunship,
                    IsBoss = true,
                    MaxHull = sync.BossMaxHull,
                    Hull = sync.BossHull,
                    Position = sync.BossPos,
                    Yaw = sync.BossYaw,
                    Pitch = sync.BossPitch,
                    Roll = sync.BossRoll,
                    Alive = true
                };
                aircraft.Add(activeBoss);
            }
            activeBoss.Alive = true;
            activeBoss.Position = Vector3.Lerp(activeBoss.Position, sync.BossPos, 0.35f);
            activeBoss.Yaw = sync.BossYaw;
            activeBoss.Pitch = sync.BossPitch;
            activeBoss.Roll = sync.BossRoll;
            activeBoss.MaxHull = Math.Max(1, sync.BossMaxHull);
            activeBoss.Hull = sync.BossHull;
            bossCombatPhase = Math.Clamp(sync.BossCombatPhase, 1, 3);
            bossSpecialCharge = sync.BossSpecialCharge;
            bossSpecialSlot = sync.BossSpecialSlot;
            bossActiveSpecialTimer = sync.BossActiveSpecialTimer;
        }
        else if (activeBoss is not null)
        {
            CreateMissileImpact(activeBoss.Position, Vector3.Up, elapsed * 19f);
            audio?.PlayExplosion(activeBoss.Position);
            activeBoss.Alive = false;
            aircraft.Remove(activeBoss);
            activeBoss = null;
        }
    }

    private void UpdateMultiplayer(float delta)
    {
        netSession.Poll(delta);
        if (!IsOnline || (IsOnlineClient && !netSession.Connected))
            return;

        // Smoothly interpolate all remote players
        float lerpT = 1f - MathF.Exp(-14f * delta);
        foreach (RemotePilot rp in remotePilots.Values)
        {
            rp.Position = Vector3.Lerp(rp.Position, rp.TargetPosition, lerpT);
            rp.Yaw = MathHelper.WrapAngle(rp.Yaw + MathHelper.WrapAngle(rp.TargetYaw - rp.Yaw) * lerpT);
            rp.Pitch = MathHelper.Lerp(rp.Pitch, rp.TargetPitch, lerpT);
            rp.Roll = MathHelper.Lerp(rp.Roll, rp.TargetRoll, lerpT);

            rp.Proxy.Position = rp.Position;
            rp.Proxy.Velocity = rp.Velocity;
            rp.Proxy.Yaw = rp.Yaw;
            rp.Proxy.Pitch = rp.Pitch;
            rp.Proxy.Roll = rp.Roll;
            rp.Proxy.Hull = rp.Hull;
            rp.Proxy.Alive = rp.Alive;
        }

        if (IsOnlineHost && IsOnlinePvp)
            SyncOnlineBackfillBots();

        // Broadcast local player state at the configured network tick rate
        netStateSendTimer += delta;
        if (netStateSendTimer >= 1f / netSession.Configuration.TickRate)
        {
            netStateSendTimer = 0f;
            if (IsOnlineHost)
                netSession.SendRoomState(onlineBackfillBots.Select(bot => new BotSnapshot
                {
                    Role = (int)bot.Role, Position = bot.Position, Velocity = bot.Velocity,
                    Yaw = bot.Yaw, Pitch = bot.Pitch, Roll = bot.Roll, Hull = bot.Hull,
                    MaxHull = bot.MaxHull, Alive = bot.Alive
                }).ToArray());
            netSession.SendPlayerState(new RemotePlayerSnapshot
            {
                Slot = netSession.LocalSlot,
                DesignIndex = aircraftDesignSelection,
                Position = player.Position,
                Velocity = player.Velocity,
                Yaw = player.Yaw,
                Pitch = player.Pitch,
                Roll = player.Roll,
                Hull = player.Hull,
                Alive = player.Alive,
                TurboActive = turboActive,
                Kills = kills,
                Score = score,
                Name = $"PILOTO {PilotDisplayNumber:00}"
            });
        }

        // Host broadcasts live Boss & Coop Campaign state at 20 Hz
        if (IsOnlineHost && IsOnlineCoop)
        {
            netBossSyncTimer += delta;
            if (netBossSyncTimer >= 1f / 20f)
            {
                netBossSyncTimer = 0f;
                netSession.SendBossSync(new BossSyncSnapshot
                {
                    MissionIndex = campaignMissionIndex,
                    CampaignPhaseInt = (int)campaignPhase,
                    VanguardKills = campaignVanguardKills,
                    BossAlive = activeBoss is { Alive: true },
                    BossPos = activeBoss?.Position ?? Vector3.Zero,
                    BossYaw = activeBoss?.Yaw ?? 0f,
                    BossPitch = activeBoss?.Pitch ?? 0f,
                    BossRoll = activeBoss?.Roll ?? 0f,
                    BossHull = activeBoss?.Hull ?? 0,
                    BossMaxHull = activeBoss?.MaxHull ?? 1,
                    BossCombatPhase = bossCombatPhase,
                    BossSpecialCharge = bossSpecialCharge,
                    BossSpecialSlot = bossSpecialSlot,
                    BossActiveSpecialTimer = bossActiveSpecialTimer
                });
            }
        }
    }

    private void NotifyNetworkShot(Aircraft owner, Vector3 pos, Vector3 dir, float speed, float range, int damage, Color color)
    {
        if (!IsOnline) return;
        int ownerSlot = NetworkSlot(owner);
        if (ownerSlot < 0 || (!owner.IsPlayer && !IsOnlineHost)) return;
        netSession.SendFireShot(new NetShotEvent
        {
            OwnerSlot = ownerSlot,
            Position = pos,
            Direction = dir,
            Speed = speed,
            Range = range,
            Damage = damage,
            Color = color
        });
    }

    private void NotifyNetworkMissile(Aircraft owner, Vector3 pos, Vector3 dir, Aircraft? target)
    {
        if (!IsOnline) return;
        int ownerSlot = NetworkSlot(owner);
        if (ownerSlot < 0 || (!owner.IsPlayer && !IsOnlineHost)) return;
        int targetSlot = target is not null && !target.IsBoss ? NetworkSlot(target) : -1;
        netSession.SendFireMissile(new NetMissileEvent
        {
            OwnerSlot = ownerSlot,
            Position = pos,
            Direction = dir,
            TargetSlot = targetSlot
        });
    }

    private void NotifyNetworkDamage(Aircraft target, int damage)
    {
        if (!IsOnline) return;
        if (target.IsBoss && IsOnlineClient)
        {
            netSession.SendDamage(new NetDamageEvent
            {
                AttackerSlot = netSession.LocalSlot,
                TargetIsBoss = true,
                TargetSlot = 0,
                Damage = damage
            });
            return;
        }
        if (IsOnlinePvp)
        {
            int slot = NetworkSlot(target);
            if (slot >= 0 && slot != netSession.LocalSlot && (slot < NetworkSession.BotSlotBase || IsOnlineClient))
            {
                netSession.SendDamage(new NetDamageEvent
                {
                    AttackerSlot = netSession.LocalSlot, TargetIsBoss = false,
                    TargetSlot = slot, Damage = damage
                });
            }
        }
    }

    private ShipMesh GetMeshForDesign(int designIndex)
    {
        int idx = Math.Clamp(designIndex, 0, AircraftDesigns.Length - 1);
        if (playerModelCache[idx] is null)
        {
            AircraftDesign d = AircraftDesigns[idx];
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", d.ModelFile);
            if (File.Exists(path))
                playerModelCache[idx] = ShipMesh.LoadGlb(path, d.Armor, d.DarkArmor, d.Accent, d.Canopy);
        }
        return playerModelCache[idx] ?? playerModel;
    }

    private void DrawRemotePlayers()
    {
        if (!IsOnline || remotePilots.Count == 0)
            return;

        ConfigureAircraftEffect();
        RasterizerState prevRast = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;

        foreach (RemotePilot rp in remotePilots.Values)
        {
            if (!rp.Alive)
                continue;
            if (cameraFrustum.Contains(new BoundingSphere(rp.Position, 18f)) == ContainmentType.Disjoint)
                continue;

            Matrix world = Matrix.CreateFromYawPitchRoll(-rp.Yaw, rp.Pitch, rp.Roll)
                * Matrix.CreateTranslation(rp.Position);
            aircraftEffect.Parameters["World"].SetValue(world);
            aircraftEffect.Parameters["WorldInverseTranspose"].SetValue(Matrix.Transpose(Matrix.Invert(world)));
            ShipMesh mesh = GetMeshForDesign(rp.DesignIndex);
            foreach (EffectPass pass in aircraftEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                mesh.Draw(GraphicsDevice);
            }
        }

        GraphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
        GraphicsDevice.RasterizerState = prevRast;
    }

    private void DrawOnlineHudMarkers()
    {
        if (!IsOnline)
            return;

        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;

        // Top-center compact Online Status Badge (shows live Human + Autonomous Backfill Bot counts!)
        string modeTag = IsOnlineCoop ? "ONLINE COOP" : "ONLINE PVP";
        string roleTag = IsOnlineHost ? "HOST" : $"PILOTO {PilotDisplayNumber:00}";
        if (netSession.IsDedicatedServer) roleTag += " / SERVIDOR";
        int humans = netSession.ConnectedPlayerCount;
        int bots = IsOnlinePvp ? onlineBackfillBots.Count : 0;
        string badge = bots > 0
            ? $"{modeTag}  //  {roleTag}  |  HUMANOS {humans}  BOTS {bots}"
            : $"{modeTag}  //  {roleTag}  ({humans}/{netSession.MaximumParticipants})";
        int bw = badge.Length * 6 + 24;
        int bx = width / 2 - bw / 2;
        int by = 74;
        DrawPanel(new Rectangle(bx, by, bw, 22), FadeColor(8, 22, 34, 0.84f));
        DrawText(badge, bx + 12, by + 7, IsOnlineCoop ? Rgb(98, 238, 255) : Rgb(255, 138, 92));

        // 3D-projected Callsigns & Health Bars over every connected friend / rival!
        foreach (RemotePilot rp in remotePilots.Values)
        {
            if (!rp.Alive) continue;
            Vector3 projected = GraphicsDevice.Viewport.Project(
                rp.Position + Vector3.Up * 9f, projection, view, Matrix.Identity);
            if (projected.Z < 0f || projected.Z > 1f) continue;

            int px = (int)projected.X;
            int py = (int)projected.Y;
            if (px < 10 || px > width - 10 || py < 10 || py > height - 10) continue;

            Color tagColor = IsOnlineCoop ? Rgb(92, 240, 255) : Rgb(255, 98, 76);
            string label = $"{rp.Name}  {rp.Hull:000}";
            int lw = label.Length * 6;
            DrawText(label, px - lw / 2, py - 14, tagColor);
            spriteBatch.Draw(pixel, new Rectangle(px - 22, py - 4, 44, 4), FadeColor(12, 20, 28, 0.85f));
            spriteBatch.Draw(pixel, new Rectangle(px - 22, py - 4,
                (int)(44 * MathHelper.Clamp(rp.Hull / (float)MaxHull, 0f, 1f)), 4), tagColor);
        }
    }
}
