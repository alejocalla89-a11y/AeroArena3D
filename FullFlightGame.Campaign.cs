using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private enum GameMode
    {
        Campaign,
        SoloArena
    }

    private enum CampaignPhase
    {
        BriefingCinematic,
        VanguardCombat,
        BossIntroCinematic,
        BossCombat,
        BossDeathCinematic,
        MissionClearCinematic,
        CampaignVictory
    }

    private readonly record struct CampaignMission(
        int Number,
        string Title,
        string Subtitle,
        int VanguardKillsRequired,
        int MaxActiveVanguard,
        string BossName,
        string BossTitle,
        string BossEntranceTag,
        string BossSpecialName,
        int BossHull,
        float BossScale,
        float BossSpeed,
        int BossDroneCount,
        int BossCannonBurst,
        int BossMissileSalvo,
        Color BossColor,
        Color BossAccent);

    private static readonly CampaignMission[] CampaignMissions =
    {
        new(
            Number: 1,
            Title: "VALLE ANTIGUO",
            Subtitle: "DERROTA A LOS ESCUADRONES RIVALES PARA HACER SALIR AL JEFE",
            VanguardKillsRequired: 5,
            MaxActiveVanguard: 5,
            BossName: "IRON VALKYRIE",
            BossTitle: "INTERCEPTOR DE SALTO HIPERESPACIAL",
            BossEntranceTag: "FIRMA DE SALTO HIPERESPACIAL DETECTADA",
            BossSpecialName: "ASALTO DE SALTO ESTELAR",
            BossHull: 2800,
            BossScale: 5.5f,
            BossSpeed: 72f,
            BossDroneCount: 6,
            BossCannonBurst: 3,
            BossMissileSalvo: 1,
            BossColor: new Color(255, 118, 48),
            BossAccent: new Color(255, 206, 94)),
        new(
            Number: 2,
            Title: "CUMBRES HELADAS",
            Subtitle: "ATRAVIESA LA VENTISCA ARTICA Y DESTRUYE AL ACORAZADO",
            VanguardKillsRequired: 7,
            MaxActiveVanguard: 6,
            BossName: "GOLIATH DREADNOUGHT",
            BossTitle: "NAVE INSIGNIA ACORAZADA COLOSAL",
            BossEntranceTag: "ARMADA HOSTIL ENTRANDO AL ESPACIO AEREO",
            BossSpecialName: "TORMENTA DE MISILES",
            BossHull: 4800,
            BossScale: 7.4f,
            BossSpeed: 52f,
            BossDroneCount: 8,
            BossCannonBurst: 4,
            BossMissileSalvo: 2,
            BossColor: new Color(235, 62, 68),
            BossAccent: new Color(255, 168, 72)),
        new(
            Number: 3,
            Title: "SINGULARIDAD ESPACIAL",
            Subtitle: "SOBREVIVE AL CAMPO DE METEORITOS Y DESTRUYE A HYPERION APEX",
            VanguardKillsRequired: 8,
            MaxActiveVanguard: 7,
            BossName: "HYPERION APEX",
            BossTitle: "NAVE NODRIZA DE SINGULARIDAD ORBITAL",
            BossEntranceTag: "RAYO DE DESCENSO ORBITAL FIJADO",
            BossSpecialName: "NOVA DE PLASMA SINGULAR",
            BossHull: 7200,
            BossScale: 9.2f,
            BossSpeed: 56f,
            BossDroneCount: 10,
            BossCannonBurst: 5,
            BossMissileSalvo: 2,
            BossColor: new Color(204, 78, 255),
            BossAccent: new Color(92, 240, 255))
    };

    private GameMode currentGameMode = GameMode.Campaign;
    private CampaignPhase campaignPhase = CampaignPhase.BriefingCinematic;
    private int campaignMissionIndex;
    private int campaignVanguardKills;
    private int campaignCarrierSpawnCursor;
    private float campaignCinematicTime;
    private Aircraft? activeBoss;
    private int bossCombatPhase = 1;
    private float bossPhaseBannerRemaining;
    private string bossPhaseBannerText = "";
    private float bossSpecialCooldown = 7.5f;
    private float bossSpecialCharge;
    private int bossSpecialSlot;
    private int bossSpecialCycle;
    private float bossActiveSpecialTimer;
    private float bossActiveSpecialDuration = 1.6f;
    private int bossActiveSpecialMission;
    private int bossActiveSpecialSlot;
    private Vector3 bossSpecialStartPos;
    private Vector3 bossSpecialEndPos;
    private readonly Vector3[] bossSpecialPillars = new Vector3[4];
    private readonly Vector3[] bossFlakMines = new Vector3[6];
    private readonly bool[] bossFlakMineDetonated = new bool[6];
    private float bossWorldDarken;
    private Color bossWorldTint = new(18, 28, 48);
    private float bossHazardTickCooldown;
    private bool bossShockwaveHitDone;
    private float bossDroneFireCooldown = 2.4f;
    private bool bossWarpBurstTriggered;
    private bool carrierJumpSoundTriggered;
    private Aircraft? dyingBoss;
    private int bossDeathBurstStage;
    private bool arrivedViaCarrierJump;
    private Vector3 bossEntranceTargetPos;
    private Vector3 bossEntranceStartPos;
    private readonly List<Aircraft> bossIntroEscorts = new();
    private readonly List<Aircraft> pendingBossReinforcements = new();
    private Vector3 campaignCinematicCamPos;
    private Vector3 campaignCinematicLookAt;

    private CampaignMission CurrentMission =>
        CampaignMissions[Math.Clamp(campaignMissionIndex, 0, CampaignMissions.Length - 1)];

    private bool IsCampaignCinematic =>
        currentGameMode == GameMode.Campaign
        && menuScreen == MenuScreen.Playing
        && campaignPhase is CampaignPhase.BriefingCinematic
            or CampaignPhase.BossIntroCinematic
            or CampaignPhase.BossDeathCinematic
            or CampaignPhase.MissionClearCinematic;

    private void FlushPendingBossReinforcements()
    {
        if (pendingBossReinforcements.Count == 0)
            return;
        for (int i = 0; i < pendingBossReinforcements.Count; i++)
            aircraft.Add(pendingBossReinforcements[i]);
        pendingBossReinforcements.Clear();
    }

    private void StartCampaignMission(int missionIndex, bool resetScore, bool fromCarrierJump = false)
    {
        campaignMissionIndex = Math.Clamp(missionIndex, 0, CampaignMissions.Length - 1);
        campaignVanguardKills = 0;
        campaignCarrierSpawnCursor = 0;
        activeBoss = null;
        dyingBoss = null;
        bossDeathBurstStage = 0;
        arrivedViaCarrierJump = fromCarrierJump;
        bossCombatPhase = 1;
        bossPhaseBannerRemaining = 0f;
        bossSpecialCooldown = 7.5f;
        bossSpecialCharge = 0f;
        bossActiveSpecialTimer = 0f;
        bossWorldDarken = 0f;
        bossHazardTickCooldown = 0f;
        bossShockwaveHitDone = false;
        if (IsSpaceMap) ResetSpaceMeteoriteField();
        bossDroneFireCooldown = 2.4f;
        bossWarpBurstTriggered = false;
        bossIntroEscorts.Clear();
        pendingBossReinforcements.Clear();
        campaignPhase = CampaignPhase.BriefingCinematic;
        campaignCinematicTime = 0f;

        aircraft.Clear();
        shots.Clear();
        missiles.Clear();
        flares.Clear();
        crashEffects.Clear();
        missileImpactEffects.Clear();
        bulletImpactEffects.Clear();
        lockedTarget = null;
        wingTrailCount = 0;
        muzzleFlashRemaining = 0f;
        hitMarkerRemaining = 0f;
        damageFlashRemaining = 0f;
        cameraShakeRemaining = 0f;
        turboFovBlend = 0f;

        CityBattlefield.CarrierSpawn spawn = CityBattlefield.GetCarrierSpawn(campaignMissionIndex % CityBattlefield.CarrierCount);
        player.Position = spawn.Position;
        player.Yaw = spawn.Yaw;
        player.Pitch = 0f;
        player.TargetPitch = 0f;
        mouseBankTarget = 0f;
        player.Roll = 0f;
        player.Airspeed = PlayerCruiseSpeed;
        player.Velocity = Forward(player.Yaw, 0f) * player.Airspeed;
        player.Alive = true;
        player.Hull = MaxHull;
        player.InvulnerableRemaining = 2.0f;
        player.RespawnRemaining = 0f;
        fireCooldown = 0f;
        ammunition = PlayerMagazineSize;
        reloadRemaining = 0f;
        turboRemaining = PlayerTurboDuration;
        turboActive = false;
        missileRecharge = 0f;
        flareRecharge = 0f;
        if (resetScore)
        {
            experience = 0;
            kills = 0;
            score = 0;
            roundWasBest = false;
        }
        roundTimeRemaining = RoundDuration;
        aircraft.Add(player);
        CreateCampaignVanguard(CurrentMission.MaxActiveVanguard);
        ResetMouseLook(resetOrientation: true);
        UpdateCampaignCinematicCamera(0f);
        audio?.PlayLevelUp();
    }

    private void LaunchEnemyFromRivalCarrier(Aircraft enemy)
    {
        int playerCarrierSlot = campaignMissionIndex % CityBattlefield.CarrierCount;
        int rivalOffset = 1 + (campaignCarrierSpawnCursor % (CityBattlefield.CarrierCount - 1));
        int slot = (playerCarrierSlot + rivalOffset) % CityBattlefield.CarrierCount;
        int staggerRank = campaignCarrierSpawnCursor / (CityBattlefield.CarrierCount - 1);
        campaignCarrierSpawnCursor++;

        CityBattlefield.CarrierSpawn carrier = CityBattlefield.GetCarrierSpawn(slot);
        Vector3 fwd = Forward(carrier.Yaw, 0f);
        Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.Up));
        float lat = (staggerRank % 2 == 0 ? -1f : 1f) * (staggerRank > 0 ? 12f : 0f);
        Vector3 launchPos = carrier.Position + fwd * (24f + staggerRank * 48f)
            + right * lat + Vector3.Up * (4f + staggerRank * 6f);

        EnemyProfile profile = GetEnemyProfile(enemy.Role);
        enemy.Position = launchPos;
        enemy.Yaw = carrier.Yaw;
        enemy.Pitch = 0.04f;
        enemy.TargetPitch = 0.04f;
        enemy.Roll = 0f;
        enemy.Airspeed = profile.Speed * 0.92f;
        enemy.Velocity = fwd * enemy.Airspeed;
        enemy.MaxHull = profile.Hull;
        enemy.Hull = profile.Hull;
        enemy.Alive = true;
        enemy.InvulnerableRemaining = 1.4f;
        enemy.FireCooldown = profile.FireCooldownMin
            + (float)random.NextDouble() * (profile.FireCooldownMax - profile.FireCooldownMin);
        enemy.MissileCooldown = profile.MissileCooldownMax > 0f
            ? profile.MissileCooldownMin
                + (float)random.NextDouble()
                    * (profile.MissileCooldownMax - profile.MissileCooldownMin)
            : float.PositiveInfinity;
    }

    private void CreateCampaignVanguard(int count)
    {
        EnemyRole[] pool = campaignMissionIndex switch
        {
            0 => new[] { EnemyRole.Raider, EnemyRole.Raider, EnemyRole.Interceptor, EnemyRole.Raider, EnemyRole.Interceptor },
            1 => new[] { EnemyRole.Interceptor, EnemyRole.Gunship, EnemyRole.Raider, EnemyRole.MissileBoat, EnemyRole.Interceptor, EnemyRole.Gunship },
            _ => new[] { EnemyRole.Interceptor, EnemyRole.Gunship, EnemyRole.MissileBoat, EnemyRole.Interceptor, EnemyRole.Gunship, EnemyRole.MissileBoat, EnemyRole.Interceptor }
        };
        for (int i = 0; i < count; i++)
        {
            EnemyRole role = pool[i % pool.Length];
            EnemyProfile profile = GetEnemyProfile(role);
            var enemy = new Aircraft(false, profile.Color)
            {
                Role = role,
                MaxHull = profile.Hull,
                Hull = profile.Hull
            };
            aircraft.Add(enemy);
            LaunchEnemyFromRivalCarrier(enemy);
        }
    }

    private void SpawnCampaignBoss()
    {
        CampaignMission mission = CurrentMission;
        Vector3 fwd = Forward(player.Yaw, 0f);
        Vector3 targetPos = new(
            MathHelper.Clamp(player.Position.X + fwd.X * 820f, -1500f, 1500f),
            MathHelper.Clamp(player.Position.Y + 145f, 490f, 740f),
            MathHelper.Clamp(player.Position.Z + fwd.Z * 820f, -1500f, 1500f));
        if (targetPos.X * targetPos.X + targetPos.Z * targetPos.Z < 680f * 680f)
            targetPos = new Vector3(0f, 600f, 880f);

        Vector3 toPlayer = Vector3.Normalize(player.Position - targetPos);
        float bossYaw = MathF.Atan2(toPlayer.X, -toPlayer.Z);
        Vector3 bossFwd = Forward(bossYaw, 0f);
        Vector3 bossRight = Vector3.Normalize(Vector3.Cross(bossFwd, Vector3.Up));

        bossEntranceTargetPos = targetPos;
        bossWarpBurstTriggered = false;
        bossCombatPhase = 1;
        bossPhaseBannerRemaining = 0f;
        bossSpecialCooldown = 7.0f;
        bossSpecialCharge = 0f;
        bossActiveSpecialTimer = 0f;
        bossDroneFireCooldown = 2.4f;
        bossIntroEscorts.Clear();

        if (mission.Number == 1)
            bossEntranceStartPos = targetPos - bossFwd * 1850f + Vector3.Up * 120f;
        else if (mission.Number == 2)
            bossEntranceStartPos = targetPos - bossFwd * 680f + Vector3.Up * 440f;
        else
            bossEntranceStartPos = targetPos + Vector3.Up * 680f;

        var boss = new Aircraft(false, mission.BossColor)
        {
            IsBoss = true,
            Role = EnemyRole.Gunship,
            MaxHull = mission.BossHull,
            Hull = mission.BossHull,
            Position = bossEntranceStartPos,
            Yaw = bossYaw,
            Pitch = 0f,
            Airspeed = mission.BossSpeed,
            Velocity = bossFwd * mission.BossSpeed,
            Alive = true,
            InvulnerableRemaining = 2.5f,
            FireCooldown = 1.6f,
            MissileCooldown = 6.5f
        };
        activeBoss = boss;
        pendingBossReinforcements.Add(boss);
        lockedTarget = boss;

        if (mission.Number >= 2)
        {
            int escortCount = mission.Number == 2 ? 4 : 3;
            for (int e = 0; e < escortCount; e++)
            {
                EnemyProfile ep = GetEnemyProfile(EnemyRole.Interceptor);
                var escort = new Aircraft(false, ep.Color)
                {
                    Role = EnemyRole.Interceptor,
                    MaxHull = ep.Hull,
                    Hull = ep.Hull,
                    Position = bossEntranceStartPos + bossRight * ((e - (escortCount - 1) * 0.5f) * 85f),
                    Yaw = bossYaw,
                    Pitch = 0f,
                    Airspeed = ep.Speed,
                    Velocity = bossFwd * ep.Speed,
                    Alive = true,
                    InvulnerableRemaining = 2.0f,
                    FireCooldown = 1.8f
                };
                pendingBossReinforcements.Add(escort);
                bossIntroEscorts.Add(escort);
            }
        }
        // Flush immediately when called from UpdateShots (outside UpdateEnemies)
        FlushPendingBossReinforcements();

        campaignPhase = CampaignPhase.BossIntroCinematic;
        campaignCinematicTime = 0f;
        audio?.PlayBossWarning();
        TriggerCameraShake(0.45f, 0.35f);
    }

    private void OnCampaignEnemyDestroyed(Aircraft victim)
    {
        if (currentGameMode != GameMode.Campaign)
            return;

        if (victim.IsBoss)
        {
            // Keep dyingBoss visible for its dramatic 3.8s death spiral & final supernova explosion!
            dyingBoss = victim;
            dyingBoss.Alive = true;
            dyingBoss.Hull = 0;
            activeBoss = null;
            bossIntroEscorts.Clear();
            bossWorldDarken = 0f;
            bossSpecialCharge = 0f;
            bossActiveSpecialTimer = 0f;
            bossDeathBurstStage = 0;
            carrierJumpSoundTriggered = false;
            score += 650 * CurrentMission.Number;

            // Clear remaining enemies & projectiles so the death & carrier jump feel clean (not mid-battle!)
            aircraft.RemoveAll(a => !a.IsPlayer && a != victim);
            shots.Clear();
            missiles.Clear();

            CreateMissileImpact(victim.Position, Vector3.Up, elapsed * 11f);
            audio?.PlayExplosion(victim.Position);
            TriggerCameraShake(1.25f, 0.65f);

            campaignPhase = CampaignPhase.BossDeathCinematic;
            campaignCinematicTime = 0f;
            return;
        }

        if (campaignPhase == CampaignPhase.VanguardCombat)
        {
            campaignVanguardKills++;
            if (campaignVanguardKills >= CurrentMission.VanguardKillsRequired)
                SpawnCampaignBoss();
        }
    }

    private bool UpdateCampaignCinematic(KeyboardState keyboard, MouseState mouse, float delta)
    {
        if (!IsCampaignCinematic)
            return false;

        campaignCinematicTime += delta;
        if (cameraShakeRemaining > 0f)
            cameraShakeRemaining = Math.Max(0f, cameraShakeRemaining - delta);
        UpdateCrashEffects(delta);
        UpdateMissileImpactEffects(delta);
        UpdateBulletImpactEffects(delta);
        UpdateWingContrails(delta);

        if (campaignPhase == CampaignPhase.BossIntroCinematic && activeBoss is not null)
            UpdateBossEntranceChoreography();
        else if (campaignPhase == CampaignPhase.BossDeathCinematic)
            UpdateBossDeathChoreography(delta);

        float duration = campaignPhase switch
        {
            CampaignPhase.BriefingCinematic => arrivedViaCarrierJump ? 5.2f : 4.2f,
            CampaignPhase.BossIntroCinematic => 5.6f,
            CampaignPhase.BossDeathCinematic => 5.2f,
            CampaignPhase.MissionClearCinematic => campaignMissionIndex + 1 < CampaignMissions.Length ? 5.8f : 4.0f,
            _ => 3.5f
        };

        bool skip = campaignCinematicTime > 0.55f && (
            (keyboard.IsKeyDown(Keys.Space) && previousKeyboard.IsKeyUp(Keys.Space))
            || (keyboard.IsKeyDown(Keys.Enter) && previousKeyboard.IsKeyUp(Keys.Enter))
            || (mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released));

        UpdateCampaignCinematicCamera(delta);

        if (skip || campaignCinematicTime >= duration)
        {
            if (campaignPhase == CampaignPhase.BriefingCinematic)
            {
                campaignPhase = CampaignPhase.VanguardCombat;
                cameraShakeRemaining = 0f;
                cameraShakeStrength = 0f;
                ResetMouseLook(resetOrientation: true);
            }
            else if (campaignPhase == CampaignPhase.BossIntroCinematic)
            {
                if (activeBoss is not null)
                    activeBoss.Position = bossEntranceTargetPos;
                campaignPhase = CampaignPhase.BossCombat;
                cameraShakeRemaining = 0f;
                cameraShakeStrength = 0f;
                ResetMouseLook(resetOrientation: false);
            }
            else if (campaignPhase == CampaignPhase.BossDeathCinematic)
            {
                if (dyingBoss is not null)
                    dyingBoss.Alive = false;
                dyingBoss = null;
                if (campaignMissionIndex + 1 < CampaignMissions.Length)
                {
                    // Now dock player on their Flying Sky Carrier for the Dimensional Star-Jump!
                    CityBattlefield.CarrierSpawn cSpawn = CityBattlefield.GetCarrierSpawn(campaignMissionIndex % CityBattlefield.CarrierCount);
                    player.Position = cSpawn.Position;
                    player.Yaw = cSpawn.Yaw;
                    player.Pitch = 0f;
                    player.Roll = 0f;
                    player.Velocity = Vector3.Zero;
                    player.Alive = true;
                    player.InvulnerableRemaining = 6f;
                    carrierJumpSoundTriggered = false;
                    cameraShakeRemaining = 0f;
                    cameraShakeStrength = 0f;
                    campaignPhase = CampaignPhase.MissionClearCinematic;
                    campaignCinematicTime = 0f;
                }
                else
                {
                    campaignPhase = CampaignPhase.CampaignVictory;
                    EndRound();
                }
            }
            else if (campaignPhase == CampaignPhase.MissionClearCinematic)
            {
                if (campaignMissionIndex + 1 < CampaignMissions.Length)
                    StartCampaignMission(campaignMissionIndex + 1, resetScore: false, fromCarrierJump: true);
                else
                {
                    campaignPhase = CampaignPhase.CampaignVictory;
                    EndRound();
                }
            }
        }

        return true;
    }

    private void UpdateBossEntranceChoreography()
    {
        if (activeBoss is null)
            return;

        float t = campaignCinematicTime;
        Vector3 bossFwd = Forward(activeBoss.Yaw, 0f);
        Vector3 bossRight = Vector3.Normalize(Vector3.Cross(bossFwd, Vector3.Up));

        if (CurrentMission.Number == 1)
        {
            if (t < 1.55f)
            {
                activeBoss.Position = bossEntranceStartPos;
            }
            else
            {
                if (!bossWarpBurstTriggered)
                {
                    bossWarpBurstTriggered = true;
                    audio?.PlayAfterburnerIgnite();
                    audio?.PlayExplosion(bossEntranceTargetPos);
                    CreateMissileImpact(bossEntranceTargetPos - bossFwd * 90f, bossFwd, elapsed * 11f);
                    TriggerCameraShake(1.1f, 0.52f);
                }
                float warpP = EaseOutCubic((t - 1.55f) / 0.85f);
                activeBoss.Position = Vector3.Lerp(bossEntranceStartPos, bossEntranceTargetPos, warpP);
                activeBoss.Roll = MathF.Sin((1f - warpP) * MathF.PI) * 0.45f;
            }
        }
        else if (CurrentMission.Number == 2)
        {
            float p = SmoothStep01(t / 4.2f);
            activeBoss.Position = Vector3.Lerp(bossEntranceStartPos, bossEntranceTargetPos, p);
            activeBoss.Pitch = MathHelper.Lerp(-0.26f, 0f, p);
            for (int i = 0; i < bossIntroEscorts.Count; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f;
                int rank = (i / 2) + 1;
                Vector3 formOffset = bossRight * (side * (105f + rank * 48f))
                    - bossFwd * (rank * 52f)
                    + Vector3.Up * (rank * 16f);
                bossIntroEscorts[i].Position = activeBoss.Position + formOffset;
                bossIntroEscorts[i].Yaw = activeBoss.Yaw;
                bossIntroEscorts[i].Pitch = activeBoss.Pitch;
                bossIntroEscorts[i].Roll = side * 0.14f * (1f - p);
            }
        }
        else
        {
            float p = SmoothStep01(t / 4.2f);
            activeBoss.Position = Vector3.Lerp(bossEntranceStartPos, bossEntranceTargetPos, p);
            activeBoss.Yaw += 0.008f;
            for (int i = 0; i < bossIntroEscorts.Count; i++)
            {
                float ang = elapsed * 1.4f + MathHelper.TwoPi * i / Math.Max(1, bossIntroEscorts.Count);
                bossIntroEscorts[i].Position = activeBoss.Position
                    + new Vector3(MathF.Cos(ang) * 145f, -20f + i * 18f, MathF.Sin(ang) * 145f);
                bossIntroEscorts[i].Yaw = ang + MathHelper.PiOver2;
            }
        }
    }

    private void UpdateBossDeathChoreography(float delta)
    {
        if (dyingBoss is null)
            return;

        float t = campaignCinematicTime;
        float sc = CurrentMission.BossScale;
        Vector3 fwd = Forward(dyingBoss.Yaw, dyingBoss.Pitch);

        if (t < 2.65f)
        {
            // Unique dying motion per Boss!
            if (CurrentMission.Number == 1)
            {
                // Valkyrie: violent erratic warp-roll spiral!
                dyingBoss.Roll += 2.6f * delta;
                dyingBoss.Pitch = MathHelper.Lerp(dyingBoss.Pitch, -0.45f, 1.4f * delta);
                dyingBoss.Position += (fwd * 55f + Vector3.Down * 24f) * delta;
            }
            else if (CurrentMission.Number == 2)
            {
                // Goliath: massive dreadnought listing hard to port & sinking slowly
                dyingBoss.Roll = MathHelper.Lerp(dyingBoss.Roll, 0.92f, 1.1f * delta);
                dyingBoss.Pitch = MathHelper.Lerp(dyingBoss.Pitch, -0.32f, 0.9f * delta);
                dyingBoss.Position += (fwd * 28f + Vector3.Down * 28f) * delta;
            }
            else
            {
                // Hyperion: destabilizing cosmic spin & core implosion tremor!
                dyingBoss.Yaw += 1.9f * delta;
                dyingBoss.Roll += 0.95f * delta;
                dyingBoss.Position += new Vector3(MathF.Sin(elapsed * 28f), MathF.Cos(elapsed * 24f), 0f) * (18f * delta);
            }

            // 6 staggered chain explosions ripping through the colossal Boss hull!
            int stage = (int)(t / 0.38f);
            if (stage > bossDeathBurstStage && stage <= 6)
            {
                bossDeathBurstStage = stage;
                float a = stage * 2.1f;
                Vector3 off = new Vector3(MathF.Cos(a), MathF.Sin(a * 1.3f) * 0.4f, MathF.Sin(a)) * (6.5f * sc);
                CreateMissileImpact(dyingBoss.Position + off, Vector3.Up, elapsed * (7f + stage * 3f));
                audio?.PlayExplosion(dyingBoss.Position);
                TriggerCameraShake(0.85f, 0.35f);
            }
        }
        else if (bossDeathBurstStage < 10)
        {
            // COLOSSAL FINAL SUPERNOVA DETONATION!
            bossDeathBurstStage = 10;
            Vector3 bp = dyingBoss.Position;
            dyingBoss.Alive = false;
            float r = 10f * sc;
            CreateMissileImpact(bp, Vector3.Up, elapsed * 13f);
            CreateMissileImpact(bp + Vector3.Right * r, Vector3.Right, elapsed * 17f);
            CreateMissileImpact(bp - Vector3.Right * r, Vector3.Left, elapsed * 19f);
            CreateMissileImpact(bp + Vector3.Up * (r * 0.7f), Vector3.Up, elapsed * 23f);
            CreateMissileImpact(bp + Vector3.Forward * r, Vector3.Forward, elapsed * 29f);
            audio?.PlayExplosion(bp);
            audio?.PlayLevelUp();
            TriggerCameraShake(1.65f, 0.95f);
        }
    }

    private void UpdateCampaignCinematicCamera(float delta)
    {
        float t = campaignCinematicTime;
        float fov = 54f;
        Vector3 camUp = Vector3.Up;

        if (campaignPhase == CampaignPhase.BriefingCinematic)
        {
            Vector3 fwd = Forward(player.Yaw, 0f);
            Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.Up));
            if (arrivedViaCarrierJump)
            {
                // CARRIER STAR-JUMP ARRIVAL (2-Cut Movie Sequence!)
                if (t < 2.55f)
                {
                    // Cut 1: Wide epic reveal of the new dimension & Carrier emerging from the closing Exit Portal!
                    float s = SmoothStep01(t / 2.55f);
                    campaignCinematicCamPos = Vector3.Lerp(
                        player.Position - fwd * 220f + right * 145f + Vector3.Up * 64f,
                        player.Position + fwd * 95f + right * 135f + Vector3.Up * 46f,
                        s);
                    campaignCinematicLookAt = Vector3.Lerp(
                        player.Position - fwd * 85f + Vector3.Up * 10f,
                        player.Position + fwd * 30f,
                        s);
                    fov = MathHelper.Lerp(62f, 52f, s);
                    camUp = Vector3.Normalize(new Vector3(0.055f * (1f - s), 1f, 0f));
                }
                else
                {
                    // Cut 2: Sweeping low-angle runway launch pass down onto your fighter!
                    float s = SmoothStep01((t - 2.55f) / 2.65f);
                    campaignCinematicCamPos = Vector3.Lerp(
                        player.Position + fwd * 58f - right * 42f + Vector3.Up * 18f,
                        player.Position - fwd * 36f + Vector3.Up * 12f,
                        s);
                    campaignCinematicLookAt = Vector3.Lerp(
                        player.Position + fwd * 12f,
                        player.Position + fwd * 85f,
                        s);
                    fov = MathHelper.Lerp(48f, 54f, s);
                    camUp = Vector3.Normalize(new Vector3(-0.045f * MathF.Sin(s * MathF.PI), 1f, 0f));
                }
            }
            else
            {
                float s = SmoothStep01(t / 4.2f);
                campaignCinematicCamPos = Vector3.Lerp(
                    player.Position + fwd * 85f + right * 72f + Vector3.Up * 26f,
                    player.Position - fwd * 36f + Vector3.Up * 12f,
                    s);
                campaignCinematicLookAt = Vector3.Lerp(
                    player.Position + fwd * 12f,
                    player.Position + fwd * 60f,
                    s);
            }
        }
        else if (campaignPhase == CampaignPhase.BossIntroCinematic && activeBoss is not null)
        {
            // BOSS ENTRANCE MOVIE (3-Cut Trailer Sequence!)
            Vector3 focusPos = CurrentMission.Number == 1 ? bossEntranceTargetPos : activeBoss.Position;
            Vector3 bFwd = Forward(activeBoss.Yaw, 0f);
            Vector3 bRight = Vector3.Normalize(Vector3.Cross(bFwd, Vector3.Up));
            float dist = 34f * CurrentMission.BossScale;

            if (t < 1.90f)
            {
                // Cut 1: Ominous low-angle wide establishing shot of the Portal / Blizzard Armada / Cosmic Pillar
                float s = SmoothStep01(t / 1.90f);
                campaignCinematicCamPos = focusPos
                    + bFwd * MathHelper.Lerp(dist * 1.95f, dist * 1.45f, s)
                    - bRight * MathHelper.Lerp(dist * 0.95f, dist * 0.55f, s)
                    - Vector3.Up * MathHelper.Lerp(dist * 0.12f, -dist * 0.08f, s);
                campaignCinematicLookAt = focusPos + Vector3.Up * 18f;
                fov = MathHelper.Lerp(60f, 52f, s);
                camUp = Vector3.Normalize(new Vector3(-0.06f * (1f - s), 1f, 0f));
            }
            else if (t < 3.80f)
            {
                // Cut 2: Dramatic telephoto close-up flyby skimming across the sculpted Boss hull & orbiting drones!
                float s = SmoothStep01((t - 1.90f) / 1.90f);
                campaignCinematicCamPos = activeBoss.Position
                    + bFwd * MathHelper.Lerp(dist * 0.85f, -dist * 0.65f, s)
                    + bRight * MathHelper.Lerp(dist * 0.78f, dist * 0.62f, s)
                    + Vector3.Up * MathHelper.Lerp(dist * 0.24f, dist * 0.14f, s);
                campaignCinematicLookAt = activeBoss.Position + bFwd * (dist * 0.12f);
                fov = 45f;
                camUp = Vector3.Normalize(new Vector3(0.075f * MathF.Sin(s * MathF.PI), 1f, 0f));
            }
            else
            {
                // Cut 3: Heroic confrontation wide reveal with centered Boss Title Card!
                float s = SmoothStep01((t - 3.80f) / 1.80f);
                campaignCinematicCamPos = activeBoss.Position
                    + bFwd * MathHelper.Lerp(dist * 1.35f, dist * 1.65f, s)
                    + bRight * MathHelper.Lerp(-dist * 0.55f, dist * 0.45f, s)
                    + Vector3.Up * MathHelper.Lerp(dist * 0.28f, dist * 0.20f, s);
                campaignCinematicLookAt = activeBoss.Position + Vector3.Up * 8f;
                fov = MathHelper.Lerp(50f, 55f, s);
            }
        }
        else if (campaignPhase == CampaignPhase.BossDeathCinematic && dyingBoss is not null)
        {
            // BOSS DEATH MOVIE (3-Cut Meltdown & Supernova Sequence!)
            float dist = 34f * CurrentMission.BossScale;
            Vector3 bFwd = Forward(dyingBoss.Yaw, 0f);
            Vector3 bRight = Vector3.Normalize(Vector3.Cross(bFwd, Vector3.Up));

            if (t < 1.70f)
            {
                // Cut 1: Dramatic close-up tracking the Boss hull meltdown & chain explosions!
                float s = SmoothStep01(t / 1.70f);
                campaignCinematicCamPos = dyingBoss.Position
                    + bFwd * MathHelper.Lerp(dist * 0.90f, dist * 0.55f, s)
                    + bRight * MathHelper.Lerp(dist * 0.72f, dist * 0.85f, s)
                    + Vector3.Up * MathHelper.Lerp(dist * 0.18f, dist * 0.30f, s);
                campaignCinematicLookAt = dyingBoss.Position;
                fov = 46f;
                camUp = Vector3.Normalize(new Vector3(-0.08f * s, 1f, 0f));
            }
            else if (t < 2.65f)
            {
                // Cut 2: Fast dramatic pull-back right before critical core detonation!
                float s = SmoothStep01((t - 1.70f) / 0.95f);
                campaignCinematicCamPos = dyingBoss.Position
                    - bFwd * MathHelper.Lerp(dist * 0.85f, dist * 1.65f, s)
                    - bRight * MathHelper.Lerp(dist * 0.65f, dist * 0.95f, s)
                    + Vector3.Up * MathHelper.Lerp(dist * 0.22f, dist * 0.48f, s);
                campaignCinematicLookAt = dyingBoss.Position;
                fov = MathHelper.Lerp(50f, 62f, s);
            }
            else
            {
                // Cut 3: Epic wide orbit watching the 5-ring Supernova & 8 Fiery Debris Comets expand!
                float s = SmoothStep01((t - 2.65f) / 2.55f);
                float ang = dyingBoss.Yaw + MathHelper.Pi * 0.65f + s * 1.15f;
                campaignCinematicCamPos = dyingBoss.Position + new Vector3(
                    MathF.Sin(ang) * (dist * 1.85f), 42f + s * 48f, -MathF.Cos(ang) * (dist * 1.85f));
                campaignCinematicLookAt = dyingBoss.Position;
                fov = MathHelper.Lerp(64f, 54f, s);
            }
        }
        else
        {
            bool jumping = campaignMissionIndex + 1 < CampaignMissions.Length;
            if (jumping)
            {
                // CARRIER DIMENSION STAR-JUMP DEPARTURE (3-Cut Movie Sequence!)
                Vector3 cFwd = Forward(player.Yaw, 0f);
                Vector3 cRight = Vector3.Normalize(Vector3.Cross(cFwd, Vector3.Up));
                if (t >= 3.55f && !carrierJumpSoundTriggered)
                {
                    carrierJumpSoundTriggered = true;
                    audio?.PlayAfterburnerIgnite();
                    audio?.PlayBossWarning();
                    TriggerCameraShake(0.65f, 1.45f);
                }

                if (t < 1.85f)
                {
                    // Cut 1: Low-angle cinema close-up gliding right beside your fighter on the Sky Carrier deck!
                    float s = SmoothStep01(t / 1.85f);
                    campaignCinematicCamPos = Vector3.Lerp(
                        player.Position + cFwd * 36f + cRight * 26f + Vector3.Up * 7f,
                        player.Position - cFwd * 18f + cRight * 30f + Vector3.Up * 11f,
                        s);
                    campaignCinematicLookAt = Vector3.Lerp(
                        player.Position + Vector3.Up * 2f,
                        player.Position + cFwd * 75f + Vector3.Up * 8f,
                        s);
                    fov = 46f;
                    camUp = Vector3.Normalize(new Vector3(-0.065f * (1f - s), 1f, 0f));
                }
                else if (t < 3.65f)
                {
                    // Cut 2: Grand wide establishing shot of the ENTIRE Sky Carrier facing the giant spinning Rift Portal!
                    float s = SmoothStep01((t - 1.85f) / 1.80f);
                    campaignCinematicCamPos = Vector3.Lerp(
                        player.Position - cFwd * 85f + cRight * 145f + Vector3.Up * 56f,
                        player.Position + cFwd * 55f + cRight * 135f + Vector3.Up * 42f,
                        s);
                    campaignCinematicLookAt = Vector3.Lerp(
                        player.Position + cFwd * 115f,
                        player.Position + cFwd * 220f,
                        s);
                    fov = MathHelper.Lerp(56f, 52f, s);
                    camUp = Vector3.Normalize(new Vector3(0.05f * MathF.Sin(s * MathF.PI), 1f, 0f));
                }
                else
                {
                    // Cut 3: High-speed hyperspace plunge behind your fighter on the Carrier deck!
                    float s = SmoothStep01((t - 3.65f) / 2.15f);
                    campaignCinematicCamPos = Vector3.Lerp(
                        player.Position - cFwd * 52f + cRight * 14f + Vector3.Up * 18f,
                        player.Position - cFwd * 84f + Vector3.Up * 24f,
                        s);
                    campaignCinematicLookAt = player.Position + cFwd * (240f + s * 160f);
                    fov = MathHelper.Lerp(54f, 84f, s);
                }
            }
            else
            {
                float s = SmoothStep01(t / 4.0f);
                float ang = player.Yaw + MathHelper.Pi + s * 1.6f;
                campaignCinematicCamPos = player.Position + new Vector3(
                    MathF.Sin(ang) * 46f, 16f + s * 8f, -MathF.Cos(ang) * 46f);
                campaignCinematicLookAt = player.Position;
            }
        }

        cameraPosition = campaignCinematicCamPos;
        if (cameraShakeRemaining > 0f)
        {
            float amp = cameraShakeStrength * MathHelper.Clamp(cameraShakeRemaining / 0.5f, 0f, 1f);
            cameraPosition += new Vector3(MathF.Sin(elapsed * 62f) * amp, MathF.Cos(elapsed * 77f) * amp, 0f);
        }
        view = Matrix.CreateLookAt(cameraPosition, campaignCinematicLookAt, camUp);
        projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(fov), GraphicsDevice.Viewport.AspectRatio, 1.5f, 16000f);
        cameraFrustum.Matrix = view * projection;
        _ = delta;
    }

    private Vector3 GetBossOrbitDronePosition(Aircraft boss, int droneIndex, int totalDrones)
    {
        float sc = CurrentMission.BossScale;
        float orbitSpeed = bossCombatPhase == 3 ? 1.85f : (bossCombatPhase == 2 ? 1.35f : 0.92f);
        float angle = elapsed * orbitSpeed + MathHelper.TwoPi * droneIndex / Math.Max(1, totalDrones);
        float radius = (11.5f + (droneIndex % 2) * 2.4f) * sc;
        float tiltY = MathF.Sin(angle * 2f + droneIndex) * (3.2f * sc);
        return boss.Position + new Vector3(MathF.Cos(angle) * radius, tiltY, MathF.Sin(angle) * radius);
    }

    private void QueueBossReinforcements(Aircraft boss, int count)
    {
        for (int e = 0; e < count; e++)
        {
            EnemyProfile p = GetEnemyProfile(EnemyRole.Interceptor);
            float lat = (e - (count - 1) * 0.5f) * 75f;
            var escort = new Aircraft(false, p.Color)
            {
                Role = EnemyRole.Interceptor,
                MaxHull = p.Hull,
                Hull = p.Hull,
                Position = boss.Position + Vector3.Right * lat + Vector3.Up * 32f,
                Yaw = boss.Yaw,
                Airspeed = p.Speed,
                Velocity = Forward(boss.Yaw, 0f) * p.Speed,
                Alive = true,
                InvulnerableRemaining = 1.4f,
                FireCooldown = 1.4f
            };
            pendingBossReinforcements.Add(escort);
        }
    }

    private void TriggerBossPhaseTransition(Aircraft boss, int newPhase, string banner)
    {
        bossCombatPhase = newPhase;
        bossPhaseBannerText = banner;
        bossPhaseBannerRemaining = 2.8f;
        bossSpecialCooldown = 2.6f; // Fire special attack soon after entering new phase!
        bossSpecialCharge = 0f;
        bossActiveSpecialTimer = 0f;
        CreateMissileImpact(boss.Position, Vector3.Up, elapsed * 17f);
        TriggerCameraShake(0.85f, 0.45f);
        audio?.PlayBossWarning();
        QueueBossReinforcements(boss, newPhase == 3 ? 3 : 2);
    }

    private static string GetBossSpecialName(int missionNumber, int slot) => (missionNumber, slot) switch
    {
        (1, 0) => "ASALTO DE SALTO ESTELAR",
        (1, 1) => "RAYO LANZA DE PLASMA",
        (1, _) => "OLEADA DE DRONES ORBITALES",
        (2, 0) => "TORMENTA DE MISILES",
        (2, 1) => "MURO DE ARTILLERIA PESADA",
        (2, _) => "DOMO DE ONDA EMP",
        (3, 0) => "NOVA DE PLASMA SINGULAR",
        (3, 1) => "PILARES LASER ORBITALES",
        _ => "CATACLISMO DE METEORITOS"
    };

    private void PrepareBossSpecialTelegraph(Aircraft boss)
    {
        CampaignMission mission = CurrentMission;
        int maxSlots = bossCombatPhase >= 2 ? 3 : 2;
        bossSpecialSlot = bossSpecialCycle % maxSlots;
        bossSpecialCycle++;
        bossSpecialStartPos = boss.Position;
        bossSpecialEndPos = player.Position;
        bossShockwaveHitDone = false;
        bossHazardTickCooldown = 0f;

        Vector3 pFwd = Forward(player.Yaw, 0f);
        Vector3 pRight = Vector3.Normalize(Vector3.Cross(pFwd, Vector3.Up));

        // Pre-calculate 4 Orbital Judgement Beam strike pillars ahead of the player!
        if (mission.Number == 3 && bossSpecialSlot == 1)
        {
            for (int k = 0; k < 4; k++)
            {
                float lat = (k - 1.5f) * 125f;
                float lead = 175f + (k % 2) * 115f;
                Vector3 pos = player.Position + pFwd * lead + pRight * lat;
                bossSpecialPillars[k] = new Vector3(
                    MathHelper.Clamp(pos.X, -2100f, 2100f),
                    MathHelper.Clamp(player.Position.Y, 220f, 980f),
                    MathHelper.Clamp(pos.Z, -2100f, 2100f));
            }
        }
        // Pre-calculate 6 sky-flak airburst mines for Goliath's Broadsides Artillery Wall!
        else if (mission.Number == 2 && bossSpecialSlot == 1)
        {
            for (int k = 0; k < 6; k++)
            {
                float lat = ((k % 3) - 1) * 115f;
                float vert = (k < 3 ? -32f : 42f);
                float lead = 160f + (k % 2) * 95f;
                bossFlakMines[k] = player.Position + pFwd * lead + pRight * lat + Vector3.Up * vert;
                bossFlakMineDetonated[k] = false;
            }
        }
    }

    private void ExecuteBossSpecialAttack(Aircraft boss)
    {
        CampaignMission mission = CurrentMission;
        Vector3 toPlayer = Vector3.Normalize(player.Position - boss.Position);
        Vector3 fwd = Forward(boss.Yaw, boss.Pitch);
        Vector3 up = ShipUp(boss.Yaw, boss.Pitch, boss.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, up));

        bossActiveSpecialMission = mission.Number;
        bossActiveSpecialSlot = bossSpecialSlot;
        bossActiveSpecialDuration = 2.25f;
        bossShockwaveHitDone = false;
        bossHazardTickCooldown = 0f;
        bossActiveSpecialTimer = bossActiveSpecialDuration;
        bossSpecialStartPos = boss.Position;
        bossSpecialEndPos = player.Position;

        if (mission.Number == 1)
        {
            if (bossSpecialSlot == 0)
            {
                // 1A. IRON VALKYRIE: WARP BLINK STRIKE (Twin Portals + Warp Tunnel Streak + Plasma Fan)
                bossSpecialStartPos = boss.Position;
                CreateMissileImpact(boss.Position, fwd, elapsed * 9f);
                float blinkSide = (random.Next(2) == 0 ? 1f : -1f);
                Vector3 playerFwd = Forward(player.Yaw, 0f);
                Vector3 playerRight = Vector3.Normalize(Vector3.Cross(playerFwd, Vector3.Up));
                Vector3 newPos = player.Position + playerFwd * 420f + playerRight * (blinkSide * 190f) + Vector3.Up * 65f;
                newPos = new Vector3(
                    MathHelper.Clamp(newPos.X, -2100f, 2100f),
                    MathHelper.Clamp(newPos.Y, 320f, 1050f),
                    MathHelper.Clamp(newPos.Z, -2100f, 2100f));
                if (newPos.X * newPos.X + newPos.Z * newPos.Z < 580f * 580f)
                    newPos += playerRight * (blinkSide * 380f);
                boss.Position = newPos;
                bossSpecialEndPos = newPos;
                Vector3 aim = Vector3.Normalize(player.Position - boss.Position);
                boss.Yaw = MathF.Atan2(aim.X, -aim.Z);
                CreateMissileImpact(boss.Position, aim, elapsed * 19f);
                audio?.PlayAfterburnerIgnite();
                TriggerCameraShake(0.75f, 0.38f);

                int bolts = bossCombatPhase >= 3 ? 6 : 5;
                for (int b = 0; b < bolts; b++)
                {
                    float sp = (b - (bolts - 1) * 0.5f) * 0.042f;
                    Vector3 dir = Vector3.Normalize(aim + playerRight * sp);
                    shots.Add(new FlightShot(boss, boss.Position + aim * 36f, dir, 285f, 980f, mission.BossAccent, 18));
                }
            }
            else if (bossSpecialSlot == 1)
            {
                // 1B. IRON VALKYRIE: HYPER-LANCE RAILBEAM (Sustained Blazing Beam + Hyper-Velocity Lance Burst)
                Vector3 muzzle = boss.Position + fwd * (7.2f * mission.BossScale);
                Vector3 aim = Vector3.Normalize(player.Position - muzzle);
                bossSpecialStartPos = muzzle;
                bossSpecialEndPos = muzzle + aim * 1250f;
                for (int b = 0; b < 7; b++)
                {
                    Vector3 origin = muzzle + aim * (b * 26f);
                    shots.Add(new FlightShot(boss, origin, aim, 360f, 1280f, Rgb(255, 244, 180), 20));
                }
                CreateMissileImpact(muzzle, aim, elapsed * 15f);
                audio?.PlayExplosion(boss.Position);
                TriggerCameraShake(0.82f, 0.42f);
            }
            else
            {
                // 1C. IRON VALKYRIE: ORBITAL BLADE VOLLEY (Drone Ring Convergence + Twin Missiles)
                int drones = mission.BossDroneCount;
                for (int d = 0; d < drones; d++)
                {
                    Vector3 dPos = GetBossOrbitDronePosition(boss, d, drones);
                    Vector3 dAim = Vector3.Normalize(player.Position - dPos);
                    shots.Add(new FlightShot(boss, dPos, dAim, 260f, 1020f, mission.BossAccent, 15));
                    shots.Add(new FlightShot(boss, dPos + Vector3.Up * 8f,
                        Vector3.Normalize(dAim + right * 0.03f), 245f, 980f, mission.BossColor, 13));
                }
                for (int m = 0; m < 2; m++)
                    missiles.Add(new GuidedMissile(boss, boss.Position + right * (m == 0 ? -38f : 38f), toPlayer, player));
                audio?.PlayMissileLaunch(boss.Position);
                TriggerCameraShake(0.68f, 0.34f);
            }
        }
        else if (mission.Number == 2)
        {
            if (bossSpecialSlot == 0)
            {
                // 2A. GOLIATH DREADNOUGHT: MISSILE STORM BARRAGE (6-8 Staggered Deck Salvo)
                int salvo = bossCombatPhase >= 3 ? 8 : (bossCombatPhase == 2 ? 6 : 5);
                for (int m = 0; m < salvo; m++)
                {
                    float offset = (m - (salvo - 1) * 0.5f) * 24f;
                    Vector3 mPos = boss.Position + right * offset + Vector3.Up * (16f + (m % 2) * 10f);
                    Vector3 mDir = Vector3.Normalize(toPlayer + right * (offset * 0.007f) + Vector3.Up * 0.16f);
                    missiles.Add(new GuidedMissile(boss, mPos, mDir, player));
                }
                CreateMissileImpact(boss.Position + Vector3.Up * 18f, Vector3.Up, elapsed * 11f);
                audio?.PlayMissileLaunch(boss.Position);
                TriggerCameraShake(0.72f, 0.36f);
            }
            else if (bossSpecialSlot == 1)
            {
                // 2B. GOLIATH DREADNOUGHT: BROADSIDES ARTILLERY WALL (Double-Row 14-Shell Curtain)
                for (int row = 0; row < 2; row++)
                for (int c = 0; c < 7; c++)
                {
                    float spreadX = (c - 3) * 0.048f;
                    float spreadY = (row == 0 ? -0.025f : 0.035f);
                    Vector3 mPos = boss.Position + right * ((c - 3) * 26f) + up * (row * 16f - 6f);
                    Vector3 dir = Vector3.Normalize(toPlayer + right * spreadX + Vector3.Up * spreadY);
                    shots.Add(new FlightShot(boss, mPos, dir, 255f, 1080f,
                        row == 0 ? mission.BossAccent : mission.BossColor, 17));
                }
                CreateMissileImpact(boss.Position + right * 48f, right, elapsed * 13f);
                CreateMissileImpact(boss.Position - right * 48f, -right, elapsed * 17f);
                audio?.PlayExplosion(boss.Position);
                TriggerCameraShake(0.80f, 0.40f);
            }
            else
            {
                // 2C. GOLIATH DREADNOUGHT: EMP SHOCKWAVE DOME (3 Expanding 3D Shock Rings + 14 Radial Flak Shells)
                bossSpecialStartPos = boss.Position;
                int flak = bossCombatPhase >= 3 ? 16 : 12;
                for (int f = 0; f < flak; f++)
                {
                    float ang = MathHelper.TwoPi * f / flak + elapsed;
                    Vector3 rad = Vector3.Normalize(new Vector3(MathF.Cos(ang), toPlayer.Y * 0.6f, MathF.Sin(ang)));
                    Vector3 dir = Vector3.Normalize(Vector3.Lerp(rad, toPlayer, 0.35f));
                    shots.Add(new FlightShot(boss, boss.Position + rad * 52f, dir, 235f, 960f, mission.BossAccent, 18));
                }
                CreateMissileImpact(boss.Position, Vector3.Up, elapsed * 21f);
                audio?.PlayExplosion(boss.Position);
                TriggerCameraShake(0.95f, 0.48f);
            }
        }
        else
        {
            if (bossSpecialSlot == 0)
            {
                // 3A. HYPERION APEX: SINGULARITY PLASMA NOVA (360-Deg Multi-Ring Plasma Nova + Missiles)
                bossSpecialStartPos = boss.Position;
                int rays = bossCombatPhase >= 3 ? 20 : 16;
                for (int r = 0; r < rays; r++)
                {
                    float a = MathHelper.TwoPi * r / rays + elapsed;
                    Vector3 radial = Vector3.Normalize(new Vector3(MathF.Cos(a), toPlayer.Y * 0.7f, MathF.Sin(a)));
                    Vector3 dir = Vector3.Normalize(Vector3.Lerp(radial, toPlayer, 0.30f));
                    shots.Add(new FlightShot(boss, boss.Position + radial * 54f, dir, 260f, 1060f, mission.BossAccent, 18));
                }
                for (int m = 0; m < 2; m++)
                    missiles.Add(new GuidedMissile(boss, boss.Position + right * (m == 0 ? -42f : 42f), toPlayer, player));
                CreateMissileImpact(boss.Position, Vector3.Up, elapsed * 23f);
                audio?.PlayExplosion(boss.Position);
                TriggerCameraShake(0.90f, 0.45f);
            }
            else if (bossSpecialSlot == 1)
            {
                // 3B. HYPERION APEX: ORBITAL JUDGEMENT BEAMS (4 Towering Sky-to-Ground Plasma Pillars + Radial Bursts)
                for (int k = 0; k < 4; k++)
                {
                    Vector3 pillar = bossSpecialPillars[k];
                    CreateMissileImpact(pillar, Vector3.Up, elapsed * (11f + k * 5f));
                    for (int r = 0; r < 6; r++)
                    {
                        float a = MathHelper.TwoPi * r / 6f + k * 0.4f;
                        Vector3 radial = Vector3.Normalize(new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)));
                        shots.Add(new FlightShot(boss, pillar + radial * 18f,
                            Vector3.Normalize(Vector3.Lerp(radial, Vector3.Normalize(player.Position - pillar), 0.4f)),
                            235f, 820f, mission.BossAccent, 16));
                    }
                }
                audio?.PlayExplosion(player.Position);
                TriggerCameraShake(0.95f, 0.50f);
            }
            else
            {
                // 3C. HYPERION APEX: GRAVITY METEOR CATACLYSM (7 Blazing Killer Meteorites + 24 Vortex Bolts + 3 Missiles!)
                int meteorCount = bossCombatPhase >= 3 ? 8 : 6;
                for (int mk = 0; mk < meteorCount; mk++)
                {
                    float a = MathHelper.TwoPi * mk / meteorCount + elapsed;
                    Vector3 mOrigin = boss.Position + right * (MathF.Cos(a) * 190f) + up * (MathF.Sin(a) * 120f) + toPlayer * 60f;
                    SpawnKillerMeteorite(mOrigin, speedMul: 1.25f);
                }
                bossSpecialStartPos = boss.Position;
                for (int wave = 0; wave < 2; wave++)
                for (int i = 0; i < 12; i++)
                {
                    float a = MathHelper.TwoPi * i / 12f + wave * 0.26f;
                    Vector3 swirl = Vector3.Normalize(right * MathF.Cos(a) + up * MathF.Sin(a));
                    Vector3 dir = Vector3.Normalize(toPlayer * 0.78f + swirl * (0.28f + wave * 0.14f));
                    shots.Add(new FlightShot(boss, boss.Position + swirl * (38f + wave * 20f), dir,
                        245f + wave * 25f, 1080f, wave == 0 ? mission.BossColor : mission.BossAccent, 16));
                }
                for (int m = 0; m < 3; m++)
                    missiles.Add(new GuidedMissile(boss, boss.Position + right * ((m - 1) * 40f), toPlayer, player));
                audio?.PlayMissileLaunch(boss.Position);
                TriggerCameraShake(0.85f, 0.42f);
            }
        }
    }

    private void ApplyBossSpecialDamage(Aircraft boss, int damage, Vector3 hitPos, float shake = 0.85f)
    {
        if (!player.Alive || player.InvulnerableRemaining > 0f)
            return;

        CreateMissileImpact(hitPos, Vector3.Up, elapsed * 19f);
        damageFlashRemaining = 0.58f;
        TriggerCameraShake(shake, 0.42f);
        audio?.PlayPlayerHit();
        player.Hull -= damage;
        if (player.Hull <= 0)
            CrashAircraft(player, boss);
    }

    private void UpdateBossSpecialHazards(Aircraft boss, float delta)
    {
        // Smoothly darken/tint the entire world whenever a Boss charges or unleashes a special!
        bool specialEvent = bossSpecialCharge > 0f || bossActiveSpecialTimer > 0f;
        float targetDarken = bossActiveSpecialTimer > 0f
            ? 0.96f
            : (bossSpecialCharge > 0f
                ? 0.48f + 0.42f * MathHelper.Clamp(bossSpecialCharge / 1.45f, 0f, 1f)
                : 0.42f);
        bossWorldDarken = MathHelper.Lerp(bossWorldDarken, targetDarken, 1f - MathF.Exp(-5.5f * delta));
        bossWorldTint = CurrentMission.Number switch
        {
            1 => Rgb(14, 48, 72),   // Hyperspace cyan-indigo eclipse
            2 => Rgb(78, 14, 18),   // Blood-crimson volcanic storm
            _ => Rgb(44, 12, 74)    // Singularity cosmic violet
        };

        if (bossHazardTickCooldown > 0f)
            bossHazardTickCooldown = Math.Max(0f, bossHazardTickCooldown - delta);

        if (!specialEvent || bossActiveSpecialTimer <= 0f || !player.Alive)
            return;

        float p = 1f - MathHelper.Clamp(bossActiveSpecialTimer / MathF.Max(0.1f, bossActiveSpecialDuration), 0f, 1f);

        // 1A. Valkyrie WARP BLINK STRIKE: Proximity warp-rift shockwave around arrival portal!
        if (bossActiveSpecialMission == 1 && bossActiveSpecialSlot == 0 && !bossShockwaveHitDone && p < 0.35f)
        {
            if (Vector3.Distance(player.Position, bossSpecialEndPos) < 155f)
            {
                bossShockwaveHitDone = true;
                ApplyBossSpecialDamage(boss, 28, player.Position, 0.9f);
            }
        }
        // 1B. Valkyrie HYPER-LANCE RAILBEAM: Continuous lethal plasma beam damage if touching the beam!
        else if (bossActiveSpecialMission == 1 && bossActiveSpecialSlot == 1 && p < 0.82f)
        {
            Vector3 seg = bossSpecialEndPos - bossSpecialStartPos;
            float lenSq = seg.LengthSquared();
            if (lenSq > 1f)
            {
                float t = MathHelper.Clamp(Vector3.Dot(player.Position - bossSpecialStartPos, seg) / lenSq, 0f, 1f);
                Vector3 closest = bossSpecialStartPos + seg * t;
                if (Vector3.Distance(player.Position, closest) < 46f && bossHazardTickCooldown <= 0f)
                {
                    bossHazardTickCooldown = 0.28f;
                    ApplyBossSpecialDamage(boss, 18, closest, 0.8f);
                }
            }
        }
        // 1C. Valkyrie ORBITAL BLADE VOLLEY: Expanding golden shockwave ring slices through player!
        else if (bossActiveSpecialMission == 1 && bossActiveSpecialSlot == 2 && !bossShockwaveHitDone)
        {
            float ringR = 28f + p * 380f;
            float d = Vector3.Distance(player.Position, boss.Position);
            if (MathF.Abs(d - ringR) < 36f)
            {
                bossShockwaveHitDone = true;
                ApplyBossSpecialDamage(boss, 24, player.Position, 0.85f);
            }
        }
        // 2B. Goliath BROADSIDES ARTILLERY WALL: 6 exploding sky-flak airburst mines!
        else if (bossActiveSpecialMission == 2 && bossActiveSpecialSlot == 1)
        {
            for (int k = 0; k < 6; k++)
            {
                if (bossFlakMineDetonated[k]) continue;
                if (Vector3.Distance(player.Position, bossFlakMines[k]) < 62f)
                {
                    bossFlakMineDetonated[k] = true;
                    audio?.PlayExplosion(bossFlakMines[k]);
                    ApplyBossSpecialDamage(boss, 26, bossFlakMines[k], 0.95f);
                }
            }
        }
        // 2C. Goliath EMP SHOCKWAVE DOME: Colossal expanding 3D crimson dome slams player!
        else if (bossActiveSpecialMission == 2 && bossActiveSpecialSlot == 2 && !bossShockwaveHitDone)
        {
            float domeR = 35f + p * 520f;
            float d = Vector3.Distance(player.Position, bossSpecialStartPos);
            if (MathF.Abs(d - domeR) < 42f)
            {
                bossShockwaveHitDone = true;
                audio?.PlayExplosion(player.Position);
                ApplyBossSpecialDamage(boss, 30, player.Position, 1.15f);
            }
        }
        // 3A. Hyperion SINGULARITY PLASMA NOVA: Colossal expanding 3D violet/cyan nova dome!
        else if (bossActiveSpecialMission == 3 && bossActiveSpecialSlot == 0 && !bossShockwaveHitDone)
        {
            float novaR = 40f + p * 540f;
            float d = Vector3.Distance(player.Position, bossSpecialStartPos);
            if (MathF.Abs(d - novaR) < 44f)
            {
                bossShockwaveHitDone = true;
                audio?.PlayExplosion(player.Position);
                ApplyBossSpecialDamage(boss, 32, player.Position, 1.2f);
            }
        }
        // 3B. Hyperion ORBITAL JUDGEMENT BEAMS: 4 massive vertical plasma pillars burn player on contact!
        else if (bossActiveSpecialMission == 3 && bossActiveSpecialSlot == 1 && p < 0.85f && bossHazardTickCooldown <= 0f)
        {
            for (int k = 0; k < 4; k++)
            {
                float dx = player.Position.X - bossSpecialPillars[k].X;
                float dz = player.Position.Z - bossSpecialPillars[k].Z;
                if (dx * dx + dz * dz < 56f * 56f)
                {
                    bossHazardTickCooldown = 0.30f;
                    ApplyBossSpecialDamage(boss, 20, player.Position, 1.0f);
                    break;
                }
            }
        }
    }

    private void UpdateCampaignBossAI(Aircraft boss, float delta)
    {
        CampaignMission mission = CurrentMission;
        if (bossPhaseBannerRemaining > 0f)
            bossPhaseBannerRemaining = Math.Max(0f, bossPhaseBannerRemaining - delta);
        if (bossActiveSpecialTimer > 0f)
            bossActiveSpecialTimer = Math.Max(0f, bossActiveSpecialTimer - delta);
        UpdateBossSpecialHazards(boss, delta);

        // 3-Phase Boss Transitions (66% -> Phase II, 33% -> Phase III)
        float hpRatio = boss.Hull / (float)Math.Max(1, boss.MaxHull);
        if (bossCombatPhase == 1 && hpRatio <= 0.66f)
            TriggerBossPhaseTransition(boss, 2, $"FASE II  //  {mission.BossName} SOBRECARGA");
        else if (bossCombatPhase == 2 && hpRatio <= 0.33f)
            TriggerBossPhaseTransition(boss, 3, $"FASE III  //  SOBRECARGA CRITICA");

        Vector3 offset = player.Position - boss.Position;
        float dist = offset.Length();
        float orbitStandOff = 270f + mission.BossScale * 26f;
        Vector3 desired = dist > orbitStandOff
            ? offset / Math.Max(0.1f, dist)
            : Vector3.Normalize(Vector3.Cross(offset, Vector3.Up) + Vector3.Up * 0.14f);

        float desiredYaw = MathF.Atan2(desired.X, -desired.Z);
        float desiredPitch = MathF.Asin(MathHelper.Clamp(desired.Y, -0.45f, 0.45f));
        float yawErr = MathHelper.WrapAngle(desiredYaw - boss.Yaw);
        boss.Roll = MathHelper.Lerp(boss.Roll, MathHelper.Clamp(-yawErr * 0.50f, -0.34f, 0.34f), 1f - MathF.Exp(-1.2f * delta));
        boss.Yaw = MathHelper.WrapAngle(boss.Yaw + (-MathF.Sin(boss.Roll) * 0.65f + yawErr * 0.25f) * delta);
        boss.Pitch = MathHelper.Lerp(boss.Pitch, desiredPitch, 1f - MathF.Exp(-0.7f * delta));

        Vector3 fwd = Forward(boss.Yaw, boss.Pitch);
        float phaseSpeedMul = bossCombatPhase == 3 ? 1.24f : (bossCombatPhase == 2 ? 1.12f : 1f);
        boss.Airspeed = mission.BossSpeed * phaseSpeedMul * (dist > 780f ? 1.32f : 1f);
        boss.Velocity = fwd * boss.Airspeed;
        Vector3 nextPos = boss.Position + boss.Velocity * delta;
        Vector3 vel = boss.Velocity;
        float colR = 7.2f * mission.BossScale;
        if (!IsSpaceMap && !IsSnowMap) battlefield.ResolveFlightCollision(ref nextPos, ref vel, colR);
        boss.Position = nextPos;
        boss.Velocity = vel;
        boss.Position = new Vector3(
            MathHelper.Clamp(boss.Position.X, -2200f, 2200f),
            MathHelper.Clamp(boss.Position.Y, 340f, 1120f),
            MathHelper.Clamp(boss.Position.Z, -2200f, 2200f));

        if (!player.Alive || dist > 1380f)
            return;

        Vector3 toPlayer = Vector3.Normalize(player.Position - boss.Position);
        float aimDot = Vector3.Dot(fwd, toPlayer);

        // Telegraphed Multi-Special Attack State Machine (Active in ALL 3 Phases!)
        if (bossSpecialCharge > 0f)
        {
            bossSpecialCharge += delta;
            if (bossSpecialCharge >= 1.45f)
            {
                bossSpecialCharge = 0f;
                bossSpecialCooldown = bossCombatPhase == 3 ? 5.2f : (bossCombatPhase == 2 ? 6.8f : 8.8f);
                ExecuteBossSpecialAttack(boss);
            }
        }
        else
        {
            bossSpecialCooldown -= delta;
            if (bossSpecialCooldown <= 0f)
            {
                PrepareBossSpecialTelegraph(boss);
                bossSpecialCharge = 0.01f;
                audio?.PlayBossWarning();
            }
        }

        // Orbiting Defense Drones suppressing fire (Phase 2 & Phase 3)
        if (bossCombatPhase >= 2 && dist < 960f)
        {
            bossDroneFireCooldown -= delta;
            if (bossDroneFireCooldown <= 0f)
            {
                bossDroneFireCooldown = bossCombatPhase == 3 ? 1.35f : 2.15f;
                int drones = mission.BossDroneCount;
                int firingCount = bossCombatPhase == 3 ? 3 : 2;
                for (int k = 0; k < firingCount; k++)
                {
                    int dIdx = ((int)(elapsed * 3f) + k * 2) % drones;
                    Vector3 dPos = GetBossOrbitDronePosition(boss, dIdx, drones);
                    Vector3 dAim = Vector3.Normalize(player.Position - dPos);
                    shots.Add(new FlightShot(boss, dPos, dAim, 210f, 760f, mission.BossAccent, 9));
                }
                audio?.PlayEnemyShot(boss.Position);
            }
        }

        // Main Boss Plasma Spread Cannon
        boss.FireCooldown -= delta;
        if (aimDot > 0.65f && boss.FireCooldown <= 0f)
        {
            boss.FireCooldown = bossCombatPhase == 3 ? 0.92f : (bossCombatPhase == 2 ? 1.15f : 1.42f);
            Vector3 up = ShipUp(boss.Yaw, boss.Pitch, boss.Roll);
            Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, up));
            int burst = mission.BossCannonBurst + (bossCombatPhase == 3 ? 2 : (bossCombatPhase == 2 ? 1 : 0));
            for (int b = 0; b < burst; b++)
            {
                float spread = burst == 1 ? 0f : (b - (burst - 1) * 0.5f) * 0.042f;
                Vector3 dir = Vector3.Normalize(toPlayer + right * spread);
                Vector3 muzzle = boss.Position + fwd * (6.2f * mission.BossScale) + right * (spread * 240f);
                shots.Add(new FlightShot(boss, muzzle, dir, 230f, 920f, mission.BossAccent, 14 + mission.Number * 2));
            }
            audio?.PlayEnemyShot(boss.Position);
        }

        // Boss Homing Missile Salvo
        boss.MissileCooldown -= delta;
        if (dist > 260f && dist < 1100f && aimDot > 0.52f && boss.MissileCooldown <= 0f)
        {
            boss.MissileCooldown = bossCombatPhase == 3 ? 7.5f : 11.2f;
            Vector3 up = ShipUp(boss.Yaw, boss.Pitch, boss.Roll);
            Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, up));
            int salvo = mission.BossMissileSalvo + (bossCombatPhase == 3 ? 1 : 0);
            for (int m = 0; m < salvo; m++)
            {
                float lat = (m - (salvo - 1) * 0.5f) * 24f;
                missiles.Add(new GuidedMissile(boss,
                    boss.Position + fwd * (5f * mission.BossScale) + right * lat,
                    toPlayer, player));
            }
            audio?.PlayMissileLaunch(boss.Position);
        }
    }

    private void EnsureBossDroneBuffer()
    {
        int missionNum = CurrentMission.Number;
        if (bossDroneBuffer is not null && bossDroneMission == missionNum)
            return;

        var vertices = new List<VertexPositionColor>(768);
        Color shellColor = Color.Lerp(Rgb(74, 84, 98), CurrentMission.BossColor, 0.28f);
        AddEscortDroneBody(vertices, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            2.35f, shellColor, CurrentMission.BossAccent);
        bossDroneBuffer?.Dispose();
        bossDroneVertexCount = vertices.Count;
        bossDroneBuffer = CreateVertexBuffer(vertices.ToArray());
        bossDroneMission = missionNum;
    }

    private void DrawBossVisualEffects()
    {
        if (currentGameMode != GameMode.Campaign || activeBoss is not { Alive: true })
            return;

        CampaignMission mission = CurrentMission;
        List<VertexPositionColor> glowVerts = dynamicVertices;
        List<VertexPositionColor> smokeVerts = dynamicVerticesB;
        List<VertexPositionColor> solidDroneVerts = dynamicVerticesC;
        glowVerts.Clear();
        smokeVerts.Clear();
        solidDroneVerts.Clear();

        Vector3 bossPos = activeBoss.Position;
        Vector3 bossFwd = Forward(activeBoss.Yaw, activeBoss.Pitch);
        Vector3 bossUp = ShipUp(activeBoss.Yaw, activeBoss.Pitch, activeBoss.Roll);
        Vector3 bossRight = Vector3.Normalize(Vector3.Cross(bossFwd, bossUp));
        float sc = mission.BossScale;
        Color col = mission.BossColor;
        Color acc = mission.BossAccent;
        float pulse = 0.85f + 0.15f * MathF.Sin(elapsed * 16f);

        Vector3 toCam = cameraPosition - bossPos;
        if (toCam.LengthSquared() < 0.001f) toCam = Vector3.UnitZ;
        else toCam.Normalize();
        Vector3 camR = Vector3.Cross(Vector3.Up, toCam);
        if (camR.LengthSquared() < 0.001f) camR = Vector3.UnitX;
        else camR.Normalize();
        Vector3 camU = Vector3.Normalize(Vector3.Cross(toCam, camR));

        // 1. Bespoke Cinematic Boss Entrance VFX (Valkyrie Rift, Goliath Blizzard Scanner, Hyperion Singularity Pillar!)
        if (campaignPhase == CampaignPhase.BossIntroCinematic)
        {
            float t = campaignCinematicTime;
            if (mission.Number == 1)
            {
                // IRON VALKYRIE: Massive 125m Hyperspace Dimensional Tear + Crackling Lightning + Sonic Boom Rings!
                Vector3 portalPos = bossEntranceTargetPos - bossFwd * 95f;
                float open = SmoothStep01(t / 1.35f) * (1f - SmoothStep01((t - 2.45f) / 1.25f));
                if (open > 0.02f)
                {
                    float portalR = 112f * open;
                    AddGlowDisc(glowVerts, portalPos, bossRight, bossUp, portalR * 1.55f, portalR * 1.55f,
                        Rgba(96, 238, 255, (byte)(195f * open)), Rgba(col.R, col.G, col.B, 0), 32);
                    AddGlowDisc(glowVerts, portalPos, bossRight, bossUp, portalR * 0.72f, portalR * 0.72f,
                        Rgba(255, 250, 224, (byte)(245f * open)), Rgba(acc.R, acc.G, acc.B, 0), 32);
                    for (int r = 0; r < 5; r++)
                    {
                        float rp = ((elapsed * 2.1f + r * 0.2f) % 1f);
                        float rad = MathHelper.Lerp(portalR * 1.75f, 12f, rp);
                        byte ra = (byte)(235f * open * MathF.Sin(rp * MathF.PI));
                        AddCrashRing(glowVerts, portalPos + bossFwd * (rp * 65f), bossRight, bossUp,
                            rad, 7.8f, r % 2 == 0 ? Rgba(96, 240, 255, ra) : Rgba(acc.R, acc.G, acc.B, ra));
                    }
                    // Crackling dimensional lightning arcs around the opening rift
                    for (int li = 0; li < 6; li++)
                    {
                        float a = elapsed * 4.5f + li * 1.047f;
                        Vector3 edge = portalPos + (bossRight * MathF.Cos(a) + bossUp * MathF.Sin(a)) * (portalR * 1.25f);
                        Vector3 mid = Vector3.Lerp(portalPos, edge, 0.5f) + bossFwd * (MathF.Sin(elapsed * 24f + li) * 28f);
                        AddSoftBeam(glowVerts, portalPos, mid, camU, 4.2f * open, 7.5f * open,
                            Rgba(255, 252, 220, (byte)(230f * open)), Rgba(96, 238, 255, 0));
                        AddSoftBeam(glowVerts, mid, edge, camU, 3.2f * open, 6.0f * open,
                            Rgba(96, 238, 255, (byte)(210f * open)), Rgba(col.R, col.G, col.B, 0));
                    }
                }
                if (t >= 1.55f && t < 3.15f)
                {
                    float streakFade = 1f - (t - 1.55f) / 1.60f;
                    AddSoftBeam(glowVerts, bossPos - bossFwd * 520f, bossPos, bossUp,
                        10f * streakFade, 42f * streakFade,
                        Rgba(255, 248, 208, (byte)(245f * streakFade)), Rgba(col.R, col.G, col.B, 0));
                    AddSoftBeam(glowVerts, bossPos - bossFwd * 520f, bossPos, bossRight,
                        10f * streakFade, 42f * streakFade,
                        Rgba(120, 244, 255, (byte)(230f * streakFade)), Rgba(col.R, col.G, col.B, 0));
                    // 4 expanding sonic boom rings as Valkyrie rips out of hyperspace!
                    for (int sb = 0; sb < 4; sb++)
                    {
                        float sp = MathHelper.Clamp((t - 1.55f - sb * 0.14f) / 0.85f, 0f, 1f);
                        if (sp <= 0.01f) continue;
                        AddCrashRing(glowVerts, portalPos + bossFwd * (sb * 48f), bossRight, bossUp,
                            35f + sp * 180f, 8.5f * (1f - sp), Rgba(acc.R, acc.G, acc.B, (byte)(240f * (1f - sp))));
                    }
                }
            }
            else if (mission.Number == 2)
            {
                // GOLIATH DREADNOUGHT: Sweeping Crimson Scanner Beams + Fiery Warning Artillery Flares!
                float sweep = MathF.Sin(t * 2.8f) * 160f;
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 lens = bossPos + bossRight * (side * 4.8f * sc) - bossUp * (1.8f * sc);
                    Vector3 target = lens + bossFwd * 240f + bossRight * (side * 80f + sweep) + Vector3.Down * 420f;
                    AddSoftBeam(glowVerts, lens, target, camR, 8f, 34f,
                        Rgba(255, 78, 56, 185), Rgba(255, 42, 24, 0));
                    AddGlowDisc(glowVerts, lens, camR, camU, 26f, 26f,
                        Rgba(255, 224, 140, 240), Rgba(255, 62, 42, 0), 20);
                }
                // Fiery red shock rings pulsing around the Dreadnought as it descends through the blizzard
                for (int r = 0; r < 3; r++)
                {
                    float rp = ((t * 0.9f + r * 0.33f) % 1f);
                    AddCrashRing(glowVerts, bossPos, Vector3.UnitX, Vector3.UnitZ,
                        45f + rp * 240f, 9f * (1f - rp), Rgba(col.R, col.G, col.B, (byte)(210f * (1f - rp))));
                }
            }
            else
            {
                // HYPERION APEX: Colossal 130m Cosmic Singularity Pillar + 8 Ascending Energy Rings!
                float beamAlpha = 1f - SmoothStep01((t - 3.35f) / 1.25f);
                if (beamAlpha > 0.02f)
                {
                    Vector3 skyTop = new(bossPos.X, bossPos.Y + 1650f, bossPos.Z);
                    Vector3 groundBot = new(bossPos.X, bossPos.Y - 950f, bossPos.Z);
                    AddSoftBeam(glowVerts, groundBot, skyTop, camR, 68f * beamAlpha, 92f * beamAlpha,
                        Rgba(col.R, col.G, col.B, (byte)(185f * beamAlpha)), Rgba(col.R, col.G, col.B, 0));
                    AddSoftBeam(glowVerts, groundBot, skyTop, camR, 26f * beamAlpha, 38f * beamAlpha,
                        Rgba(255, 248, 255, (byte)(240f * beamAlpha)), Rgba(acc.R, acc.G, acc.B, (byte)(155f * beamAlpha)));
                    for (int r = 0; r < 8; r++)
                    {
                        float rp = ((t * 1.35f + r * 0.125f) % 1f);
                        Vector3 ringPos = new(bossPos.X, bossPos.Y - 420f + rp * 860f, bossPos.Z);
                        byte ra = (byte)(235f * beamAlpha * MathF.Sin(rp * MathF.PI));
                        AddCrashRing(glowVerts, ringPos, Vector3.UnitX, Vector3.UnitZ,
                            75f + MathF.Sin(rp * MathF.PI) * 95f, 10f,
                            r % 2 == 0 ? Rgba(acc.R, acc.G, acc.B, ra) : Rgba(col.R, col.G, col.B, ra));
                    }
                }
            }
        }

        // 2. Orbiting Boss Defense Drones (full 3D shaded multi-rotor combat drones!)
        EnsureBossDroneBuffer();
        int droneCount = mission.BossDroneCount;
        const float droneScale = 2.35f;
        Color bladeMetal = Rgb(206, 214, 224);
        RasterizerState prevDroneRast = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(bossDroneBuffer);

        for (int d = 0; d < droneCount; d++)
        {
            Vector3 dPos = GetBossOrbitDronePosition(activeBoss, d, droneCount);
            Vector3 dFwd = player.Position - dPos;
            if (dFwd.LengthSquared() < 0.001f) dFwd = bossFwd;
            else dFwd.Normalize();
            Vector3 dRight = Vector3.Cross(dFwd, Vector3.Up);
            if (dRight.LengthSquared() < 0.001f) dRight = bossRight;
            else dRight.Normalize();
            Vector3 dUp = Vector3.Normalize(Vector3.Cross(dRight, dFwd));

            // Draw full 3D sculpted shaded drone chassis
            Matrix dWorld = new(
                dRight.X, dRight.Y, dRight.Z, 0f,
                dUp.X, dUp.Y, dUp.Z, 0f,
                dFwd.X, dFwd.Y, dFwd.Z, 0f,
                dPos.X, dPos.Y, dPos.Z, 1f);
            effect.World = dWorld;
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, bossDroneVertexCount / 3);
            }

            // 4 high-speed spinning rotor blades on the drone's arms
            float rotorBase = elapsed * 24f + d * 1.35f;
            foreach (Vector3 offset in DroneRotorOffsets)
            {
                Vector3 rotorCenter = dPos + (dRight * offset.X + dUp * 0.02f + dFwd * offset.Z) * droneScale;
                float spin = rotorBase + MathF.Atan2(offset.Z, offset.X);
                Vector3 bladeAxis = dRight * MathF.Cos(spin) + dFwd * MathF.Sin(spin);
                Vector3 bladeSide = dRight * -MathF.Sin(spin) + dFwd * MathF.Cos(spin);
                Vector3 bladeCenter = rotorCenter + dUp * (0.17f * droneScale);
                AddBeam(solidDroneVerts,
                    bladeCenter - bladeAxis * (0.46f * droneScale),
                    bladeCenter + bladeAxis * (0.46f * droneScale),
                    bladeSide, 0.06f * droneScale, bladeMetal);
                AddBeam(solidDroneVerts,
                    bladeCenter - bladeSide * (0.36f * droneScale),
                    bladeCenter + bladeSide * (0.36f * droneScale),
                    bladeAxis, 0.05f * droneScale, acc);
            }

            // Glowing forward plasma sensor eye & Phase 2/3 energy tether to Boss core
            AddGlowDisc(glowVerts, dPos + dFwd * (0.85f * droneScale), camR, camU,
                2.8f * pulse, 2.8f * pulse,
                Rgba(acc.R, acc.G, acc.B, 215), Rgba(col.R, col.G, col.B, 0), 18);
            if (bossCombatPhase >= 2)
            {
                AddSoftBeam(glowVerts, bossPos, dPos, camU, 0.35f, 0.90f,
                    Rgba(acc.R, acc.G, acc.B, 92), Rgba(col.R, col.G, col.B, 0));
            }
        }
        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.RasterizerState = prevDroneRast;

        // 3. Telegraphed Charge-Up & Live 3D Animated Special Attack VFX!
        if (bossSpecialCharge > 0f)
        {
            float chargeFrac = MathHelper.Clamp(bossSpecialCharge / 1.45f, 0f, 1f);
            float chargeR = (18f + chargeFrac * 46f) * (sc * 0.22f);
            Vector3 nosePos = bossPos + bossFwd * (6.2f * sc);

            // Core charge sphere + contracting energy rings
            AddGlowDisc(glowVerts, nosePos, camR, camU, chargeR, chargeR,
                Rgba(255, 252, 228, (byte)(245f * chargeFrac)), Rgba(col.R, col.G, col.B, 0), 28);
            for (int ri = 0; ri < 2; ri++)
            {
                float rp = (chargeFrac + ri * 0.5f) % 1f;
                AddCrashRing(glowVerts, bossPos, camR, camU,
                    MathHelper.Lerp(chargeR * 3.1f, chargeR * 0.55f, rp), 4.8f,
                    Rgba(acc.R, acc.G, acc.B, (byte)(235f * chargeFrac)));
            }

            // Attack-specific telegraph animations!
            if (mission.Number == 1 && bossSpecialSlot == 1)
            {
                // Hyper-Lance Railbeam: glowing targeting laser sightline locking onto player!
                Vector3 aimDir = Vector3.Normalize(player.Position - nosePos);
                float laserW = 1.1f + chargeFrac * 2.8f;
                AddSoftBeam(glowVerts, nosePos, nosePos + aimDir * 1200f, camU, laserW, laserW * 1.4f,
                    Rgba(255, 235, 140, (byte)(190f * chargeFrac)), Rgba(col.R, col.G, col.B, 0));
            }
            else if (mission.Number == 1 && bossSpecialSlot == 0)
            {
                // Warp Blink Strike: spinning hyperspace portal opening around Valkyrie
                float pr = 42f * chargeFrac;
                AddCrashRing(glowVerts, bossPos, bossRight, bossUp, pr, 5.5f, Rgba(92, 240, 255, (byte)(220f * chargeFrac)));
                AddCrashRing(glowVerts, bossPos, bossRight, bossUp, pr * 0.65f, 3.8f, Rgba(255, 210, 100, (byte)(230f * chargeFrac)));
            }
            else if (mission.Number == 2 && bossSpecialSlot == 1)
            {
                // Broadsides Artillery Wall: twin wing plasma spheres charging!
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 wingPos = bossPos + bossRight * (side * 5.6f * sc);
                    AddGlowDisc(glowVerts, wingPos, camR, camU, chargeR * 1.15f, chargeR * 1.15f,
                        Rgba(255, 224, 120, (byte)(235f * chargeFrac)), Rgba(col.R, col.G, col.B, 0), 24);
                }
            }
            else if (mission.Number == 3 && bossSpecialSlot == 1)
            {
                // Orbital Judgement Beams: 3 vertical warning laser columns locking strike zones!
                for (int k = 0; k < 4; k++)
                {
                    Vector3 p = bossSpecialPillars[k];
                    Vector3 top = new(p.X, p.Y + 1400f, p.Z);
                    Vector3 bot = new(p.X, 40f, p.Z);
                    AddSoftBeam(glowVerts, bot, top, camR, 4.5f + chargeFrac * 6f, 6.5f + chargeFrac * 8f,
                        Rgba(acc.R, acc.G, acc.B, (byte)(165f * chargeFrac)), Rgba(col.R, col.G, col.B, 0));
                    AddCrashRing(glowVerts, p, Vector3.UnitX, Vector3.UnitZ,
                        MathHelper.Lerp(68f, 18f, chargeFrac), 4.2f, Rgba(255, 110, 255, (byte)(220f * chargeFrac)));
                }
            }
        }

        if (bossActiveSpecialTimer > 0f)
        {
            float p = 1f - MathHelper.Clamp(bossActiveSpecialTimer / MathF.Max(0.1f, bossActiveSpecialDuration), 0f, 1f);
            float fade = 1f - SmoothStep01((p - 0.55f) / 0.45f);
            byte aCore = (byte)(245f * fade);
            byte aOuter = (byte)(185f * fade);
            // M1 Valkyrie: Dimensional Rift Sky Lightning Slashes during specials!
            if (bossActiveSpecialMission == 1)
            {
                for (int li = 0; li < 4; li++)
                {
                    float ang = elapsed * 1.4f + li * 1.57f;
                    Vector3 skyTop = player.Position + new Vector3(MathF.Cos(ang) * 480f, 520f, MathF.Sin(ang) * 480f);
                    Vector3 skyMid = skyTop + new Vector3(MathF.Sin(elapsed * 18f + li) * 90f, -240f, MathF.Cos(elapsed * 15f + li) * 90f);
                    Vector3 skyBot = skyMid + new Vector3(-MathF.Sin(elapsed * 22f + li) * 80f, -260f, 45f);
                    AddSoftBeam(glowVerts, skyTop, skyMid, camR, 6.5f * fade, 11f * fade,
                        Rgba(160, 248, 255, aCore), Rgba(42, 180, 255, 0));
                    AddSoftBeam(glowVerts, skyMid, skyBot, camR, 5.5f * fade, 9f * fade,
                        Rgba(255, 244, 188, aCore), Rgba(255, 140, 48, 0));
                }
            }
            // M2 Goliath Broadsides: Render glowing lethal sky-flak airburst mines ahead of player!
            if (bossActiveSpecialMission == 2 && bossActiveSpecialSlot == 1)
            {
                for (int k = 0; k < 6; k++)
                {
                    if (bossFlakMineDetonated[k]) continue;
                    Vector3 mp = bossFlakMines[k];
                    float mpulse = 0.85f + 0.25f * MathF.Sin(elapsed * 28f + k);
                    AddGlowDisc(glowVerts, mp, camR, camU, 42f * mpulse * fade, 42f * mpulse * fade,
                        Rgba(255, 198, 92, aCore), Rgba(255, 42, 24, 0), 24);
                    AddCrashRing(glowVerts, mp, camR, camU, 48f * mpulse, 5.5f * fade, Rgba(255, 76, 48, aCore));
                }
            }


            if (bossActiveSpecialMission == 1 && bossActiveSpecialSlot == 0)
            {
                // WARP BLINK STRIKE: Twin hyperspace rift portals + blazing warp tunnel streak!
                float portalR = 92f * (0.65f + 0.55f * MathF.Sin(p * MathF.PI));
                AddGlowDisc(glowVerts, bossSpecialStartPos, camR, camU, portalR, portalR,
                    Rgba(96, 238, 255, aOuter), Rgba(col.R, col.G, col.B, 0), 28);
                AddCrashRing(glowVerts, bossSpecialStartPos, camR, camU, portalR * 1.2f, 5.2f, Rgba(acc.R, acc.G, acc.B, aCore));
                AddGlowDisc(glowVerts, bossSpecialEndPos, camR, camU, portalR * 1.1f, portalR * 1.1f,
                    Rgba(255, 238, 160, aCore), Rgba(col.R, col.G, col.B, 0), 28);
                AddCrashRing(glowVerts, bossSpecialEndPos, camR, camU, portalR * 1.35f, 5.8f, Rgba(96, 238, 255, aCore));
                AddSoftBeam(glowVerts, bossSpecialStartPos, bossSpecialEndPos, camU, 16f * fade, 24f * fade,
                    Rgba(120, 245, 255, aOuter), Rgba(col.R, col.G, col.B, 0));
                AddSoftBeam(glowVerts, bossSpecialStartPos, bossSpecialEndPos, camU, 6f * fade, 9f * fade,
                    Rgba(255, 252, 220, aCore), Rgba(acc.R, acc.G, acc.B, 0));
            }
            else if (bossActiveSpecialMission == 1 && bossActiveSpecialSlot == 1)
            {
                // HYPER-LANCE RAILBEAM: Sustained giant plasma railgun beam + 5 traveling energy helix rings!
                Vector3 bStart = bossSpecialStartPos;
                Vector3 bEnd = bossSpecialEndPos;
                Vector3 bDir = Vector3.Normalize(bEnd - bStart);
                Vector3 bRight = Vector3.Cross(bDir, Vector3.Up);
                if (bRight.LengthSquared() < 0.001f) bRight = Vector3.UnitX;
                else bRight.Normalize();
                Vector3 bUp = Vector3.Normalize(Vector3.Cross(bRight, bDir));

                AddSoftBeam(glowVerts, bStart, bEnd, camU, 46f * fade, 62f * fade,
                    Rgba(col.R, col.G, col.B, aOuter), Rgba(col.R, col.G, col.B, 0));
                AddSoftBeam(glowVerts, bStart, bEnd, camU, 20f * fade, 28f * fade,
                    Rgba(255, 252, 224, aCore), Rgba(acc.R, acc.G, acc.B, 0));
                AddGlowDisc(glowVerts, bStart, camR, camU, 72f * fade, 72f * fade,
                    Rgba(255, 250, 215, aCore), Rgba(col.R, col.G, col.B, 0), 32);
                for (int ri = 0; ri < 10; ri++)
                {
                    float frac = ((p * 2.6f + ri * 0.1f) % 1f);
                    Vector3 rPos = Vector3.Lerp(bStart, bEnd, frac);
                    AddCrashRing(glowVerts, rPos, bRight, bUp, 22f + frac * 34f, 6.2f * fade,
                        ri % 2 == 0 ? Rgba(acc.R, acc.G, acc.B, aCore) : Rgba(120, 245, 255, aCore));
                }
            }
            else if (bossActiveSpecialMission == 1 && bossActiveSpecialSlot == 2)
            {
                // ORBITAL BLADE VOLLEY: Expanding golden crescent shockwave + luminous drone ring!
                float shockR = (28f + p * 380f);
                AddCrashRing(glowVerts, bossPos, bossRight, bossFwd, shockR, 7.2f * fade, Rgba(acc.R, acc.G, acc.B, aCore));
                AddCrashRing(glowVerts, bossPos, bossRight, bossUp, shockR * 0.85f, 5.4f * fade, Rgba(col.R, col.G, col.B, aOuter));
            }
            else if (bossActiveSpecialMission == 2 && bossActiveSpecialSlot == 0)
            {
                // MISSILE STORM BARRAGE: Fiery dorsal launch plumes & shock rings along Goliath's deck!
                for (int k = -2; k <= 2; k++)
                {
                    Vector3 pod = bossPos + bossRight * (k * 22f) + Vector3.Up * 18f;
                    AddGlowDisc(glowVerts, pod, camR, camU, 18f * fade, 18f * fade,
                        Rgba(255, 196, 86, aCore), Rgba(255, 68, 32, 0), 20);
                }
                AddCrashRing(glowVerts, bossPos + Vector3.Up * 18f, bossRight, bossFwd, 30f + p * 140f, 6.0f * fade, Rgba(acc.R, acc.G, acc.B, aOuter));
            }
            else if (bossActiveSpecialMission == 2 && bossActiveSpecialSlot == 1)
            {
                // BROADSIDES ARTILLERY WALL: Twin flank muzzle blasts & expanding shock rings!
                foreach (float side in new[] { -1f, 1f })
                {
                    Vector3 wing = bossPos + bossRight * (side * 5.6f * sc);
                    AddGlowDisc(glowVerts, wing, camR, camU, 34f * fade, 34f * fade,
                        Rgba(255, 224, 128, aCore), Rgba(col.R, col.G, col.B, 0), 24);
                    AddCrashRing(glowVerts, wing, bossFwd, bossUp, 18f + p * 120f, 5.5f * fade, Rgba(acc.R, acc.G, acc.B, aCore));
                }
            }
            else if (bossActiveSpecialMission == 2 && bossActiveSpecialSlot == 2)
            {
                // EMP SHOCKWAVE DOME: Colossal 6-ring glowing 3D crimson/gold energy sphere!
                float domeR = 35f + p * 520f;
                byte dCore = (byte)(248f * (1f - p * 0.72f));
                AddGlowDisc(glowVerts, bossSpecialStartPos, camR, camU, domeR * 0.42f, domeR * 0.42f,
                    Rgba(255, 210, 120, dCore), Rgba(col.R, col.G, col.B, 0), 32);
                AddCrashRing(glowVerts, bossSpecialStartPos, Vector3.UnitX, Vector3.UnitZ, domeR, 18f * fade, Rgba(col.R, col.G, col.B, dCore));
                AddCrashRing(glowVerts, bossSpecialStartPos, bossRight, bossUp, domeR, 16f * fade, Rgba(acc.R, acc.G, acc.B, dCore));
                AddCrashRing(glowVerts, bossSpecialStartPos, bossFwd, bossUp, domeR * 0.96f, 15f * fade, Rgba(255, 235, 165, dCore));
                AddCrashRing(glowVerts, bossSpecialStartPos + Vector3.Up * (domeR * 0.48f), Vector3.UnitX, Vector3.UnitZ, domeR * 0.87f, 12f * fade, Rgba(acc.R, acc.G, acc.B, aOuter));
                AddCrashRing(glowVerts, bossSpecialStartPos - Vector3.Up * (domeR * 0.48f), Vector3.UnitX, Vector3.UnitZ, domeR * 0.87f, 12f * fade, Rgba(acc.R, acc.G, acc.B, aOuter));
                AddCrashRing(glowVerts, bossSpecialStartPos, camR, camU, domeR, 14f * fade, Rgba(255, 92, 62, dCore));
            }
            else if (bossActiveSpecialMission == 3 && bossActiveSpecialSlot == 0)
            {
                // SINGULARITY PLASMA NOVA: Colossal 6-ring glowing 3D violet/cyan nova sphere!
                float r1 = 40f + p * 540f;
                AddGlowDisc(glowVerts, bossSpecialStartPos, camR, camU, 130f * fade, 130f * fade,
                    Rgba(255, 242, 255, aCore), Rgba(col.R, col.G, col.B, 0), 32);
                AddCrashRing(glowVerts, bossSpecialStartPos, Vector3.UnitX, Vector3.UnitZ, r1, 19f * fade, Rgba(acc.R, acc.G, acc.B, aCore));
                AddCrashRing(glowVerts, bossSpecialStartPos, bossRight, bossUp, r1, 17f * fade, Rgba(col.R, col.G, col.B, aCore));
                AddCrashRing(glowVerts, bossSpecialStartPos, bossFwd, bossUp, r1 * 0.96f, 16f * fade, Rgba(255, 224, 255, aCore));
                AddCrashRing(glowVerts, bossSpecialStartPos + Vector3.Up * (r1 * 0.50f), Vector3.UnitX, Vector3.UnitZ, r1 * 0.86f, 13f * fade, Rgba(acc.R, acc.G, acc.B, aOuter));
                AddCrashRing(glowVerts, bossSpecialStartPos - Vector3.Up * (r1 * 0.50f), Vector3.UnitX, Vector3.UnitZ, r1 * 0.86f, 13f * fade, Rgba(acc.R, acc.G, acc.B, aOuter));
                AddCrashRing(glowVerts, bossSpecialStartPos, camR, camU, r1, 14f * fade, Rgba(col.R, col.G, col.B, aCore));
            }
            else if (bossActiveSpecialMission == 3 && bossActiveSpecialSlot == 1)
            {
                // ORBITAL JUDGEMENT BEAMS: 3 blinding sky-to-ground orbital plasma columns + expanding shock rings!
                for (int k = 0; k < 4; k++)
                {
                    Vector3 pillar = bossSpecialPillars[k];
                    Vector3 top = new(pillar.X, pillar.Y + 1500f, pillar.Z);
                    Vector3 bot = new(pillar.X, 40f, pillar.Z);
                    AddSoftBeam(glowVerts, bot, top, camR, 58f * fade, 74f * fade,
                        Rgba(col.R, col.G, col.B, aOuter), Rgba(col.R, col.G, col.B, 0));
                    AddSoftBeam(glowVerts, bot, top, camR, 26f * fade, 34f * fade,
                        Rgba(255, 248, 255, aCore), Rgba(acc.R, acc.G, acc.B, 0));
                    AddCrashRing(glowVerts, pillar, Vector3.UnitX, Vector3.UnitZ, 26f + p * 185f, 8.5f * fade,
                        Rgba(acc.R, acc.G, acc.B, aCore));
                }
            }
            else if (bossActiveSpecialMission == 3 && bossActiveSpecialSlot == 2)
            {
                // GRAVITY VORTEX SWARM: Spinning overdrive vortex rings + glowing web connecting all 10 drones!
                float spinA = elapsed * 5.2f;
                Vector3 vx = Vector3.Normalize(bossRight * MathF.Cos(spinA) + bossUp * MathF.Sin(spinA));
                Vector3 vy = Vector3.Normalize(Vector3.Cross(vx, bossFwd));
                AddCrashRing(glowVerts, bossPos, vx, vy, (12f + p * 14f) * sc, 9.5f * fade, Rgba(acc.R, acc.G, acc.B, aCore));
                AddCrashRing(glowVerts, bossPos, vy, bossFwd, (14f + p * 10f) * sc, 8.0f * fade, Rgba(col.R, col.G, col.B, aOuter));
                for (int d = 0; d < droneCount; d++)
                {
                    Vector3 p1 = GetBossOrbitDronePosition(activeBoss, d, droneCount);
                    Vector3 p2 = GetBossOrbitDronePosition(activeBoss, (d + 1) % droneCount, droneCount);
                    AddSoftBeam(glowVerts, p1, p2, camU, 1.4f * fade, 2.2f * fade,
                        Rgba(acc.R, acc.G, acc.B, aCore), Rgba(col.R, col.G, col.B, 0));
                }
            }
        }

        // 4. Monumental Live Boss Thrusters & Signature Energy Cores
        if (mission.Number == 1)
        {
            foreach (float s in new[] { -1f, 1f })
            foreach (float ex in new[] { 1.35f, 2.75f })
            {
                Vector3 noz = bossPos + bossRight * (s * ex * sc) - bossFwd * (5.6f * sc);
                ShipMesh.AddFlameShell(glowVerts, noz, -bossFwd, bossRight, bossUp,
                    46f * pulse, 3.8f * pulse, new Color(col.R, col.G, col.B, (byte)180), elapsed + ex, 14, 5);
                ShipMesh.AddFlameShell(glowVerts, noz, -bossFwd, bossRight, bossUp,
                    26f * pulse, 1.9f * pulse, new Color(255, 248, 210, 245), elapsed * 1.4f + ex, 14, 5);
            }
        }
        else if (mission.Number == 2)
        {
            foreach (float s in new[] { -1f, 1f })
            foreach (float ex in new[] { 1.6f, 3.8f, 6.2f })
            {
                Vector3 noz = bossPos + bossRight * (s * ex * sc) - bossFwd * (6.4f * sc);
                ShipMesh.AddFlameShell(glowVerts, noz, -bossFwd, bossRight, bossUp,
                    62f * pulse, 6.0f * pulse, new Color(col.R, col.G, col.B, (byte)170), elapsed + ex, 14, 5);
                ShipMesh.AddFlameShell(glowVerts, noz, -bossFwd, bossRight, bossUp,
                    34f * pulse, 3.2f * pulse, new Color(255, 232, 172, 240), elapsed * 1.3f + ex, 14, 5);
            }
            AddGlowDisc(glowVerts, bossPos - bossUp * (2.3f * sc), camR, camU,
                24f * pulse, 24f * pulse, Rgba(acc.R, acc.G, acc.B, 185), Rgba(col.R, col.G, col.B, 0), 24);
        }
        else
        {
            AddGlowDisc(glowVerts, bossPos, camR, camU,
                38f * pulse, 38f * pulse, Rgba(255, 240, 255, 220), Rgba(col.R, col.G, col.B, 0), 28);
            float r1 = elapsed * (0.9f + bossCombatPhase * 0.35f);
            Vector3 ax1 = Vector3.Normalize(bossRight * MathF.Cos(r1) + bossUp * MathF.Sin(r1));
            Vector3 ax2 = Vector3.Normalize(Vector3.Cross(ax1, bossFwd));
            AddCrashRing(glowVerts, bossPos, ax1, bossFwd, 10.8f * sc, 4.8f, Rgba(acc.R, acc.G, acc.B, 175));
            AddCrashRing(glowVerts, bossPos, ax2, bossUp, 11.6f * sc, 4.2f, Rgba(col.R, col.G, col.B, 155));
        }

        // 5. Escalating Boss Damage Smoke & Fire in Phase 2 & Phase 3!
        if (bossCombatPhase >= 2)
        {
            int puffs = bossCombatPhase == 3 ? 8 : 5;
            for (int p = 0; p < puffs; p++)
            {
                float phase = (elapsed * 1.8f + p / (float)puffs) % 1f;
                Vector3 smPos = bossPos - bossFwd * (phase * 75f * (sc * 0.25f))
                    + bossRight * (MathF.Sin(p * 3.1f) * 9f * sc * 0.35f)
                    + Vector3.Up * (phase * 28f);
                float sz = 9f + phase * 24f;
                AddCrashBillboard(smokeVerts, smPos, camR, camU, sz, sz * 0.85f,
                    Rgba(30, 28, 26, (byte)(165f * (1f - phase))));
                if (p < (bossCombatPhase == 3 ? 4 : 2))
                {
                    AddCrashBillboard(glowVerts, smPos, camR, camU, sz * 0.58f, sz * 0.58f,
                        Rgba(255, 112, 34, (byte)(210f * (1f - phase))));
                }
            }
        }

        RasterizerState prevRast = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        DrawTriangles(solidDroneVerts);
        GraphicsDevice.RasterizerState = prevRast;
        DrawTranslucentTriangles(smokeVerts);
        DrawAdditiveTriangles(glowVerts);
    }

    private void DrawCarrierDimensionJumpVfx()
    {
        if (currentGameMode != GameMode.Campaign)
            return;

        // A. Colossal Boss Death Sequence VFX: Live Hull Meltdown (0..2.45s) + Multi-Stage Supernova & Debris Comets (2.45..4.2s)!
        if (campaignPhase == CampaignPhase.BossDeathCinematic && dyingBoss is not null)
        {
            float dt = campaignCinematicTime;
            Vector3 center = dyingBoss.Position;
            Vector3 toCam = cameraPosition - center;
            if (toCam.LengthSquared() < 0.001f) toCam = Vector3.UnitZ; else toCam.Normalize();
            Vector3 camR = Vector3.Cross(Vector3.Up, toCam);
            if (camR.LengthSquared() < 0.001f) camR = Vector3.UnitX; else camR.Normalize();
            Vector3 camU = Vector3.Normalize(Vector3.Cross(toCam, camR));
            Color c1 = CurrentMission.BossColor;
            Color c2 = CurrentMission.BossAccent;
            float sc = CurrentMission.BossScale;
            List<VertexPositionColor> g = dynamicVertices;
            List<VertexPositionColor> sm = dynamicVerticesB;
            g.Clear();
            sm.Clear();

            if (dt < 2.65f)
            {
                float melt = MathHelper.Clamp(dt / 2.65f, 0f, 1f);
                // Thick billowing smoke trail behind the dying colossal Boss
                for (int sp = 0; sp < 10; sp++)
                {
                    float ph = (elapsed * 1.9f + sp / 10f) % 1f;
                    Vector3 sPos = center + new Vector3(MathF.Sin(sp * 2.4f) * 8f * sc, ph * 55f, MathF.Cos(sp * 1.9f) * 8f * sc);
                    float sz = (14f + ph * 44f) * (sc * 0.22f);
                    AddCrashBillboard(sm, sPos, camR, camU, sz, sz * 0.85f, Rgba(24, 22, 24, (byte)(185f * (1f - ph))));
                }
                // Bespoke meltdown energy per Boss!
                if (CurrentMission.Number == 1)
                {
                    // Valkyrie: Erratic cyan/gold warp fissures & electric lightning tearing out of the hull
                    for (int li = 0; li < 6; li++)
                    {
                        float a = elapsed * 8f + li * 1.05f;
                        Vector3 end = center + new Vector3(MathF.Cos(a), MathF.Sin(a * 1.7f) * 0.6f, MathF.Sin(a)) * (14f * sc * (0.6f + melt));
                        AddSoftBeam(g, center, end, camU, 5f, 12f * melt, Rgba(120, 245, 255, 240), Rgba(c2.R, c2.G, c2.B, 0));
                    }
                }
                else if (CurrentMission.Number == 2)
                {
                    // Goliath: Organic flickering 3D tapered flame tongues & rising volumetric fireballs (zero squares!)
                    for (int jet = -2; jet <= 2; jet++)
                    {
                        float sway = MathF.Sin(elapsed * 14f + jet * 1.7f) * 6f;
                        Vector3 jBase = center + Vector3.Right * (jet * 16f) + Vector3.Forward * (MathF.Abs(jet) * 5f);
                        Vector3 fireDir = Vector3.Normalize(Vector3.Up + Vector3.Right * (sway * 0.025f));
                        float flameLen = (34f + melt * 58f) * (0.78f + 0.22f * MathF.Sin(elapsed * 20f + jet * 2.1f));
                        float flameRad = 7.5f + melt * 5.5f;
                        ShipMesh.AddFlameShell(g, jBase, fireDir, camR, Vector3.Cross(fireDir, camR),
                            flameLen, flameRad, new Color(255, 108, 34, 175), elapsed * 2.1f + jet, 10, 5);
                        ShipMesh.AddFlameShell(g, jBase, fireDir, camR, Vector3.Cross(fireDir, camR),
                            flameLen * 0.58f, flameRad * 0.52f, new Color(255, 232, 136, 220), elapsed * 2.8f + jet, 10, 4);
                        // Soft rising radial fireball puffs along the plume
                        float puffP = (elapsed * 2.4f + (jet + 2) * 0.21f) % 1f;
                        Vector3 puffPos = jBase + fireDir * (puffP * flameLen * 0.9f);
                        float puffR = (10f + puffP * 18f) * (1f - puffP * 0.35f);
                        AddGlowDisc(g, puffPos, camR, camU, puffR, puffR,
                            Rgba(255, 168, 62, (byte)(185f * (1f - puffP))), Rgba(255, 48, 18, 0), 20);
                    }
                }
                else
                {
                    // Hyperion: 6 cosmic violet/cyan rings collapsing rapidly INWARD into core implosion!
                    for (int ri = 0; ri < 6; ri++)
                    {
                        float rp = ((dt * 2.2f + ri / 6f) % 1f);
                        float rad = MathHelper.Lerp(26f * sc, 6f, rp);
                        AddCrashRing(g, center, ri % 2 == 0 ? Vector3.UnitX : camR, ri % 2 == 0 ? Vector3.UnitZ : camU,
                            rad, 9f, ri % 2 == 0 ? Rgba(c2.R, c2.G, c2.B, 235) : Rgba(c1.R, c1.G, c1.B, 220));
                    }
                }
                // Growing critical core flare right before detonation
                AddGlowDisc(g, center, camR, camU, (18f + melt * 68f) * (sc * 0.25f), (18f + melt * 68f) * (sc * 0.25f),
                    Rgba(255, 248, 220, (byte)(240f * melt)), Rgba(c1.R, c1.G, c1.B, 0), 32);
            }
            else
            {
                // COLOSSAL MULTI-STAGE SUPERNOVA DETONATION + 8 FIERY DEBRIS COMET STREAKS!
                float bp = MathHelper.Clamp((dt - 2.65f) / 2.55f, 0f, 1f);
                float fade = 1f - bp;
                float rad = 52f + bp * (92f * sc);
                byte a = (byte)(252f * fade);
                byte aMid = (byte)(210f * fade);

                AddGlowDisc(g, center, camR, camU, rad * 0.92f, rad * 0.92f,
                    Rgba(255, 250, 226, a), Rgba(c1.R, c1.G, c1.B, 0), 32);
                AddCrashRing(g, center, Vector3.UnitX, Vector3.UnitZ, rad, 26f * fade, Rgba(c2.R, c2.G, c2.B, a));
                AddCrashRing(g, center, camR, camU, rad * 0.94f, 22f * fade, Rgba(c1.R, c1.G, c1.B, a));
                AddCrashRing(g, center, Vector3.UnitX, Vector3.UnitY, rad * 0.88f, 19f * fade, Rgba(255, 242, 195, a));
                AddCrashRing(g, center + Vector3.Up * (rad * 0.42f), Vector3.UnitX, Vector3.UnitZ, rad * 0.82f, 14f * fade, Rgba(c2.R, c2.G, c2.B, aMid));
                AddCrashRing(g, center - Vector3.Up * (rad * 0.42f), Vector3.UnitX, Vector3.UnitZ, rad * 0.82f, 14f * fade, Rgba(c2.R, c2.G, c2.B, aMid));

                // 8 Blazing Fiery Debris Comets shooting outward in all directions!
                for (int d = 0; d < 8; d++)
                {
                    float az = MathHelper.TwoPi * d / 8f + 0.35f;
                    float el = (d % 2 == 0 ? 0.38f : -0.28f);
                    Vector3 dir = Vector3.Normalize(new Vector3(MathF.Cos(az) * MathF.Cos(el), MathF.Sin(el), MathF.Sin(az) * MathF.Cos(el)));
                    Vector3 head = center + dir * (bp * 390f);
                    Vector3 tail = center + dir * MathF.Max(0f, bp * 390f - 135f);
                    AddWarpStarStreak(g, tail, head, 8.5f * fade, Rgba(255, 224, 128, a), Rgba(c1.R, c1.G, c1.B, 0));
                    AddGlowDisc(g, head, camR, camU, 22f * fade, 22f * fade, Rgba(255, 246, 200, a), Rgba(c1.R, c1.G, c1.B, 0), 18);
                }
            }

            if (sm.Count > 0) DrawTranslucentTriangles(sm);
            if (g.Count > 0) DrawAdditiveTriangles(g);
            return;
        }

        // B. LLEGADA: Closing Dimensional Exit Portal behind our Sky Carrier when emerging into the new dimension!
        if (campaignPhase == CampaignPhase.BriefingCinematic && arrivedViaCarrierJump)
        {
            float at = campaignCinematicTime;
            float close = 1f - SmoothStep01(at / 3.4f);
            if (close <= 0.01f)
                return;

            Vector3 aFwd = Forward(player.Yaw, 0f);
            Vector3 aRight = Vector3.Normalize(Vector3.Cross(aFwd, Vector3.Up));
            Vector3 aUp = Vector3.Up;
            Vector3 exitPortal = player.Position - aFwd * 175f + aUp * 14f;
            bool inSpace = campaignMissionIndex == 2;
            Color pCol = inSpace ? Rgb(188, 86, 255) : Rgb(92, 232, 255);
            Color sCol = inSpace ? Rgb(92, 240, 255) : Rgb(224, 246, 255);
            List<VertexPositionColor> g = dynamicVertices;
            g.Clear();
            float pR = 148f * close;
            AddGlowDisc(g, exitPortal, aRight, aUp, pR * 1.28f, pR * 1.28f,
                Rgba(pCol.R, pCol.G, pCol.B, (byte)(125f * close)), Rgba(pCol.R, pCol.G, pCol.B, 0), 36);
            AddGlowDisc(g, exitPortal, aRight, aUp, pR * 0.56f, pR * 0.56f,
                Rgba(244, 252, 255, (byte)(155f * close)), Rgba(sCol.R, sCol.G, sCol.B, 0), 32);
            for (int r = 0; r < 5; r++)
            {
                float rp = ((elapsed * 1.5f + r * 0.2f) % 1f);
                float rad = MathHelper.Lerp(pR * 1.45f, 16f, rp);
                byte ra = (byte)(215f * close * MathF.Sin(rp * MathF.PI));
                AddCrashRing(g, exitPortal + aFwd * (rp * 95f), aRight, aUp, rad, 7.5f,
                    r % 2 == 0 ? Rgba(sCol.R, sCol.G, sCol.B, ra) : Rgba(pCol.R, pCol.G, pCol.B, ra));
            }
            for (int s = 0; s < 40; s++)
            {
                float ang = MathHelper.TwoPi * s / 40f + elapsed * 0.45f;
                float rad = 72f + (s % 5) * 28f;
                float flow = ((elapsed * 3.1f + s * 0.17f) % 1f);
                Vector3 tail = Vector3.Lerp(exitPortal, player.Position + aFwd * 130f, flow)
                    + aRight * (MathF.Cos(ang) * rad) + aUp * (MathF.Sin(ang) * rad);
                Vector3 head = tail + aFwd * (78f * close);
                byte sa = (byte)(210f * close * MathF.Sin(flow * MathF.PI));
                AddWarpStarStreak(g, tail, head, 0.95f,
                    s % 2 == 0 ? Rgba(255, 255, 255, sa) : Rgba(pCol.R, pCol.G, pCol.B, sa),
                    Rgba(pCol.R, pCol.G, pCol.B, 0));
            }
            RasterizerState prevA = GraphicsDevice.RasterizerState;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            DrawAdditiveTriangles(g);
            GraphicsDevice.RasterizerState = prevA;
            return;
        }

        if (campaignPhase != CampaignPhase.MissionClearCinematic
            || campaignMissionIndex + 1 >= CampaignMissions.Length)
            return;

        float t = campaignCinematicTime;
        Vector3 cFwd = Forward(player.Yaw, 0f);
        Vector3 cRight = Vector3.Normalize(Vector3.Cross(cFwd, Vector3.Up));
        Vector3 cUp = Vector3.Up;
        Vector3 portalPos = player.Position + cFwd * 245f + cUp * 14f;

        List<VertexPositionColor> glow = dynamicVertices;
        glow.Clear();

        bool toSpace = (campaignMissionIndex + 1) == 2;
        Color primary = toSpace ? Rgb(188, 86, 255) : Rgb(92, 232, 255);
        Color secondary = toSpace ? Rgb(92, 240, 255) : Rgb(224, 246, 255);

        float open = SmoothStep01(t / 1.45f);
        float portalR = 138f * open;

        if (open > 0.02f)
        {
            // Balanced vortex core so the spinning concentric rings remain crisp & vivid (not blown-out white)
            AddGlowDisc(glow, portalPos, cRight, cUp, portalR * 1.25f, portalR * 1.25f,
                Rgba(primary.R, primary.G, primary.B, (byte)(120f * open)), Rgba(primary.R, primary.G, primary.B, 0), 36);
            AddGlowDisc(glow, portalPos, cRight, cUp, portalR * 0.52f, portalR * 0.52f,
                Rgba(244, 252, 255, (byte)(150f * open)), Rgba(secondary.R, secondary.G, secondary.B, 0), 32);

            for (int r = 0; r < 5; r++)
            {
                float rp = ((elapsed * 1.45f + r * 0.2f) % 1f);
                float rad = MathHelper.Lerp(portalR * 1.48f, 18f, rp);
                byte ra = (byte)(215f * open * MathF.Sin(rp * MathF.PI));
                AddCrashRing(glow, portalPos - cFwd * (rp * 85f), cRight, cUp,
                    rad, 7.8f, r % 2 == 0 ? Rgba(secondary.R, secondary.G, secondary.B, ra) : Rgba(primary.R, primary.G, primary.B, ra));
            }
        }

        if (t >= 3.45f)
        {
            float jumpP = SmoothStep01((t - 3.45f) / 1.1f);
            for (int ri = 0; ri < 7; ri++)
            {
                float flow = ((elapsed * 2.8f + ri / 7f) % 1f);
                Vector3 rPos = Vector3.Lerp(portalPos, player.Position - cFwd * 160f, flow);
                float rad = MathHelper.Lerp(132f, 94f, flow);
                byte ra = (byte)(195f * jumpP * MathF.Sin(flow * MathF.PI));
                AddCrashRing(glow, rPos, cRight, cUp, rad, 6.2f,
                    ri % 2 == 0 ? Rgba(secondary.R, secondary.G, secondary.B, ra) : Rgba(primary.R, primary.G, primary.B, ra));
            }

            // 48 silky, symmetric 360-degree camera-facing starlight hyperspace streaks (left, right, top & bottom!)
            for (int s = 0; s < 48; s++)
            {
                float ang = MathHelper.TwoPi * s / 48f + elapsed * 0.55f;
                float rad = 74f + (s % 5) * 28f;
                float zFlow = ((elapsed * 3.8f + s * 0.13f) % 1f);
                Vector3 head = Vector3.Lerp(portalPos + cFwd * 40f, player.Position - cFwd * 190f, zFlow)
                    + cRight * (MathF.Cos(ang) * rad) + cUp * (MathF.Sin(ang) * rad);
                Vector3 tail = head + cFwd * (82f + jumpP * 95f);
                byte sa = (byte)(220f * jumpP * MathF.Sin(zFlow * MathF.PI));
                AddWarpStarStreak(glow, head, tail, 0.95f + (s % 3) * 0.25f,
                    s % 2 == 0 ? Rgba(255, 255, 255, sa) : Rgba(primary.R, primary.G, primary.B, sa),
                    Rgba(primary.R, primary.G, primary.B, 0));
            }
        }

        if (glow.Count > 0)
        {
            RasterizerState prevD = GraphicsDevice.RasterizerState;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            DrawAdditiveTriangles(glow);
            GraphicsDevice.RasterizerState = prevD;
        }
    }

    private void AddWarpStarStreak(
        List<VertexPositionColor> verts,
        Vector3 head,
        Vector3 tail,
        float halfWidth,
        Color coreColor,
        Color edgeColor)
    {
        Vector3 mid = (head + tail) * 0.5f;
        Vector3 dir = tail - head;
        if (dir.LengthSquared() < 0.01f)
            return;
        Vector3 toCam = cameraPosition - mid;
        // Skip streaks dangerously close to the camera lens so they never clip as sharp triangles
        if (toCam.LengthSquared() < 34f * 34f)
            return;
        Vector3 side = Vector3.Cross(dir, toCam);
        if (side.LengthSquared() < 0.0001f)
            side = Vector3.UnitY;
        else
            side.Normalize();

        Vector3 midL = mid - side * halfWidth;
        Vector3 midR = mid + side * halfWidth;

        // Silky diamond starlight needle: tapered cleanly to a point & transparent at both ends!
        verts.Add(new VertexPositionColor(head, edgeColor));
        verts.Add(new VertexPositionColor(mid, coreColor));
        verts.Add(new VertexPositionColor(midL, edgeColor));

        verts.Add(new VertexPositionColor(head, edgeColor));
        verts.Add(new VertexPositionColor(midR, edgeColor));
        verts.Add(new VertexPositionColor(mid, coreColor));

        verts.Add(new VertexPositionColor(mid, coreColor));
        verts.Add(new VertexPositionColor(tail, edgeColor));
        verts.Add(new VertexPositionColor(midL, edgeColor));

        verts.Add(new VertexPositionColor(mid, coreColor));
        verts.Add(new VertexPositionColor(midR, edgeColor));
        verts.Add(new VertexPositionColor(tail, edgeColor));
    }

    private void DrawCampaignHudAndCinematics()
    {
        if (currentGameMode != GameMode.Campaign)
            return;

        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        CampaignMission mission = CurrentMission;

        if (IsCampaignCinematic)
        {
            float t = campaignCinematicTime;
            float totalDur = campaignPhase switch
            {
                CampaignPhase.BriefingCinematic => arrivedViaCarrierJump ? 5.2f : 4.2f,
                CampaignPhase.BossIntroCinematic => 5.6f,
                CampaignPhase.BossDeathCinematic => 5.2f,
                CampaignPhase.MissionClearCinematic => campaignMissionIndex + 1 < CampaignMissions.Length ? 5.8f : 4.0f,
                _ => 3.5f
            };

            // Sliding cinema letterbox bars (retract smoothly during final 0.55s just like Intro.cs!)
            float barRetract = SmoothStep01((t - (totalDur - 0.55f)) / 0.55f);
            int baseBarH = Math.Max(54, (int)(height * 0.115f));
            int barH = (int)(baseBarH * (1f - barRetract * 0.9f));

            // Crisp movie camera cut-flash on every cut transition!
            float cutFlash = 0f;
            float[] cutTimes = campaignPhase switch
            {
                CampaignPhase.BossIntroCinematic => new[] { 1.90f, 3.80f },
                CampaignPhase.BossDeathCinematic => new[] { 1.70f, 2.65f },
                CampaignPhase.MissionClearCinematic => new[] { 1.85f, 3.65f },
                CampaignPhase.BriefingCinematic when arrivedViaCarrierJump => new[] { 2.55f },
                _ => Array.Empty<float>()
            };
            foreach (float ct in cutTimes)
            {
                if (t >= ct && t < ct + 0.24f)
                {
                    float cf = 1f - (t - ct) / 0.24f;
                    cutFlash = MathF.Max(cutFlash, cf * cf * (campaignPhase == CampaignPhase.BossDeathCinematic && ct > 2.5f ? 0.85f : 0.34f));
                }
            }
            if (cutFlash > 0.01f)
            {
                spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                    FadeColor(224, 246, 255, cutFlash));
            }

            // Carrier Star-Jump Departure & Arrival Bright Dimensional Flash
            if (campaignPhase == CampaignPhase.BriefingCinematic && arrivedViaCarrierJump && t < 0.95f)
            {
                float fadeOut = 1f - SmoothStep01(t / 0.95f);
                spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                    FadeColor(215, 246, 255, fadeOut * 0.92f));
            }
            else if (campaignPhase == CampaignPhase.MissionClearCinematic && campaignMissionIndex + 1 < CampaignMissions.Length && t > 4.65f)
            {
                float flash = SmoothStep01((t - 4.65f) / 1.05f);
                spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                    FadeColor(215, 246, 255, flash * 0.94f));
            }

            // Top & Bottom Cinema Letterbox Bars with Glowing Accent Trim
            Color accentBar = campaignPhase == CampaignPhase.BossIntroCinematic
                ? Rgb(255, 92, 74)
                : campaignPhase == CampaignPhase.BossDeathCinematic
                    ? Rgb(255, 210, 96)
                    : mission.BossAccent;
            if (barH > 2)
            {
                spriteBatch.Draw(pixel, new Rectangle(0, 0, width, barH), FadeColor(4, 9, 16, 0.96f));
                spriteBatch.Draw(pixel, new Rectangle(0, barH - 2, width, 2), FadeColor(accentBar.R, accentBar.G, accentBar.B, 0.72f));
                spriteBatch.Draw(pixel, new Rectangle(0, height - barH, width, barH), FadeColor(4, 9, 16, 0.96f));
                spriteBatch.Draw(pixel, new Rectangle(0, height - barH, width, 2), FadeColor(accentBar.R, accentBar.G, accentBar.B, 0.72f));
            }


            // Sleek Intro-Style Centered Movie Title Reveal!
            string header = campaignPhase switch
            {
                CampaignPhase.BriefingCinematic => arrivedViaCarrierJump ? $"LLEGADA A DIMENSION  //  {mission.Title}" : $"MISION 0{mission.Number}  //  {mission.Title}",
                CampaignPhase.BossIntroCinematic => mission.BossName,
                CampaignPhase.BossDeathCinematic => $"{mission.BossName} DESTRUIDO",
                _ => campaignMissionIndex + 1 < CampaignMissions.Length ? "SALTO ESTELAR DEL PORTANAVES" : $"MISION 0{mission.Number} COMPLETADA"
            };
            string sub = campaignPhase switch
            {
                CampaignPhase.BriefingCinematic => mission.Subtitle,
                CampaignPhase.BossIntroCinematic => $"{mission.BossTitle}  -  {mission.BossEntranceTag}",
                CampaignPhase.BossDeathCinematic => "FUSION CRITICA DEL NUCLEO  -  PREPARANDO SALTO ESTELAR",
                _ => mission.Number < CampaignMissions.Length
                    ? $"EN CUBIERTA DEL PORTANAVES  -  SALTANDO A: {CampaignMissions[campaignMissionIndex + 1].Title}"
                    : "TODOS LOS JEFES HOSTILES ELIMINADOS"
            };

            // Fade title card in dramatically on the reveal beat (or stay sleek at bottom-center)
            float cardStart = campaignPhase == CampaignPhase.BossIntroCinematic ? 3.55f
                : (campaignPhase == CampaignPhase.BossDeathCinematic ? 2.65f : 0.45f);
            float cardAlpha = EaseOutCubic((t - cardStart) / 0.55f) * (1f - SmoothStep01((t - (totalDur - 0.65f)) / 0.55f));
            if (cardAlpha > 0.02f)
            {
                int hScale = header.Length > 24 ? 2 : 3;
                int hW = header.Length * 6 * hScale;
                int sW = sub.Length * 6 * 2;
                int lineW = Math.Min(width - 120, Math.Max(hW, sW) + 64);
                int cx = width / 2;
                bool centeredHero = campaignPhase is CampaignPhase.BossIntroCinematic or CampaignPhase.BossDeathCinematic;
                int cy = centeredHero ? (int)(height * 0.56f) : (height - barH - 68);

                if (lobbyGlow is not null)
                {
                    int gw = lineW + 160;
                    int gh = 160;
                    spriteBatch.Draw(lobbyGlow, new Rectangle(cx - gw / 2, cy - gh / 2, gw, gh),
                        Color.FromNonPremultiplied(4, 10, 18, (int)(185 * cardAlpha)));
                }

                // Animated expanding accent divider bar
                int animLineW = (int)(lineW * EaseOutCubic((t - cardStart) / 0.65f));
                spriteBatch.Draw(pixel, new Rectangle(cx - animLineW / 2, cy - 2, animLineW, 2),
                    FadeColor(accentBar.R, accentBar.G, accentBar.B, cardAlpha * 0.92f));
                DrawMenuText(header, cx - hW / 2, cy - (hScale == 3 ? 34 : 26),
                    FadeColor(accentBar.R, accentBar.G, accentBar.B, cardAlpha), hScale);
                DrawMenuText(sub, cx - sW / 2, cy + 12,
                    FadeColor(238, 246, 255, cardAlpha), 2);
            }

            const string skipHint = "ESPACIO / CLIC PARA CONTINUAR";
            DrawText(skipHint, width - skipHint.Length * 6 - 28, height - Math.Max(14, barH / 2 + 4), Rgb(168, 206, 222));
            return;
        }

        if (campaignPhase == CampaignPhase.VanguardCombat)
        {
            string obj = $"MISION 0{mission.Number}: {mission.Title}   VANGUARDIA {campaignVanguardKills:00}/{mission.VanguardKillsRequired:00}";
            int ow = obj.Length * 6 + 32;
            int ox = (width - ow) / 2;
            DrawPanel(new Rectangle(ox, 86, ow, 28), FadeColor(8, 18, 30, 0.82f));
            DrawText(obj, ox + 16, 95, Rgb(128, 228, 255));
        }
        else if (campaignPhase == CampaignPhase.BossCombat && activeBoss is { Alive: true })
        {
            int barW = Math.Min(560, width - 240);
            int bx = (width - barW) / 2;
            int by = 84;
            DrawPanel(new Rectangle(bx - 16, by - 8, barW + 32, 52), FadeColor(18, 8, 14, 0.90f));
            spriteBatch.Draw(pixel, new Rectangle(bx - 16, by - 8, barW + 32, 2), mission.BossColor);
            string phaseRoman = bossCombatPhase switch { 1 => "FASE I", 2 => "FASE II", _ => "FASE III" };
            string bossLabel = $"JEFE  //  {mission.BossName}   [{phaseRoman}]   {activeBoss.Hull:0000}/{activeBoss.MaxHull:0000}";
            DrawText(bossLabel, bx, by, Rgb(255, 206, 138));
            float hp = MathHelper.Clamp(activeBoss.Hull / (float)Math.Max(1, activeBoss.MaxHull), 0f, 1f);
            spriteBatch.Draw(pixel, new Rectangle(bx, by + 18, barW, 14), FadeColor(42, 18, 24, 0.95f));
            spriteBatch.Draw(pixel, new Rectangle(bx, by + 18, (int)(barW * hp), 14), mission.BossColor);
            spriteBatch.Draw(pixel, new Rectangle(bx, by + 18, (int)(barW * hp), 3), mission.BossAccent);
            // Phase threshold divider ticks at 33% and 66% HP
            spriteBatch.Draw(pixel, new Rectangle(bx + (int)(barW * 0.33f), by + 17, 2, 16), Rgb(245, 248, 255));
            spriteBatch.Draw(pixel, new Rectangle(bx + (int)(barW * 0.66f), by + 17, 2, 16), Rgb(245, 248, 255));

            // Live Special Attack Warning Alert + Charge Bar
            if (bossSpecialCharge > 0f)
            {
                string spName = GetBossSpecialName(mission.Number, bossSpecialSlot);
                string warn = $"¡¡ ALERTA: {spName} !!";
                int ww = warn.Length * 12;
                float blink = 0.65f + 0.35f * MathF.Sin(elapsed * 22f);
                DrawMenuText(warn, width / 2 - ww / 2, by + 44,
                    FadeColor(255, 106, 76, blink), 2);
                float cFrac = MathHelper.Clamp(bossSpecialCharge / 1.45f, 0f, 1f);
                int cw = 320;
                int cx = width / 2 - cw / 2;
                spriteBatch.Draw(pixel, new Rectangle(cx, by + 70, cw, 6), FadeColor(40, 14, 18, 0.9f));
                spriteBatch.Draw(pixel, new Rectangle(cx, by + 70, (int)(cw * cFrac), 6), mission.BossAccent);
            }
            else if (bossActiveSpecialTimer > 0.35f)
            {
                string spName = GetBossSpecialName(bossActiveSpecialMission, bossActiveSpecialSlot);
                string activeTxt = $">> {spName} <<";
                int aw = activeTxt.Length * 12;
                DrawMenuText(activeTxt, width / 2 - aw / 2, by + 44, mission.BossAccent, 2);
            }
            else if (bossPhaseBannerRemaining > 0f)
            {
                float ba = MathHelper.Clamp(bossPhaseBannerRemaining / 0.5f, 0f, 1f);
                int bw = bossPhaseBannerText.Length * 12;
                DrawMenuText(bossPhaseBannerText, width / 2 - bw / 2, by + 46,
                    FadeColor(255, 208, 92, ba), 2);
            }
        }
    }
}
