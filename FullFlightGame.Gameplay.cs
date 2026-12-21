using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private (int Width, int Height) GetMouseSurfaceSize()
    {
        Rectangle bounds = Window.ClientBounds;
        if (bounds.Width > 0 && bounds.Height > 0)
            return (bounds.Width, bounds.Height);
        return (GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
    }

    private void CenterMouse()
    {
        if (GraphicsDevice is null)
            return;
        (int width, int height) = GetMouseSurfaceSize();
        if (width > 1 && height > 1)
            Mouse.SetPosition(width / 2, height / 2);
    }

    private void ResetMouseLook(bool resetOrientation)
    {
        if (resetOrientation)
        {
            player.Pitch = 0f;
            player.TargetPitch = 0f;
            player.Roll = 0f;
            mouseBankTarget = 0f;
        }
        else
        {
            player.TargetPitch = player.Pitch;
            mouseBankTarget = player.Roll;
        }

        mouseLookIgnoreFrames = 3;
        CenterMouse();
        MouseState current = Mouse.GetState();
        mouseAnchorX = current.X;
        mouseAnchorY = current.Y;
    }

    private void UpdateLook(MouseState mouse, bool acceptInput)
    {
        if (!IsActive || !acceptInput)
            return;

        if (mouseLookIgnoreFrames > 0)
        {
            mouseLookIgnoreFrames--;
            mouseAnchorX = mouse.X;
            mouseAnchorY = mouse.Y;
            return;
        }

        int deltaX = Math.Clamp(mouse.X - previousMouse.X, -80, 80);
        int deltaY = Math.Clamp(mouse.Y - previousMouse.Y, -80, 80);
        if (deltaX != 0)
        {
            mouseBankTarget = MathHelper.Clamp(
                mouseBankTarget - deltaX * mouseBankSensitivity * 0.55f,
                -MaximumBankAngle, MaximumBankAngle);
        }

        if (deltaY != 0)
        {
            float pitchDirection = invertMouseY ? 1f : -1f;
            player.TargetPitch = MathHelper.Clamp(
                player.TargetPitch + deltaY * mouseBankSensitivity * 0.2f * pitchDirection,
                -MaximumPitch, MaximumPitch);
        }

        // Only recenter when leaving a central zone around the settled anchor,
        // ignoring the synthetic jump from SDL_WarpMouseInWindow so any mismatch
        // between Viewport, ClientBounds or DPI scaling cannot cause drift.
        (int width, int height) = GetMouseSurfaceSize();
        int freeRadius = Math.Min(180, Math.Min(width, height) / 4);
        if (freeRadius >= 16
            && (Math.Abs(mouse.X - mouseAnchorX) > freeRadius
                || Math.Abs(mouse.Y - mouseAnchorY) > freeRadius))
        {
            CenterMouse();
            mouseLookIgnoreFrames = 2;
        }
    }

    private void UpdatePlayer(KeyboardState keyboard, float delta)
    {
        float rollInput = (keyboard.IsKeyDown(Keys.A) || keyboard.IsKeyDown(Keys.Left) || pressedFlightControl == FlightControl.Left ? 1f : 0f)
            - (keyboard.IsKeyDown(Keys.D) || keyboard.IsKeyDown(Keys.Right) || pressedFlightControl == FlightControl.Right ? 1f : 0f);
        float agility = PlayerDesign.Agility;
        float rollRate = RollRate * (0.75f + 0.25f * agility);
        if (rollInput != 0)
        {
            player.Roll = MathHelper.WrapAngle(player.Roll + rollInput * rollRate * delta);
            mouseBankTarget = player.Roll;
        }
        else
            player.Roll = LerpAngle(player.Roll, mouseBankTarget,
                1 - MathF.Exp(-2.6f * delta));
        float turnRate = (0.48f + player.Airspeed * 0.012f) * agility;
        player.Yaw = MathHelper.WrapAngle(player.Yaw - MathF.Sin(player.Roll) * turnRate * delta);
        player.Pitch = LerpAngle(player.Pitch, player.TargetPitch,
            1 - MathF.Exp(-1.05f * delta));

        float speedLimit = turboActive
            ? PlayerTurboSpeed
            : PlayerSpeedLimit + (PlayerLevel - 1) * 2f;
        if (keyboard.IsKeyDown(Keys.W) || keyboard.IsKeyDown(Keys.Up) || pressedFlightControl == FlightControl.Forward || turboActive)
        {
            if (player.Airspeed > speedLimit)
                player.Airspeed = Math.Max(speedLimit, player.Airspeed - 32f * delta);
            else
                player.Airspeed = Math.Min(player.Airspeed
                    + (turboActive ? 95f : 30f) * delta, speedLimit);
        }
        else if (keyboard.IsKeyDown(Keys.S) || keyboard.IsKeyDown(Keys.Down) || pressedFlightControl == FlightControl.Brake)
            player.Airspeed = Math.Max(18f, player.Airspeed - 34f * delta);
        else
            player.Airspeed = MathHelper.Lerp(player.Airspeed,
                Math.Min(PlayerCruiseSpeed, speedLimit), 0.55f * delta);

        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 currentDirection = player.Velocity.LengthSquared() > 0.01f
            ? Vector3.Normalize(player.Velocity)
            : forward;
        float turnInertia = 1 - MathF.Exp(-(0.72f + player.Airspeed * 0.011f) * delta);
        Vector3 flightDirection = Vector3.Normalize(Vector3.Lerp(currentDirection, forward, turnInertia));
        player.Velocity = flightDirection * player.Airspeed;

        Vector3 position = player.Position + player.Velocity * delta;
        Vector3 velocity = player.Velocity;
        bool useValley = !IsSpaceMap && !IsSnowMap;
        bool hitBuilding = useValley && battlefield.ResolveFlightCollision(ref position, ref velocity, 4.2f);
        bool hitMountain = (useValley && (HitsMountainTerrain(player.Position, position, 4.2f)
            || HitsFlightArch(player.Position, position, 4.2f)))
            || (IsSnowMap && HitsSnowWorld(player.Position, position, 4.2f));
        player.Velocity = velocity;
        player.Position = position;
        if (hitBuilding || hitMountain)
            CrashAircraft(player, null);
        ClampToWorld(player);
        aimDirection = Forward(player.Yaw, player.Pitch);
    }

    private void UpdateEnemies(float delta)
    {
        int currentCount = aircraft.Count;
        for (int enemyIndex = 0; enemyIndex < currentCount; enemyIndex++)
        {
            Aircraft enemy = aircraft[enemyIndex];
            if (enemy.IsPlayer)
                continue;
            if (IsOnline && !enemy.IsBoss && (IsRemoteProxy(enemy)
                || (IsOnlineClient && onlineBackfillBots.Contains(enemy))))
                continue;
            if (!enemy.Alive)
            {
                if (enemy.IsBoss)
                    continue;
                if (currentGameMode == GameMode.Campaign && campaignPhase == CampaignPhase.BossCombat)
                    continue;
                enemy.RespawnRemaining -= delta;
                if (enemy.RespawnRemaining <= 0)
                    RespawnEnemy(enemy);
                continue;
            }
            if (enemy.IsBoss)
            {
                UpdateCampaignBossAI(enemy, delta);
                continue;
            }

            EnemyProfile profile = GetEnemyProfile(enemy.Role);
            Aircraft targetShip = player;
            if (IsOnlineHost && IsOnlinePvp && onlineBackfillBots.Contains(enemy))
            {
                float closest = player.Alive ? Vector3.DistanceSquared(enemy.Position, player.Position) : float.PositiveInfinity;
                foreach (RemotePilot remote in remotePilots.Values)
                {
                    float distanceSquared = Vector3.DistanceSquared(enemy.Position, remote.Position);
                    if (remote.Alive && distanceSquared < closest)
                    {
                        closest = distanceSquared;
                        targetShip = remote.Proxy;
                    }
                }
            }
            Vector3 target = targetShip.Position
                + targetShip.Velocity * (enemy.Role == EnemyRole.Interceptor ? 0.2f : 0.45f);
            Vector3 offset = target - enemy.Position;
            float distance = offset.Length();
            if (distance < 0.1f)
                continue;

            float preferredRange = enemy.Role switch
            {
                EnemyRole.Interceptor => 45f,
                EnemyRole.Gunship => 95f,
                EnemyRole.MissileBoat => 320f,
                _ => 70f
            };
            bool retreating = distance < preferredRange * 0.62f
                && enemy.Role is EnemyRole.Gunship or EnemyRole.MissileBoat;
            Vector3 desired = retreating ? -offset / distance : offset / distance;

            float desiredYaw = MathF.Atan2(desired.X, -desired.Z);
            float desiredPitch = MathF.Asin(MathHelper.Clamp(desired.Y, -1, 1));
            float yawError = MathHelper.WrapAngle(desiredYaw - enemy.Yaw);
            float turnFactor = profile.TurnRate;
            enemy.Roll = MathHelper.Lerp(enemy.Roll,
                MathHelper.Clamp(-yawError * 0.75f, -0.6f, 0.6f),
                1 - MathF.Exp(-1.7f * turnFactor * delta));
            enemy.Yaw = MathHelper.WrapAngle(enemy.Yaw
                + (-MathF.Sin(enemy.Roll) * 0.9f + yawError * 0.16f)
                    * turnFactor * delta);
            enemy.Pitch = MathHelper.Lerp(enemy.Pitch, desiredPitch,
                1 - MathF.Exp(-0.9f * turnFactor * delta));

            Vector3 forward = Forward(enemy.Yaw, enemy.Pitch);
            float speed = profile.Speed;
            if (distance > profile.FireRange * 1.7f)
                speed *= 1.3f;
            else if (retreating)
                speed *= 1.1f;
            Vector3 currentDirection = enemy.Velocity.LengthSquared() > 0.01f
                ? Vector3.Normalize(enemy.Velocity)
                : forward;
            Vector3 flightDirection = Vector3.Normalize(Vector3.Lerp(
                currentDirection, forward, 1 - MathF.Exp(-1.1f * delta)));
            enemy.Velocity = flightDirection * speed;
            Vector3 position = enemy.Position + enemy.Velocity * delta;
            Vector3 velocity = enemy.Velocity;
            float collisionRadius = 3.2f * profile.Scale;
            bool useValley = !IsSpaceMap && !IsSnowMap;
            bool hitBuilding = useValley && battlefield.ResolveFlightCollision(
                ref position, ref velocity, collisionRadius);
            bool hitMountain = (useValley && (HitsMountainTerrain(enemy.Position, position, collisionRadius)
                || HitsFlightArch(enemy.Position, position, collisionRadius)))
                || (IsSnowMap && HitsSnowWorld(enemy.Position, position, collisionRadius));
            enemy.Position = position;
            enemy.Velocity = velocity;
            if (hitBuilding || hitMountain)
                CrashAircraft(enemy, null);
            ClampToWorld(enemy);
            if (!enemy.Alive)
                continue;

            Vector3 aimDirection = Vector3.Normalize(target - enemy.Position);
            float aimDot = Vector3.Dot(forward, aimDirection);
            enemy.FireCooldown -= delta;
            if (targetShip.Alive && distance < profile.FireRange && aimDot > 0.8f
                && enemy.FireCooldown <= 0)
            {
                enemy.FireCooldown = MathHelper.Lerp(profile.FireCooldownMin,
                    profile.FireCooldownMax, (float)random.NextDouble());
                Fire(enemy, aimDirection);
            }

            enemy.MissileCooldown -= delta;
            int missileLimit = enemy.Role == EnemyRole.MissileBoat ? 3 : 2;
            if (targetShip.Alive && profile.MissileCooldownMax > 0f
                && distance is > 85f and < 820f
                && aimDot > 0.3f
                && enemy.MissileCooldown <= 0
                && missiles.Count(missile => !missile.Owner.IsPlayer) < missileLimit)
            {
                enemy.MissileCooldown = MathHelper.Lerp(profile.MissileCooldownMin,
                    profile.MissileCooldownMax, (float)random.NextDouble());
                Vector3 launchDirection = aimDirection;
                missiles.Add(new GuidedMissile(
                    enemy,
                    enemy.Position + launchDirection * (5f * profile.Scale),
                    launchDirection,
                    targetShip));
                NotifyNetworkMissile(enemy, enemy.Position + launchDirection * 5f, launchDirection, targetShip);
                audio?.PlayMissileLaunch(enemy.Position);
            }
        }
        FlushPendingBossReinforcements();
    }

    private void ResolveAircraftCollisions()
    {
        for (int firstIndex = 0; firstIndex < aircraft.Count; firstIndex++)
        {
            Aircraft first = aircraft[firstIndex];
            if (!first.Alive)
                continue;

            for (int secondIndex = firstIndex + 1; secondIndex < aircraft.Count; secondIndex++)
            {
                Aircraft second = aircraft[secondIndex];
                if (!second.Alive)
                    continue;

                Vector3 separation = first.Position - second.Position;
                float minimumDistance = GetCollisionRadius(first) + GetCollisionRadius(second);
                float distanceSquared = separation.LengthSquared();
                if (distanceSquared >= minimumDistance * minimumDistance)
                    continue;

                Vector3 normal = distanceSquared > 0.0001f
                    ? separation / MathF.Sqrt(distanceSquared)
                    : Vector3.UnitX;
                float distance = MathF.Sqrt(distanceSquared);
                float overlap = minimumDistance - distance;

                if (first.IsBoss || second.IsBoss)
                {
                    Aircraft boss = first.IsBoss ? first : second;
                    Aircraft other = first.IsBoss ? second : first;
                    Vector3 pushDir = first.IsBoss ? -normal : normal;
                    other.Position += pushDir * (overlap + 2.5f);

                    if (other.IsPlayer)
                    {
                        CreateMissileImpact(other.Position, pushDir, elapsed * 13f);
                        if (boss.InvulnerableRemaining <= 0f)
                        {
                            boss.Hull = Math.Max(0, boss.Hull - 45);
                            if (boss.Hull <= 0)
                                CrashAircraft(boss, other);
                        }
                        CrashAircraft(other, boss);
                    }
                    else
                    {
                        float spd = MathF.Max(other.Airspeed, 95f);
                        other.Velocity = pushDir * spd;
                    }
                    continue;
                }

                first.Position += normal * (overlap * 0.5f);
                second.Position -= normal * (overlap * 0.5f);

                float relativeSpeed = Vector3.Dot(first.Velocity - second.Velocity, normal);
                float closingSpeed = Math.Max(0, -relativeSpeed);
                if (relativeSpeed < 0)
                {
                    Vector3 impulse = normal * (closingSpeed * 0.8f);
                    first.Velocity += impulse;
                    second.Velocity -= impulse;
                }

                CrashAircraft(first, second.IsPlayer ? second : null);
                CrashAircraft(second, first.IsPlayer ? first : null);
            }
        }
    }

    private void CrashAircraft(Aircraft victim, Aircraft? attacker)
    {
        if (!victim.Alive)
            return;

        crashEffects.Add(new CrashEffect(
            victim.Position, victim.Velocity, victim.Yaw, victim.Pitch, victim.Roll, victim.IsPlayer));
        audio?.PlayExplosion(victim.Position);
        float explosionDist = Vector3.Distance(player.Position, victim.Position);
        if (explosionDist < 360f)
            TriggerCameraShake(MathHelper.Lerp(0.85f, 0.16f, explosionDist / 360f), 0.36f);
        victim.Hull = 0;
        victim.Alive = false;
        victim.RespawnRemaining = victim.IsPlayer ? PlayerDeathDuration : 2.5f;
        if (victim.IsPlayer)
        {
            playerDeathAge = 0f;
            playerDeathOrigin = victim.Position;
            playerDeathVelocity = victim.Velocity;
            playerDeathYaw = victim.Yaw;
            playerDeathPitch = victim.Pitch;
            playerDeathRoll = victim.Roll;
            playerDeathBurstStage = 0;
            turboActive = false;
            damageFlashRemaining = 0.75f;
            TriggerCameraShake(1.25f, 0.55f);
            audio?.PlayPlayerDeath();
        }
        if (attacker?.IsPlayer == true && !victim.IsPlayer)
        {
            kills++;
            hitMarkerRemaining = 0.28f;
            hitMarkerKill = true;
            audio?.PlayKillConfirm();
            score += GetRoleScore(victim.Role);
            int previousLevel = PlayerLevel;
            experience += victim.Role switch
            {
                EnemyRole.Gunship => 60,
                EnemyRole.MissileBoat => 55,
                EnemyRole.Interceptor => 45,
                _ => 35
            };
            if (PlayerLevel > previousLevel)
            {
                player.Hull = Math.Min(MaxHull, player.Hull + 25);
                levelNoticeFrames = 150;
                audio?.PlayLevelUp();
            }
            OnCampaignEnemyDestroyed(victim);
        }
    }

    private void UpdateShots(float delta)
    {
        for (int shotIndex = shots.Count - 1; shotIndex >= 0; shotIndex--)
        {
            if (shotIndex >= shots.Count) { shotIndex = shots.Count; continue; }
            FlightShot shot = shots[shotIndex];
            Vector3 previous = shot.Position;
            shot.Position += shot.Direction * shot.Speed * delta;
            shot.Travelled += shot.Speed * delta;
            shot.Lifetime -= delta;

            Aircraft? target = null;
            float targetFraction = float.MaxValue;
            foreach (Aircraft ship in aircraft)
            {
                bool hostBotTarget = IsOnlineHost && onlineBackfillBots.Contains(shot.Owner) && IsRemoteProxy(ship);
                if (ship == shot.Owner || !ship.Alive || (!shot.Owner.IsPlayer && !ship.IsPlayer && !hostBotTarget))
                    continue;
                if (TryGetAircraftHitFraction(previous, shot.Position, ship, out float fraction)
                    && fraction < targetFraction)
                {
                    target = ship;
                    targetFraction = fraction;
                }
            }

            float buildingFraction = float.MaxValue;
            bool blockedByCity = !IsSpaceMap && !IsSnowMap && battlefield.TryGetFlightShotBlock(previous, shot.Position, out buildingFraction);
            if (target is not null && targetFraction <= buildingFraction)
            {
                shots.RemoveAt(shotIndex);
                if (target.InvulnerableRemaining > 0)
                    continue;

                Vector3 hitPoint = Vector3.Lerp(previous, shot.Position, targetFraction);
                audio?.PlayImpact(hitPoint);
                CreateBulletImpact(hitPoint, -shot.Direction, shot.Color);
                if (shot.IsNetworkReplica) continue;
                if (shot.Owner.IsPlayer)
                {
                    hitMarkerRemaining = 0.14f;
                    hitMarkerKill = false;
                    audio?.PlayHitMarker();
                    NotifyNetworkDamage(target, shot.Damage);
                    if (IsOnlineClient && onlineBackfillBots.Contains(target)) continue;
                    target.Hull -= shot.Damage;
                    if (target.Hull <= 0)
                        CrashAircraft(target, shot.Owner);
                }
                else if (!target.IsPlayer)
                {
                    NotifyNetworkDamage(target, shot.Damage);
                }
                else if (player.Alive)
                {
                    damageFlashRemaining = 0.34f;
                    TriggerCameraShake(0.42f, 0.22f);
                    audio?.PlayPlayerHit();
                    player.Hull -= shot.Damage;
                    if (player.Hull <= 0)
                        CrashAircraft(player, shot.Owner);
                }
                continue;
            }

            if (blockedByCity)
            {
                Vector3 hitPoint = Vector3.Lerp(previous, shot.Position, buildingFraction);
                CreateBulletImpact(hitPoint, -shot.Direction, Rgb(255, 198, 118));
            }
            if (TryHitSpaceMeteorite(previous, shot.Position, shot.Owner.IsPlayer, shot.Damage, out Vector3 meteorHit))
            {
                CreateBulletImpact(meteorHit, -shot.Direction, Rgb(255, 168, 86));
                shots.RemoveAt(shotIndex);
                continue;
            }
            if (blockedByCity || shot.Lifetime <= 0 || shot.Travelled >= shot.Range)
                shots.RemoveAt(shotIndex);
        }

        if (!player.Alive)
        {
            playerDeathAge += delta;
            player.RespawnRemaining -= delta;
            Vector3 wreckPos = playerDeathOrigin + playerDeathVelocity * (playerDeathAge * 0.24f)
                + Vector3.Down * (playerDeathAge * playerDeathAge * 10.5f);
            if (playerDeathBurstStage == 0 && playerDeathAge >= 0.72f)
            {
                playerDeathBurstStage = 1;
                CreateMissileImpact(wreckPos, Vector3.Up, playerDeathAge * 13f);
                audio?.PlayExplosion(wreckPos);
                TriggerCameraShake(0.65f, 0.30f);
            }
            else if (playerDeathBurstStage == 1 && playerDeathAge >= 1.55f)
            {
                playerDeathBurstStage = 2;
                CreateMissileImpact(wreckPos, Vector3.Up, playerDeathAge * 29f);
                audio?.PlayExplosion(wreckPos);
                TriggerCameraShake(0.55f, 0.26f);
            }
            if (player.RespawnRemaining <= 0)
                RespawnPlayer();
        }
    }

    private void UpdateMissiles(float delta)
    {
        for (int missileIndex = missiles.Count - 1; missileIndex >= 0; missileIndex--)
        {
            if (missileIndex >= missiles.Count) { missileIndex = missiles.Count; continue; }
            GuidedMissile missile = missiles[missileIndex];
            missile.Age += delta;
            if (missile.Age >= MissileLifetime)
            {
                missiles.RemoveAt(missileIndex);
                continue;
            }

            if (missile.Target is not { Alive: true })
                missile.Target = missile.Owner.IsPlayer
                    ? FindNearestEnemy(missile.Position)
                    : player.Alive ? player : null;
            if (missile.Target is null)
            {
                missiles.RemoveAt(missileIndex);
                continue;
            }

            if (!missile.Owner.IsPlayer
                && missile.DecoyTarget is not { IsActive: true })
            {
                missile.DecoyTarget = flares
                    .Where(flare => Vector3.DistanceSquared(flare.Position, missile.Position)
                        < FlareAttractionRadius * FlareAttractionRadius)
                    .MinBy(flare => Vector3.DistanceSquared(flare.Position, missile.Position));
            }

            Vector3 targetPosition = missile.DecoyTarget is { IsActive: true } decoy
                ? decoy.Position
                : missile.Target.Position;
            Vector3 toTarget = targetPosition - missile.Position;
            if (toTarget.LengthSquared() <= 6f * 6f
                && missile.DecoyTarget is { IsActive: true })
            {
                CreateMissileImpact(missile.DecoyTarget.Position, missile.Direction, missile.Age);
                audio?.PlayImpact(missile.DecoyTarget.Position);
                missiles.RemoveAt(missileIndex);
                continue;
            }
            Vector3 desiredDirection = Vector3.Normalize(toTarget);
            float turnAmount = 1f - MathF.Exp(-5.6f * delta);
            missile.Direction = Vector3.Normalize(Vector3.Lerp(
                missile.Direction, desiredDirection, turnAmount));
            Vector3 previousPosition = missile.Position;
            Vector3 nextPosition = previousPosition + missile.Direction * MissileSpeed * delta;

            if (TryGetAircraftHitFraction(previousPosition, nextPosition,
                missile.Target, out float hitFraction)
                && missile.DecoyTarget is not { IsActive: true })
            {
                Vector3 impactPosition = Vector3.Lerp(
                    previousPosition, nextPosition, hitFraction);
                CreateMissileImpact(impactPosition, missile.Direction, missile.Age);
                audio?.PlayExplosion(impactPosition);
                if (!missile.IsNetworkReplica && missile.Target.InvulnerableRemaining <= 0)
                {
                    if (missile.Owner.IsPlayer)
                        audio?.PlayHitMarker();
                    else if (missile.Target.IsPlayer)
                    {
                        damageFlashRemaining = 0.55f;
                        TriggerCameraShake(0.95f, 0.42f);
                        audio?.PlayPlayerHit();
                    }
                    int damage = missile.Owner.IsPlayer ? 100 : 42;
                    if (missile.Owner.IsPlayer || IsOnlineHost) NotifyNetworkDamage(missile.Target, damage);
                    if (!(IsOnlineClient && onlineBackfillBots.Contains(missile.Target)))
                    {
                        missile.Target.Hull -= damage;
                        if (missile.Target.Hull <= 0)
                            CrashAircraft(missile.Target, missile.Owner);
                    }
                }
                if (missileIndex < missiles.Count) missiles.RemoveAt(missileIndex);
                continue;
            }

            float buildingFraction = 0.5f;
            bool hitBuilding = !IsSpaceMap && !IsSnowMap && battlefield.TryGetFlightShotBlock(
                previousPosition, nextPosition, out buildingFraction);
            bool hitMountain = (IsSnowMap && HitsSnowWorld(previousPosition, nextPosition, 1.5f)) || (!IsSpaceMap && !IsSnowMap && HitsMountainTerrain(
                previousPosition, nextPosition, 1.5f));
            bool hitArch = !IsSpaceMap && !IsSnowMap && HitsFlightArch(
                previousPosition, nextPosition, 1.5f);
            if (TryHitSpaceMeteorite(previousPosition, nextPosition, missile.Owner.IsPlayer, 100, out Vector3 mHit))
            {
                CreateMissileImpact(mHit, missile.Direction, missile.Age);
                audio?.PlayExplosion(mHit);
                missiles.RemoveAt(missileIndex);
                continue;
            }
            if (hitBuilding || hitMountain || hitArch)
            {
                float impactFraction = hitBuilding ? buildingFraction : 0.5f;
                Vector3 impactPosition = Vector3.Lerp(
                    previousPosition, nextPosition, impactFraction);
                CreateMissileImpact(
                    impactPosition,
                    missile.Direction, missile.Age);
                audio?.PlayExplosion(impactPosition);
                missiles.RemoveAt(missileIndex);
                continue;
            }

            missile.Position = nextPosition;
            missile.TrailTimer += delta;
            if (missile.TrailCount == 0 || missile.TrailTimer >= 0.032f)
            {
                missile.TrailTimer = 0f;
                int limit = Math.Min(missile.TrailCount, GuidedMissile.TrailCapacity - 1);
                for (int tIdx = limit; tIdx > 0; tIdx--)
                    missile.Trail[tIdx] = missile.Trail[tIdx - 1];
                missile.Trail[0] = nextPosition - missile.Direction * 1.9f;
                if (missile.TrailCount < GuidedMissile.TrailCapacity)
                    missile.TrailCount++;
            }
        }
    }

    private void CycleTargetLock()
    {
        Aircraft[] targets = aircraft
            .Where(ship => !ship.IsPlayer && ship.Alive)
            .ToArray();
        if (targets.Length == 0)
        {
            lockedTarget = null;
            return;
        }

        int currentIndex = Array.IndexOf(targets, lockedTarget);
        lockedTarget = targets[(currentIndex + 1) % targets.Length];
        audio?.PlayLock();
    }

    private Aircraft? FindNearestEnemy(Vector3 origin) =>
        aircraft
            .Where(ship => !ship.IsPlayer && ship.Alive)
            .MinBy(ship => Vector3.DistanceSquared(origin, ship.Position));

    private static int GetRoleScore(EnemyRole role) => role switch
    {
        EnemyRole.Gunship => 300,
        EnemyRole.MissileBoat => 250,
        EnemyRole.Interceptor => 150,
        _ => 100
    };

    private static EnemyProfile GetEnemyProfile(EnemyRole role) => role switch
    {
        EnemyRole.Interceptor => new EnemyProfile(
            "INTERCEPTOR", Rgb(126, 212, 236), 0.64f, 45,
            82f, 1.8f, 145f, 0.75f, 1.35f, 9,
            220f, 190f, 0f, 0f),
        EnemyRole.Gunship => new EnemyProfile(
            "GUNSHIP", Rgb(221, 153, 69), 1.08f, 150,
            30f, 0.55f, 170f, 1.9f, 2.8f, 19,
            150f, 165f, 20f, 30f),
        EnemyRole.MissileBoat => new EnemyProfile(
            "MISSILE BOAT", Rgb(179, 132, 223), 0.92f, 95,
            36f, 0.65f, 110f, 2.4f, 3.4f, 8,
            150f, 150f, 6f, 11f),
        _ => new EnemyProfile(
            "RAIDER", Rgb(246, 103, 55), 0.78f, 65,
            48f, 1f, 115f, 1.35f, 2.2f, 12,
            160f, 150f, 16f, 26f)
    };

    private float GetCollisionRadius(Aircraft ship) => ship.IsPlayer
        ? 5.2f
        : ship.IsBoss
            ? 4.6f * CurrentMission.BossScale
            : 3.75f * GetEnemyProfile(ship.Role).Scale;

    private void DeployFlares()
    {
        if (!player.Alive || flareRecharge > 0)
            return;

        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        // Classic 6-flare military countermeasure V-fan (3 left, 3 right)
        for (int flareIndex = 0; flareIndex < 6; flareIndex++)
        {
            float sideSign = flareIndex % 2 == 0 ? -1f : 1f;
            int rank = flareIndex / 2;
            float spread = (1.1f + rank * 0.75f) * sideSign;
            Vector3 position = player.Position - forward * (4.6f + rank * 1.35f)
                + right * (spread * 1.3f) - up * (0.8f + rank * 0.45f);
            Vector3 velocity = player.Velocity * 0.82f - forward * (20f + rank * 5f)
                + right * (spread * 14f) - up * (4f + rank * 3.5f);
            var launched = new Flare(position, velocity);
            launched.Trail[0] = position;
            launched.TrailCount = 1;
            flares.Add(launched);
        }

        if (IsOnline) netSession.SendDeployFlares(netSession.LocalSlot, player.Position, player.Velocity);
        flareRecharge = PlayerFlareCooldown;
        audio?.PlayFlare(player.Position);
    }

    private void UpdateFlares(float delta)
    {
        float drag = MathF.Exp(-0.85f * delta);
        foreach (Flare flare in flares)
        {
            flare.Age += delta;
            flare.Velocity = flare.Velocity * drag + Vector3.Down * (11.5f * delta);
            flare.Position += flare.Velocity * delta;
            flare.TrailTimer += delta;
            if (flare.TrailTimer >= 0.045f)
            {
                flare.TrailTimer = 0f;
                int limit = Math.Min(flare.TrailCount, Flare.TrailCapacity - 1);
                for (int tIdx = limit; tIdx > 0; tIdx--)
                    flare.Trail[tIdx] = flare.Trail[tIdx - 1];
                flare.Trail[0] = flare.Position;
                if (flare.TrailCount < Flare.TrailCapacity)
                    flare.TrailCount++;
            }
        }
        flares.RemoveAll(flare => flare.Age >= FlareLifetime);
    }

    private Vector3 GetAimDirection()
    {
        if (lockedTarget is { Alive: true })
        {
            Vector3 direction = lockedTarget.Position - player.Position;
            if (direction.LengthSquared() > 0.001f)
                return Vector3.Normalize(direction);
        }

        return aimDirection;
    }

    private void UpdateTimers(float delta)
    {
        fireCooldown = Math.Max(0, fireCooldown - delta);
        missileRecharge = Math.Max(0, missileRecharge - delta);
        flareRecharge = Math.Max(0, flareRecharge - delta);
        if (reloadRemaining > 0)
        {
            reloadRemaining = Math.Max(0, reloadRemaining - delta);
            if (reloadRemaining == 0)
            {
                ammunition = PlayerMagazineSize;
                audio?.PlayReloadComplete();
            }
        }
        if (levelNoticeFrames > 0)
            levelNoticeFrames--;
        if (muzzleFlashRemaining > 0f)
            muzzleFlashRemaining = Math.Max(0f, muzzleFlashRemaining - delta);
        if (hitMarkerRemaining > 0f)
            hitMarkerRemaining = Math.Max(0f, hitMarkerRemaining - delta);
        if (damageFlashRemaining > 0f)
            damageFlashRemaining = Math.Max(0f, damageFlashRemaining - delta);
        if (cameraShakeRemaining > 0f)
            cameraShakeRemaining = Math.Max(0f, cameraShakeRemaining - delta);
        if (respawnRevealRemaining > 0f)
            respawnRevealRemaining = Math.Max(0f, respawnRevealRemaining - delta);
        float targetTurboBlend = turboActive && player.Alive ? 1f : 0f;
        turboFovBlend = MathHelper.Lerp(turboFovBlend, targetTurboBlend,
            1f - MathF.Exp(-(turboActive ? 5.5f : 3.2f) * delta));
        foreach (Aircraft ship in aircraft)
        {
            ship.InvulnerableRemaining = Math.Max(0, ship.InvulnerableRemaining - delta);
        }
    }

    private void UpdateCrashEffects(float delta)
    {
        foreach (CrashEffect crash in crashEffects)
        {
            crash.Age += delta;
        }
        crashEffects.RemoveAll(crash => crash.Age >= (crash.IsPlayer ? PlayerDeathDuration + 0.2f : 2.4f));
    }

    private void CreateMissileImpact(Vector3 position, Vector3 direction, float seed)
    {
        missileImpactEffects.Add(new MissileImpactEffect(position, direction, seed));
    }

    private void UpdateMissileImpactEffects(float delta)
    {
        foreach (MissileImpactEffect impact in missileImpactEffects)
            impact.Age += delta;
        missileImpactEffects.RemoveAll(impact => impact.Age >= MissileImpactEffect.Lifetime);
    }

    private void CreateBulletImpact(Vector3 position, Vector3 normal, Color color)
    {
        if (bulletImpactEffects.Count >= 48)
            bulletImpactEffects.RemoveAt(0);
        bulletImpactEffects.Add(new BulletImpactEffect(
            position, normal, color, (float)random.NextDouble() * 100f));
    }

    private void UpdateBulletImpactEffects(float delta)
    {
        for (int i = bulletImpactEffects.Count - 1; i >= 0; i--)
        {
            bulletImpactEffects[i].Age += delta;
            if (bulletImpactEffects[i].Age >= BulletImpactEffect.Lifetime)
                bulletImpactEffects.RemoveAt(i);
        }
    }

    private void TriggerCameraShake(float strength, float duration)
    {
        if (strength >= cameraShakeStrength || cameraShakeRemaining <= 0f)
        {
            cameraShakeStrength = strength;
            cameraShakeRemaining = Math.Max(cameraShakeRemaining, duration);
        }
    }

    private void UpdateWingContrails(float delta)
    {
        if (!player.Alive)
        {
            wingTrailCount = 0;
            return;
        }
        wingTrailTimer += delta;
        if (wingTrailTimer < 0.022f && wingTrailCount > 0)
            return;
        wingTrailTimer = 0f;

        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        Vector3 leftTip = player.Position - right * 6.85f - forward * 1.45f + up * 0.26f;
        Vector3 rightTip = player.Position + right * 6.85f - forward * 1.45f + up * 0.26f;

        float speedFactor = MathHelper.Clamp((player.Airspeed - 65f) / 140f, 0f, 1f);
        float bankG = MathF.Abs(MathF.Sin(player.Roll));
        float intensity = MathHelper.Clamp(
            0.22f * speedFactor + bankG * 0.72f + (turboActive ? 0.58f : 0f), 0f, 1f);

        int limit = Math.Min(wingTrailCount, WingTrailCapacity - 1);
        for (int i = limit; i > 0; i--)
        {
            leftWingTrail[i] = leftWingTrail[i - 1];
            rightWingTrail[i] = rightWingTrail[i - 1];
            wingTrailIntensity[i] = wingTrailIntensity[i - 1];
        }
        leftWingTrail[0] = leftTip;
        rightWingTrail[0] = rightTip;
        wingTrailIntensity[0] = intensity;
        if (wingTrailCount < WingTrailCapacity)
            wingTrailCount++;
    }

    private void UpdateWeapons(KeyboardState keyboard, MouseState mouse, float delta)
    {
        if (!player.Alive)
            return;

        bool reloadPressed = (keyboard.IsKeyDown(Keys.R) && previousKeyboard.IsKeyUp(Keys.R))
            || (mouse.RightButton == ButtonState.Pressed && previousMouse.RightButton == ButtonState.Released);
        if (reloadPressed)
            StartReload();

        bool missilePressed = keyboard.IsKeyDown(Keys.M) && previousKeyboard.IsKeyUp(Keys.M);
        if (missilePressed && missileRecharge <= 0)
        {
            Aircraft? target = lockedTarget is { Alive: true }
                ? lockedTarget
                : FindNearestEnemy(player.Position);
            if (target is not null)
            {
                Vector3 fwd = Forward(player.Yaw, player.Pitch);
                Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
                Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, up));
                int salvo = Math.Max(1, PlayerDesign.MissileSalvo);
                for (int m = 0; m < salvo; m++)
                {
                    float lateral = salvo == 1 ? 0f : (m == 0 ? -3.2f : 3.2f);
                    Vector3 launchPos = player.Position + fwd * (6f - m * 1.2f) + right * lateral - up * 0.6f;
                    Vector3 launchDir = Vector3.Normalize(fwd + right * (lateral * 0.03f));
                    missiles.Add(new GuidedMissile(player, launchPos, launchDir, target));
                    NotifyNetworkMissile(player, launchPos, launchDir, target);
                }
                missileRecharge = PlayerMissileCooldown;
                audio?.PlayMissileLaunch(player.Position);
            }
            return;
        }

        bool firing = keyboard.IsKeyDown(Keys.Space) || pressedFlightControl == FlightControl.Fire
            || (!flightPointerMode && mouse.LeftButton == ButtonState.Pressed);
        if (firing && ammunition > 0 && fireCooldown <= 0)
        {
            Fire(player, GetAimDirection());
            ammunition--;
            fireCooldown = Math.Max(0.065f,
                (0.17f - (PlayerLevel - 1) * 0.01f) / (PlayerDesign.Agility * PlayerDesign.FireRateMultiplier));
            if (ammunition == 0)
                StartReload();
        }
    }

    private void UpdateTurbo(KeyboardState keyboard, float delta)
    {
        bool wasTurbo = turboActive;
        bool held = keyboard.IsKeyDown(Keys.Q);
        turboActive = held && player.Alive && turboRemaining > 0;
        if (!wasTurbo && turboActive)
        {
            TriggerCameraShake(0.32f, 0.28f);
            audio?.PlayAfterburnerIgnite();
        }
        if (turboActive)
        {
            turboRemaining = Math.Max(0, turboRemaining - delta);
            turboActive = turboRemaining > 0;
        }
        else if (!held)
            turboRemaining = Math.Min(PlayerTurboDuration,
                turboRemaining + PlayerTurboDuration / PlayerTurboRechargeDuration * delta);
    }

    private void StartReload()
    {
        if (reloadRemaining <= 0 && ammunition < PlayerMagazineSize)
        {
            reloadRemaining = PlayerReloadDuration;
            audio?.PlayReloadStart();
        }
    }

    private void Fire(Aircraft owner, Vector3 direction)
    {
        direction.Normalize();
        if (owner.IsPlayer)
        {
            Vector3 fwd = Forward(owner.Yaw, owner.Pitch);
            Vector3 up = ShipUp(owner.Yaw, owner.Pitch, owner.Roll);
            Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, up));
            Color shotCol = PlayerDesign.ShotColor ?? Rgb(101, 225, 255);
            float shotSpeed = PlayerShotSpeed * PlayerDesign.ShotSpeedMultiplier;
            float shotRange = PlayerShotRange * PlayerDesign.ShotRangeMultiplier;
            float[]? offsets = PlayerDesign.GunOffsets;
            if (offsets is null || offsets.Length == 0)
            {
                Vector3 muzzle = owner.Position + fwd * PlayerDesign.MuzzleZ;
                shots.Add(new FlightShot(owner, muzzle, direction,
                    shotSpeed, shotRange, shotCol, PlayerShotDamage));
                NotifyNetworkShot(owner, muzzle, direction, shotSpeed, shotRange, PlayerShotDamage, shotCol);
            }
            else
            {
                Vector3 convergePoint = owner.Position + direction * 260f;
                for (int g = 0; g < offsets.Length; g++)
                {
                    float xOff = offsets[g];
                    float zOff = Math.Abs(xOff) > 4f ? 2.8f : (Math.Abs(xOff) > 0.5f ? 3.8f : PlayerDesign.MuzzleZ);
                    Vector3 muzzle = owner.Position + fwd * zOff + right * xOff;
                    Vector3 aim = Vector3.Normalize(convergePoint - muzzle);
                    shots.Add(new FlightShot(owner, muzzle, aim,
                        shotSpeed, shotRange, shotCol, PlayerShotDamage));
                    NotifyNetworkShot(owner, muzzle, aim, shotSpeed, shotRange, PlayerShotDamage, shotCol);
                }
            }
            muzzleFlashRemaining = 0.068f;
            qualityPlayerShots++;
            audio?.PlayPlayerShot();
            return;
        }

        EnemyProfile profile = GetEnemyProfile(owner.Role);
        Vector3 enemyMuzzle = owner.Position
            + Forward(owner.Yaw, owner.Pitch) * (6.05f * profile.Scale);
        shots.Add(new FlightShot(owner, enemyMuzzle, direction,
            profile.ShotSpeed, profile.ShotRange,
            Color.Lerp(profile.Color, Rgb(255, 231, 186), 0.45f), profile.Damage));
        if (IsOnlineHost && onlineBackfillBots.Contains(owner))
        {
            qualityBotShots++;
            NotifyNetworkShot(owner, enemyMuzzle, direction, profile.ShotSpeed, profile.ShotRange, profile.Damage,
                Color.Lerp(profile.Color, Rgb(255, 231, 186), 0.45f));
        }
        audio?.PlayEnemyShot(enemyMuzzle);
    }

    private void ClampToWorld(Aircraft ship)
    {
        Vector3 original = ship.Position;
        ship.Position = new Vector3(
            MathHelper.Clamp(ship.Position.X, -WorldHalfSize, WorldHalfSize),
            MathHelper.Clamp(ship.Position.Y, MinimumAltitude, MaximumAltitude),
            MathHelper.Clamp(ship.Position.Z, -WorldHalfSize, WorldHalfSize));
        if (ship.IsPlayer && ship.Position != original) qualityBoundaryHits++;
    }

    private static bool IsMountainPositionClear(Vector3 position, float clearance) =>
        position.Y > GetMountainHeight(position.X, position.Z) + clearance;

    private static bool HitsMountainTerrain(Vector3 start, Vector3 end, float radius)
    {
        float distance = Vector3.Distance(start, end);
        int samples = Math.Max(1, (int)MathF.Ceiling(distance / 2f));
        for (int i = 0; i <= samples; i++)
        {
            Vector3 point = Vector3.Lerp(start, end, i / (float)samples);
            if (point.Y - radius <= GetMountainHeight(point.X, point.Z))
                return true;
        }

        return false;
    }

    private static float GetMountainHeight(float x, float z) => GetTerrainSurfaceHeight(x, z);

    private bool HitsFlightArch(Vector3 start, Vector3 end, float radius)
    {
        foreach (FlightArch arch in flightArches)
        {
            float startDepth = Vector3.Dot(start - arch.Center, arch.Forward);
            float endDepth = Vector3.Dot(end - arch.Center, arch.Forward);
            float depthDifference = startDepth - endDepth;
            float fraction = Math.Abs(depthDifference) > 0.0001f
                ? MathHelper.Clamp(startDepth / depthDifference, 0, 1)
                : 0;
            Vector3 closest = Vector3.Lerp(start, end, fraction);
            if (Math.Min(Math.Abs(startDepth), Math.Abs(endDepth)) > arch.HalfDepth + radius
                && startDepth * endDepth > 0)
                continue;

            Vector3 offset = closest - arch.Center;
            float lateral = Vector3.Dot(offset, arch.Right);
            float height = closest.Y - arch.BaseHeight;
            if (Math.Abs(lateral) > arch.OuterRadius + radius
                || closest.Y < arch.FloorHeight - radius
                || height > arch.SpringHeight + arch.OuterRadius + radius)
                continue;

            float openingRadius = arch.InnerRadius - radius;
            if (openingRadius > 0
                && Math.Abs(lateral) < openingRadius
                && closest.Y > arch.FloorHeight + radius
                && height < arch.SpringHeight
                    + MathF.Sqrt(openingRadius * openingRadius - lateral * lateral) - radius)
                continue;

            return true;
        }

        return false;
    }

    private void UpdateCamera()
    {
        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        bool lookingBack = Keyboard.GetState().IsKeyDown(Keys.T);
        if (!player.Alive && menuScreen == MenuScreen.Playing)
        {
            // Cinematic pull-back & orbit camera tracking the spiraling burning wreck!
            float t = playerDeathAge;
            float smooth = SmoothStep01(t / 1.4f);
            Vector3 wreckPos = playerDeathOrigin + playerDeathVelocity * (t * 0.24f)
                + Vector3.Down * (t * t * 10.5f);
            float orbitAngle = playerDeathYaw + MathHelper.Pi + 0.45f + t * 0.48f;
            float orbitDist = MathHelper.Lerp(32f, 76f, smooth);
            float orbitHeight = MathHelper.Lerp(11f, 30f, smooth);
            cameraPosition = wreckPos + new Vector3(
                MathF.Sin(orbitAngle) * orbitDist,
                orbitHeight,
                -MathF.Cos(orbitAngle) * orbitDist);
            if (cameraShakeRemaining > 0f)
            {
                float amp = cameraShakeStrength * (cameraShakeRemaining / 0.55f);
                cameraPosition += new Vector3(
                    MathF.Sin(elapsed * 64f) * amp,
                    MathF.Cos(elapsed * 79f) * amp,
                    MathF.Sin(elapsed * 53f) * amp * 0.6f);
            }
            Vector3 camUp = Vector3.Normalize(new Vector3(MathF.Sin(t * 0.6f) * 0.12f, 1f, 0f));
            view = Matrix.CreateLookAt(cameraPosition, wreckPos, camUp);
            projection = Matrix.CreatePerspectiveFieldOfView(
                MathHelper.ToRadians(MathHelper.Lerp(62f, 54f, smooth)),
                GraphicsDevice.Viewport.AspectRatio, 1.5f, 16000f);
            cameraFrustum.Matrix = view * projection;
            if (audio is not null)
                audio.UpdateListener(wreckPos, Vector3.UnitX);
            return;
        }
        if (topDownCamera && !lookingBack)
        {
            Vector3 screenUp = new(forward.X, 0f, forward.Z);
            if (screenUp.LengthSquared() < 0.001f)
                screenUp = new Vector3(MathF.Sin(player.Yaw), 0f, -MathF.Cos(player.Yaw));
            screenUp.Normalize();
            cameraPosition = player.Position + Vector3.Up * 28f;
            view = Matrix.CreateLookAt(cameraPosition, player.Position, screenUp);
        }
        else if (lookingBack)
        {
            Vector3 rear = new(-MathF.Sin(player.Yaw), 0, MathF.Cos(player.Yaw));
            cameraPosition = player.Position + rear * 28f + Vector3.Up * 9f;
            view = Matrix.CreateLookAt(
                cameraPosition, player.Position + rear * 50f + Vector3.Up * 2f, Vector3.Up);
        }
        else
        {
            float backPull = design.FlightCameraDistance + turboFovBlend * 3.8f;
            cameraPosition = player.Position - forward * backPull
                + up * (design.FlightCameraHeight - turboFovBlend * 0.45f);
            Vector3 camTarget = player.Position + forward * design.FlightCameraLookAhead + up * 2f;

            // Subtle dynamic rumble during turbo afterburner or combat impacts
            float shakeAmp = (turboActive && player.Alive ? 0.14f : 0f)
                + (cameraShakeRemaining > 0f ? cameraShakeStrength * (cameraShakeRemaining / 0.35f) : 0f);
            if (shakeAmp > 0.005f && menuScreen == MenuScreen.Playing)
            {
                Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
                float sx = MathF.Sin(elapsed * 58f) * shakeAmp;
                float sy = MathF.Cos(elapsed * 73f + 1.1f) * shakeAmp * 0.8f;
                cameraPosition += right * sx + up * sy;
                camTarget += right * (sx * 0.35f) + up * (sy * 0.35f);
            }

            view = Matrix.CreateLookAt(cameraPosition, camTarget, up);
        }
        float fovDegrees = MathHelper.Lerp(62f, 72.5f, turboFovBlend);
        projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(fovDegrees), GraphicsDevice.Viewport.AspectRatio, 1.5f, 16000f);
        cameraFrustum.Matrix = view * projection;
        if (audio is not null)
        {
            Vector3 listenerRight = new(MathF.Cos(player.Yaw), 0f, MathF.Sin(player.Yaw));
            audio.UpdateListener(player.Position, listenerRight);
        }
    }

    private void UpdateFlightAudio(float delta)
    {
        if (audio is null)
            return;
        bool active = menuScreen == MenuScreen.Playing && player.Alive && IsActive;
        bool hangar = menuScreen is MenuScreen.Main or MenuScreen.AircraftSelection
            or MenuScreen.Settings or MenuScreen.Paused or MenuScreen.RoundOver
            && IsActive;
        float ratio = player.Airspeed / Math.Max(1f, PlayerTurboSpeed);
        audio.UpdateEngine(ratio, active, turboActive, hangar);

        float nearestMissileDist = float.MaxValue;
        bool hasIncomingMissile = false;
        if (active)
        {
            for (int i = 0; i < missiles.Count; i++)
            {
                GuidedMissile m = missiles[i];
                if (m.Owner.IsPlayer || m.Target != player || m.DecoyTarget is { IsActive: true })
                    continue;
                float dist = Vector3.Distance(player.Position, m.Position);
                if (dist < nearestMissileDist)
                {
                    nearestMissileDist = dist;
                    hasIncomingMissile = true;
                }
            }
        }
        audio.UpdateMissileWarning(hasIncomingMissile, nearestMissileDist, delta);
    }

    private void CreateEnemies()
    {
        EnemyRole[] roles =
        {
            EnemyRole.Raider, EnemyRole.Raider, EnemyRole.Interceptor,
            EnemyRole.Raider, EnemyRole.Gunship, EnemyRole.Interceptor,
            EnemyRole.Raider, EnemyRole.MissileBoat, EnemyRole.Interceptor,
            EnemyRole.Gunship
        };
        for (int i = 0; i < roles.Length; i++)
        {
            EnemyRole role = roles[i];
            EnemyProfile profile = GetEnemyProfile(role);
            var enemy = new Aircraft(false, profile.Color)
            {
                Role = role,
                MaxHull = profile.Hull,
                Hull = profile.Hull,
                Yaw = (float)random.NextDouble() * MathHelper.TwoPi,
                Pitch = (float)(random.NextDouble() - 0.5) * 0.5f,
                FireCooldown = 0.8f + i * 0.15f
            };
            aircraft.Add(enemy);
            RespawnEnemy(enemy);
        }
    }

    private void RespawnEnemy(Aircraft enemy)
    {
        if (currentGameMode == GameMode.Campaign && !enemy.IsBoss)
        {
            LaunchEnemyFromRivalCarrier(enemy);
            return;
        }
        // The old fallback sat inside the giant tree, so the enemy crashed instantly.
        // Spawn high above the tree crown instead; enemies will dive back into the fight.
        Vector3 position = new(0, 1600f, 0);
        for (int attempt = 0; attempt < 96; attempt++)
        {
            Vector3 candidate = new(
                (float)(random.NextDouble() * (WorldHalfSize * 2 - 60) - (WorldHalfSize - 30)),
                (float)(random.NextDouble() * 95 + 32),
                (float)(random.NextDouble() * (WorldHalfSize * 2 - 60) - (WorldHalfSize - 30)));
            if (battlefield.IsFlightPositionClear(candidate, 8)
                && IsMountainPositionClear(candidate, 10f)
                && Vector3.DistanceSquared(candidate, player.Position) > 65 * 65)
            {
                position = candidate;
                break;
            }
        }

        EnemyProfile profile = GetEnemyProfile(enemy.Role);
        enemy.Position = position;
        enemy.TargetPitch = enemy.Pitch;
        enemy.Airspeed = profile.Speed * 0.7f;
        enemy.Velocity = Forward(enemy.Yaw, enemy.Pitch) * enemy.Airspeed;
        enemy.MaxHull = profile.Hull;
        enemy.Hull = profile.Hull;
        enemy.Alive = true;
        enemy.InvulnerableRemaining = 1.2f;
        enemy.FireCooldown = profile.FireCooldownMin
            + (float)random.NextDouble() * (profile.FireCooldownMax - profile.FireCooldownMin);
        enemy.MissileCooldown = profile.MissileCooldownMax > 0f
            ? profile.MissileCooldownMin
                + (float)random.NextDouble()
                    * (profile.MissileCooldownMax - profile.MissileCooldownMin)
            : float.PositiveInfinity;
    }

    private void RespawnPlayer()
    {
        CityBattlefield.CarrierSpawn carrierSpawn = CityBattlefield.GetCarrierSpawn(IsOnline ? (netSession.LocalSlot % CityBattlefield.CarrierCount) : 0);
        player.Position = carrierSpawn.Position;
        player.Yaw = carrierSpawn.Yaw;
        player.Pitch = 0;
        player.TargetPitch = 0;
        mouseBankTarget = 0;
        player.Roll = 0;
        player.Airspeed = PlayerCruiseSpeed;
        player.Velocity = Vector3.Zero;
        player.Hull = MaxHull;
        player.Alive = true;
        player.InvulnerableRemaining = 1.8f;
        ammunition = PlayerMagazineSize;
        reloadRemaining = 0;
        turboRemaining = PlayerTurboDuration;
        turboActive = false;
        wingTrailCount = 0;
        muzzleFlashRemaining = 0f;
        damageFlashRemaining = 0f;
        cameraShakeRemaining = 0f;
        playerDeathAge = 0f;
        respawnRevealRemaining = 0.48f;
        ResetMouseLook(resetOrientation: true);
    }

    private void Restart()
    {
        if (currentGameMode == GameMode.Campaign)
        {
            StartCampaignMission(0, resetScore: true);
            return;
        }
        aircraft.Clear();
        shots.Clear();
        missiles.Clear();
        flares.Clear();
        crashEffects.Clear();
        missileImpactEffects.Clear();
        bulletImpactEffects.Clear();
        wingTrailCount = 0;
        muzzleFlashRemaining = 0f;
        hitMarkerRemaining = 0f;
        damageFlashRemaining = 0f;
        cameraShakeRemaining = 0f;
        turboFovBlend = 0f;
        lockedTarget = null;
        CityBattlefield.CarrierSpawn carrierSpawn = CityBattlefield.GetCarrierSpawn(0);
        player.Position = carrierSpawn.Position;
        player.Yaw = carrierSpawn.Yaw;
        player.Pitch = 0;
        player.TargetPitch = 0;
        mouseBankTarget = 0;
        player.Roll = 0;
        player.Airspeed = PlayerCruiseSpeed;
        player.Velocity = Vector3.Zero;
        player.Alive = true;
        experience = 0;
        player.Hull = MaxHull;
        player.InvulnerableRemaining = 0;
        kills = 0;
        score = 0;
        roundTimeRemaining = RoundDuration;
        roundWasBest = false;
        fireCooldown = 0;
        ammunition = PlayerMagazineSize;
        reloadRemaining = 0;
        turboRemaining = PlayerTurboDuration;
        turboActive = false;
        missileRecharge = 0;
        flareRecharge = 0;
        player.RespawnRemaining = 0;
        aircraft.Add(player);
        CreateEnemies();
        ResetMouseLook(resetOrientation: true);
    }
}
