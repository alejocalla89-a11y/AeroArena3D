using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace AeroArena3D;

internal sealed class ArenaGame : Game
{
    private const float ArenaHalfSize = 320f;
    private const float PlayerSpeed = 30f;
    private const float PlayerAcceleration = 48f;
    private const float TurboDuration = 3f;
    private const float TurboRechargeDuration = 4.5f;
    private const float TurboSpeedMultiplier = 2.1f;
    private const float TurboAccelerationMultiplier = 2.2f;
    private const int PlayerMaxHull = 100;
    private const int PlayerMagazineSize = 12;
    private const float PlayerReloadDuration = 2.2f;
    private const float PlayerRespawnDelay = 1.8f;
    private readonly GraphicsDeviceManager graphics;
    private readonly List<Ship> ships = new();
    private readonly List<Shot> shots = new();
    private readonly CityBattlefield battlefield = new();
    private readonly Ship player;
    private readonly ShipMesh playerModel;
    private readonly ShipMesh botModel;
    private BasicEffect effect = null!;
    private Texture2D aircraftTexture = null!;
    private SpriteBatch spriteBatch = null!;
    private Texture2D pixel = null!;

    private Matrix view;
    private Matrix projection;
    private Vector3 aimPoint;
    private Vector3 cameraPosition;
    private KeyboardState previousKeyboard;
    private MouseState previousMouse;
    private float burstCooldown;
    private float turboTimeRemaining = TurboDuration;
    private float turboRechargeRemaining;
    private bool turboActive;
    private float reloadTimeRemaining;
    private int playerAmmo = PlayerMagazineSize;
    private float elapsed;
    private int kills;
    private int crystals;
    private float levelUpNoticeTime;
    private readonly Random random = new();
    private readonly List<Pickup> pickups = new();

    public ArenaGame()
    {
        graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 800,
            // Some Linux drivers cannot create a multisampled window framebuffer.
            PreferMultiSampling = !OperatingSystem.IsLinux(),
            SynchronizeWithVerticalRetrace = true
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "AERO ARENA 3D  |  WASD move · Mouse aim · Click fire · Q turbo · Right click reload";

        playerModel = ShipMesh.Create(Rgb(93, 113, 127), Rgb(43, 55, 66), Rgb(255, 115, 42), Rgb(112, 220, 247));
        botModel = ShipMesh.Create(Rgb(116, 74, 66), Rgb(46, 39, 43), Rgb(246, 93, 47), Rgb(255, 186, 98));
        player = new Ship("PILOT",
            new Vector3(ArenaHalfSize - 32, 0, ArenaHalfSize - 32),
            0f, true, Rgb(67, 207, 255));
        ships.Add(player);
        ResetBots();
    }

    protected override void Initialize()
    {
        base.Initialize();
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
    }

    protected override void LoadContent()
    {
        effect = new BasicEffect(GraphicsDevice)
        {
            VertexColorEnabled = true,
            LightingEnabled = false,
            TextureEnabled = false
        };
        aircraftTexture = ShipMesh.CreateAircraftTexture(GraphicsDevice);
        spriteBatch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
        battlefield.LoadContent(GraphicsDevice);
        base.LoadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        float delta = Math.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 0.05f);
        elapsed += delta;
        KeyboardState keyboard = Keyboard.GetState();
        MouseState mouse = Mouse.GetState();

        if (keyboard.IsKeyDown(Keys.Escape))
            Exit();
        if (keyboard.IsKeyDown(Keys.R) && previousKeyboard.IsKeyUp(Keys.R))
            Restart();

        UpdateCamera();
        UpdateAim(mouse);
        UpdateTurboInput(keyboard, delta);
        UpdatePlayer(keyboard, delta);
        UpdateBots(delta);
        ResolveShipCollisions();
        UpdateShots(delta);
        UpdatePickups(delta);
        UpdateCooldowns(delta);
        UpdateInputFire(keyboard, mouse, delta);
        levelUpNoticeTime = Math.Max(0, levelUpNoticeTime - delta);

        previousKeyboard = keyboard;
        previousMouse = mouse;
        base.Update(gameTime);
    }

    private void UpdateCamera()
    {
        Vector3 focus = player.Position;
        cameraPosition = focus + new Vector3(0, 92, 116);
        view = Matrix.CreateLookAt(
            cameraPosition,
            focus + new Vector3(0, 0, -4),
            Vector3.Up);

        float aspect = GraphicsDevice.Viewport.AspectRatio;
        projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(48), aspect, 0.1f, 600f);
    }

    private void UpdateAim(MouseState mouse)
    {
        Vector3 near = GraphicsDevice.Viewport.Unproject(
            new Vector3(mouse.X, mouse.Y, 0), projection, view, Matrix.Identity);
        Vector3 far = GraphicsDevice.Viewport.Unproject(
            new Vector3(mouse.X, mouse.Y, 1), projection, view, Matrix.Identity);
        Vector3 ray = far - near;
        if (Math.Abs(ray.Y) < 0.0001f)
            return;

        float distance = -near.Y / ray.Y;
        if (distance < 0)
            return;

        aimPoint = near + ray * distance;
        Vector3 direction = aimPoint - player.Position;
        if (direction.LengthSquared() > 0.1f)
            player.TargetHeading = MathF.Atan2(direction.X, -direction.Z);
    }

    private void UpdatePlayer(KeyboardState keyboard, float delta)
    {
        if (!player.Alive)
        {
            player.RespawnTime -= delta;
            if (player.RespawnTime <= 0)
                RespawnPlayer();
            return;
        }

        Vector3 forward = new(MathF.Sin(player.Heading), 0, -MathF.Cos(player.Heading));
        Vector3 right = new(MathF.Cos(player.Heading), 0, MathF.Sin(player.Heading));
        Vector3 movement = Vector3.Zero;

        if (keyboard.IsKeyDown(Keys.W) || keyboard.IsKeyDown(Keys.Up))
            movement += forward;
        if (keyboard.IsKeyDown(Keys.S) || keyboard.IsKeyDown(Keys.Down))
            movement -= forward;
        if (keyboard.IsKeyDown(Keys.D) || keyboard.IsKeyDown(Keys.Right))
            movement += right;
        if (keyboard.IsKeyDown(Keys.A) || keyboard.IsKeyDown(Keys.Left))
            movement -= right;

        float turnAmount = 1 - MathF.Exp(-8f * delta);
        player.Heading = InterpolateAngle(player.Heading, player.TargetHeading, turnAmount);

        if (movement.LengthSquared() > 0)
        {
            movement.Normalize();
            float acceleration = PlayerAcceleration
                * (turboActive ? TurboAccelerationMultiplier : 1f);
            player.Velocity += movement * acceleration * delta;
        }
        else
        {
            player.Velocity *= MathF.Exp(-2.2f * delta);
        }

        float maxSpeed = (PlayerSpeed + (player.Level - 1) * 2f)
            * (turboActive ? TurboSpeedMultiplier : 1f);
        if (player.Velocity.LengthSquared() > maxSpeed * maxSpeed)
            player.Velocity = Vector3.Normalize(player.Velocity) * maxSpeed;

        player.Position += player.Velocity * delta;
        ResolveShipMovement(player, 5.2f);
        ClampToArena(player);
    }

    private void UpdateBots(float delta)
    {
        foreach (Ship bot in ships.Where(ship => !ship.IsPlayer && ship.Alive))
        {
            Vector3 roamTarget = player.Alive
                ? player.Position
                : bot.Position + new Vector3(MathF.Sin(bot.Heading), 0, -MathF.Cos(bot.Heading)) * 18f;
            Vector3 towardPlayer = roamTarget - bot.Position;
            towardPlayer.Y = 0;
            float distance = towardPlayer.Length();
            if (distance < 0.1f)
                continue;

            Vector3 toward = towardPlayer / distance;
            Vector3 tangent = new Vector3(-toward.Z, 0, toward.X) * bot.OrbitDirection;
            Vector3 desiredDirection = distance > 29
                ? Vector3.Normalize(toward * 0.85f + tangent * 0.15f)
                : distance < 11
                    ? Vector3.Normalize(-toward * 0.7f + tangent * 0.65f)
                    : Vector3.Normalize(toward * 0.12f + tangent * 0.88f);

            Vector3 separation = Vector3.Zero;
            foreach (Ship other in ships.Where(other => other != bot && other.Alive))
            {
                Vector3 away = bot.Position - other.Position;
                away.Y = 0;
                float distanceSquared = away.LengthSquared();
                if (distanceSquared > 0.01f && distanceSquared < 64)
                    separation += away / distanceSquared * 9f;
            }

            Vector3 steering = desiredDirection * 14f + separation;
            if (Math.Abs(bot.Position.X) > ArenaHalfSize - 9)
                steering.X -= MathF.Sign(bot.Position.X) * 28f;
            if (Math.Abs(bot.Position.Z) > ArenaHalfSize - 9)
                steering.Z -= MathF.Sign(bot.Position.Z) * 28f;
            if (steering.LengthSquared() > 0.01f)
            {
                float desiredHeading = MathF.Atan2(steering.X, -steering.Z);
                bot.Heading = InterpolateAngle(bot.Heading, desiredHeading,
                    1 - MathF.Exp(-3.2f * delta));

                steering = Vector3.Normalize(steering);
                bot.Velocity += steering * (9f + bot.Index % 4) * delta;
            }

            float botSpeed = 8.5f + bot.Index % 4;
            if (bot.Velocity.LengthSquared() > botSpeed * botSpeed)
                bot.Velocity = Vector3.Normalize(bot.Velocity) * botSpeed;
            bot.Position += bot.Velocity * delta;
            bot.Velocity *= MathF.Exp(-0.15f * delta);
            ResolveShipMovement(bot, 4.5f);
            if (!bot.Alive)
                continue;

            bot.FireCooldown -= delta;
            if (player.Alive && bot.FireCooldown <= 0 && distance < 42 && bot.InvulnerableTime <= 0)
            {
                bot.FireCooldown = 1.3f + (bot.Index % 5) * 0.16f;
                Vector3 aim = player.Position + player.Velocity * Math.Min(distance / 25f, 0.8f) - bot.Position;
                Fire(bot, aim, false);
            }
            ClampToArena(bot);
        }
    }

    private void UpdateShots(float delta)
    {
        foreach (Shot shot in shots.ToArray())
        {
            Vector3 previousPosition = shot.Position;
            float travelDistance = Math.Min(shot.Speed * delta, shot.MaxRange - shot.TravelledDistance);
            shot.Position += shot.Direction * travelDistance;
            shot.TravelledDistance += travelDistance;
            shot.Lifetime -= delta;
            if (shot.Lifetime <= 0 || battlefield.BlocksShot(previousPosition, shot.Position))
            {
                shots.Remove(shot);
                continue;
            }

            Ship? target = ships.FirstOrDefault(ship =>
                ship != shot.Owner && ship.Alive
                && DistanceToSegmentSquared(ship.Position, previousPosition, shot.Position) < 3.2f * 3.2f);
            if (target is null)
            {
                if (shot.TravelledDistance >= shot.MaxRange)
                    shots.Remove(shot);
                continue;
            }

            shots.Remove(shot);
            if (target.InvulnerableTime <= 0)
            {
                target.Hull -= shot.Damage;
                if (target.Hull <= 0)
                {
                    target.Alive = false;
                    target.RespawnTime = target.IsPlayer ? PlayerRespawnDelay : 2.2f;
                    target.Velocity = Vector3.Zero;
                    if (shot.Owner.IsPlayer)
                    {
                        kills++;
                        int previousLevel = player.Level;
                        player.Experience += 35;
                        if (player.Level > previousLevel)
                        {
                            player.Hull = Math.Min(player.MaxHull, player.Hull + 25);
                            levelUpNoticeTime = 2.5f;
                        }
                    }
                    if (random.Next(100) < 70)
                        pickups.Add(new Pickup(target.Position, random.Next(10, 26), 20));
                }
            }
        }

        foreach (Ship bot in ships.Where(ship => !ship.IsPlayer && !ship.Alive).ToArray())
        {
            bot.RespawnTime -= delta;
            if (bot.RespawnTime <= 0)
                Respawn(bot);
        }
    }

    private void UpdatePickups(float delta)
    {
        foreach (Pickup pickup in pickups.ToArray())
        {
            pickup.Lifetime -= delta;
            if (pickup.Lifetime <= 0)
            {
                pickups.Remove(pickup);
                continue;
            }

            if (player.Alive && Vector3.DistanceSquared(player.Position, pickup.Position) < 3.4f * 3.4f)
            {
                int previousLevel = player.Level;
                player.Hull = Math.Min(player.MaxHull, player.Hull + pickup.Value);
                crystals++;
                player.Experience += pickup.Experience;
                if (player.Level > previousLevel)
                {
                    player.Hull = Math.Min(player.MaxHull, player.Hull + 25);
                    levelUpNoticeTime = 2.5f;
                }
                pickups.Remove(pickup);
            }
        }
    }

    private void UpdateCooldowns(float delta)
    {
        burstCooldown = Math.Max(0, burstCooldown - delta);
        if (reloadTimeRemaining > 0)
        {
            reloadTimeRemaining = Math.Max(0, reloadTimeRemaining - delta);
            if (reloadTimeRemaining == 0)
                playerAmmo = PlayerMagazineSize;
        }
        foreach (Ship ship in ships)
        {
            ship.InvulnerableTime = Math.Max(0, ship.InvulnerableTime - delta);
        }
    }

    private void UpdateInputFire(KeyboardState keyboard, MouseState mouse, float delta)
    {
        if (!player.Alive)
            return;

        player.FireCooldown = Math.Max(0, player.FireCooldown - delta);

        if (mouse.RightButton == ButtonState.Pressed && previousMouse.RightButton == ButtonState.Released)
            StartReload();

        if (reloadTimeRemaining > 0)
            return;

        bool burstPressed = keyboard.IsKeyDown(Keys.Space) && previousKeyboard.IsKeyUp(Keys.Space);
        if (burstPressed && burstCooldown <= 0)
        {
            if (playerAmmo >= 3)
            {
                Vector3 direction = AimDirection();
                Fire(player, Rotate(direction, -0.17f), true);
                Fire(player, direction, true);
                Fire(player, Rotate(direction, 0.17f), true);
                playerAmmo -= 3;
                player.FireCooldown = Math.Max(0.075f, 0.18f - (player.Level - 1) * 0.025f);
                burstCooldown = 2.5f;
            }
            else
                StartReload();
            return;
        }

        if (mouse.LeftButton == ButtonState.Pressed && playerAmmo > 0 && player.FireCooldown <= 0)
        {
            Fire(player, AimDirection(), false);
            playerAmmo--;
            player.FireCooldown = Math.Max(0.075f, 0.18f - (player.Level - 1) * 0.025f);
            if (playerAmmo == 0)
                StartReload();
        }
    }

    private void UpdateTurboInput(KeyboardState keyboard, float delta)
    {
        bool held = keyboard.IsKeyDown(Keys.Q);
        turboActive = held && player.Alive && turboTimeRemaining > 0;
        if (turboActive)
        {
            turboTimeRemaining = Math.Max(0, turboTimeRemaining - delta);
            turboActive = turboTimeRemaining > 0;
        }
        else if (!held)
            turboTimeRemaining = Math.Min(TurboDuration,
                turboTimeRemaining + TurboDuration / TurboRechargeDuration * delta);

        turboRechargeRemaining = TurboRechargeDuration
            * (1f - turboTimeRemaining / TurboDuration);
    }

    private void StartReload()
    {
        if (reloadTimeRemaining > 0 || playerAmmo == PlayerMagazineSize)
            return;

        reloadTimeRemaining = PlayerReloadDuration;
    }

    private Vector3 AimDirection()
    {
        Vector3 direction = aimPoint - player.Position;
        direction.Y = 0;
        return direction.LengthSquared() < 0.01f
            ? new Vector3(MathF.Sin(player.Heading), 0, -MathF.Cos(player.Heading))
            : Vector3.Normalize(direction);
    }

    private static Vector3 Rotate(Vector3 direction, float radians)
    {
        return Vector3.Transform(direction, Matrix.CreateRotationY(radians));
    }

    private void Fire(Ship owner, Vector3 direction, bool burst)
    {
        direction.Y = 0;
        if (direction.LengthSquared() < 0.01f)
            return;
        direction.Normalize();

        Vector3 side = new(direction.Z, 0, -direction.X);
        Vector3 muzzle = owner.Position + direction * 2.8f;
        if (burst)
            muzzle += side * 0.55f;
        shots.Add(new Shot(owner, muzzle, direction, owner.IsPlayer ? 43 + owner.Level * 2 : 24,
            owner.IsPlayer ? 28 + (owner.Level - 1) * 5 : 12,
            owner.IsPlayer ? Rgb(111, 226, 255) : Rgb(255, 112, 50),
            owner.IsPlayer ? 0.31f : 0.27f,
            owner.IsPlayer ? 55f : 40f));
    }

    private void ResolveShipMovement(Ship ship, float collisionRadius)
    {
        Vector3 position = ship.Position;
        Vector3 velocity = ship.Velocity;
        bool hitBuilding = battlefield.ResolveShipCollision(ref position, ref velocity, collisionRadius);
        ship.Position = position;
        ship.Velocity = velocity;
        if (hitBuilding)
            CrashShip(ship, null);
    }

    private void ResolveShipCollisions()
    {
        for (int firstIndex = 0; firstIndex < ships.Count; firstIndex++)
        {
            Ship first = ships[firstIndex];
            if (!first.Alive)
                continue;

            for (int secondIndex = firstIndex + 1; secondIndex < ships.Count; secondIndex++)
            {
                Ship second = ships[secondIndex];
                if (!second.Alive)
                    continue;

                Vector3 separation = first.Position - second.Position;
                separation.Y = 0;
                float minimumDistance = (first.IsPlayer ? 5.2f : 3.8f)
                    + (second.IsPlayer ? 5.2f : 3.8f);
                float distanceSquared = separation.LengthSquared();
                if (distanceSquared >= minimumDistance * minimumDistance)
                    continue;

                Vector3 normal = distanceSquared > 0.0001f
                    ? separation / MathF.Sqrt(distanceSquared)
                    : Vector3.UnitX;
                float distance = MathF.Sqrt(distanceSquared);
                float overlap = minimumDistance - distance;
                first.Position += normal * (overlap * 0.5f);
                second.Position -= normal * (overlap * 0.5f);

                CrashShip(first, second.IsPlayer ? second : null);
                CrashShip(second, first.IsPlayer ? first : null);
            }
        }
    }

    private void CrashShip(Ship victim, Ship? attacker)
    {
        if (!victim.Alive)
            return;

        victim.Alive = false;
        victim.Hull = 0;
        victim.RespawnTime = victim.IsPlayer ? PlayerRespawnDelay : 2.2f;
        victim.Velocity = Vector3.Zero;

        if (attacker?.IsPlayer == true && !victim.IsPlayer)
        {
            kills++;
            int previousLevel = player.Level;
            player.Experience += 35;
            if (player.Level > previousLevel)
            {
                player.Hull = Math.Min(player.MaxHull, player.Hull + 25);
                levelUpNoticeTime = 2.5f;
            }
        }

        if (!victim.IsPlayer && random.Next(100) < 70)
            pickups.Add(new Pickup(victim.Position, random.Next(10, 26), 20));
    }

    private void DrawTurboEffects()
    {
        if (!turboActive || !player.Alive)
            return;

        float pulse = 0.5f + 0.5f * MathF.Sin(elapsed * 24f);
        float length = 11f + pulse * 5f;
        Vector3 forward = new(MathF.Sin(player.Heading), 0, -MathF.Cos(player.Heading));
        Vector3 backward = -forward;
        Vector3 right = new(MathF.Cos(player.Heading), 0, MathF.Sin(player.Heading));
        var vertices = new List<VertexPositionColor>(2400);
        Vector3 viewDirection = Vector3.Normalize(player.Position - cameraPosition);
        Vector3 viewRight = Vector3.Cross(viewDirection, Vector3.Up);
        if (viewRight.LengthSquared() < 0.001f)
            viewRight = right;
        else
            viewRight.Normalize();
        Vector3 viewUp = Vector3.Normalize(Vector3.Cross(viewRight, viewDirection));

        for (int engine = -1; engine <= 1; engine += 2)
        {
            Vector3 nozzle = player.Position + backward * 4.12f
                + right * (engine * 1.2f) + Vector3.Up * 0.12f;
            ShipMesh.AddFlameShell(vertices, nozzle, backward, viewRight, viewUp, length,
                0.78f + pulse * 0.1f, new Color(255, 133, 57, 118), elapsed + engine);
            ShipMesh.AddFlameShell(vertices, nozzle + Vector3.Up * 0.025f, backward,
                viewRight, viewUp, length * 0.9f, 0.48f + pulse * 0.06f,
                new Color(55, 169, 255, 218), elapsed * 1.13f + engine);
            ShipMesh.AddFlameShell(vertices, nozzle + Vector3.Up * 0.045f, backward,
                viewRight, viewUp, length * 0.68f, 0.24f + pulse * 0.025f,
                new Color(224, 245, 255, 248), elapsed * 1.31f + engine);
            ShipMesh.AddFlameShell(vertices, nozzle + Vector3.Up * 0.06f, backward,
                viewRight, viewUp, length * 0.38f, 0.105f + pulse * 0.012f,
                new Color(255, 255, 241, 255), elapsed * 1.7f + engine);
        }

        DrawGlowTriangles(vertices);
    }

    private void ClampToArena(Ship ship)
    {
        float x = MathHelper.Clamp(ship.Position.X, -ArenaHalfSize, ArenaHalfSize);
        float z = MathHelper.Clamp(ship.Position.Z, -ArenaHalfSize, ArenaHalfSize);
        Vector3 velocity = ship.Velocity;
        if (x != ship.Position.X)
            velocity.X = 0;
        if (z != ship.Position.Z)
            velocity.Z = 0;
        ship.Velocity = velocity;
        ship.Position = new Vector3(x, 0, z);
    }

    private static float InterpolateAngle(float current, float target, float amount)
    {
        float delta = MathHelper.WrapAngle(target - current);
        return current + delta * amount;
    }

    private void ResetBots()
    {
        for (int i = 0; i < 10; i++)
        {
            ships.Add(new Ship($"RAIDER {i + 1}", RandomPosition(), (float)random.NextDouble() * MathHelper.TwoPi,
                false, i % 2 == 0 ? Rgb(246, 103, 55) : Rgb(153, 183, 197))
            {
                Index = i,
                Hull = 65,
                OrbitDirection = i % 2 == 0 ? 1 : -1,
                FireCooldown = 0.8f + i * 0.11f
            });
        }
    }

    private void Respawn(Ship bot)
    {
        bot.Position = RandomPosition();
        bot.Hull = 65;
        bot.Alive = true;
        bot.InvulnerableTime = 1.2f;
        bot.Velocity = Vector3.Zero;
        bot.FireCooldown = 0.6f + bot.Index * 0.08f;
    }

    private void RespawnPlayer()
    {
        player.Position = FindSafeRespawnPosition();
        player.Velocity = Vector3.Zero;
        player.Hull = player.MaxHull;
        player.Alive = true;
        player.InvulnerableTime = 1.6f;
        player.FireCooldown = 0;
        playerAmmo = PlayerMagazineSize;
        reloadTimeRemaining = 0;
        turboTimeRemaining = TurboDuration;
        turboRechargeRemaining = 0;
        turboActive = false;
    }

    private Vector3 FindSafeRespawnPosition()
    {
        Vector3 position = Vector3.Zero;
        float safestDistance = -1;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector3 candidate = RandomPosition();
            float nearestEnemy = ships
                .Where(ship => !ship.IsPlayer && ship.Alive)
                .Select(ship => Vector3.DistanceSquared(candidate, ship.Position))
                .DefaultIfEmpty(float.MaxValue)
                .Min();
            if (nearestEnemy > safestDistance)
            {
                position = candidate;
                safestDistance = nearestEnemy;
            }
            if (nearestEnemy >= 24 * 24)
                break;
        }
        return position;
    }

    private static float DistanceToSegmentSquared(Vector3 point, Vector3 start, Vector3 end)
    {
        Vector3 segment = end - start;
        float lengthSquared = segment.LengthSquared();
        if (lengthSquared < 0.0001f)
            return Vector3.DistanceSquared(point, start);

        float amount = MathHelper.Clamp(Vector3.Dot(point - start, segment) / lengthSquared, 0, 1);
        Vector3 closest = start + segment * amount;
        return Vector3.DistanceSquared(point, closest);
    }

    private Vector3 RandomPosition()
    {
        float margin = ArenaHalfSize - 12;
        for (int attempt = 0; attempt < 128; attempt++)
        {
            Vector3 candidate = new(
                (float)(random.NextDouble() * margin * 2 - margin),
                0,
                (float)(random.NextDouble() * margin * 2 - margin));
            if (battlefield.IsClear(candidate, 8))
                return candidate;
        }

        return new Vector3(ArenaHalfSize - 16, 0, ArenaHalfSize - 16);
    }

    private void Restart()
    {
        ships.Clear();
        shots.Clear();
        pickups.Clear();
        player.Position = new Vector3(ArenaHalfSize - 32, 0, ArenaHalfSize - 32);
        player.Heading = 0;
        player.Hull = PlayerMaxHull;
        player.Experience = 0;
        player.Alive = true;
        player.RespawnTime = 0;
        player.InvulnerableTime = 0;
        player.FireCooldown = 0;
        playerAmmo = PlayerMagazineSize;
        reloadTimeRemaining = 0;
        burstCooldown = 0;
        turboTimeRemaining = TurboDuration;
        turboRechargeRemaining = 0;
        turboActive = false;
        kills = 0;
        crystals = 0;
        ships.Add(player);
        ResetBots();
    }

    protected override void Draw(GameTime gameTime)
    {
        Program.FirstFrameRendered = true;
        GraphicsDevice.Clear(Rgb(6, 12, 24));
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;

        DrawArena();
        battlefield.Draw(GraphicsDevice, effect, view, projection);
        DrawShipShadows();
        DrawPickups();
        DrawShips();
        DrawTurboEffects();
        DrawShots();
        DrawHud();

        base.Draw(gameTime);
    }

    private void DrawShipShadows()
    {
        var vertices = new List<VertexPositionColor>(ships.Count * 42);
        const float groundHeight = -0.035f;
        const int segments = 20;

        foreach (Ship ship in ships)
        {
            if (!ship.Alive)
                continue;

            Vector3 forward = new(MathF.Sin(ship.Heading), 0, -MathF.Cos(ship.Heading));
            Vector3 right = new(MathF.Cos(ship.Heading), 0, MathF.Sin(ship.Heading));
            Vector3 center = new(ship.Position.X, groundHeight, ship.Position.Z);
            Vector3[] silhouette =
            {
                center + forward * 5.2f,
                center + forward * 1.15f + right * 5.1f,
                center - forward * 1.5f + right * 1.65f,
                center - forward * 4.25f + right * 1.9f,
                center - forward * 4.25f - right * 1.9f,
                center - forward * 1.5f - right * 1.65f,
                center + forward * 1.15f - right * 5.1f
            };
            Color silhouetteColor = Rgba(5, 9, 14, ship.IsPlayer ? (byte)58 : (byte)42);
            for (int i = 1; i < silhouette.Length - 1; i++)
                AddTri(vertices, silhouette[0], silhouette[i], silhouette[i + 1], silhouetteColor);

            Vector3 previousInner = center + right * 4.8f;
            Vector3 previousOuter = center + right * 8.2f;
            Color innerColor = Rgba(5, 9, 14, ship.IsPlayer ? (byte)42 : (byte)30);
            Color outerColor = Rgba(5, 9, 14, 0);
            for (int segment = 1; segment <= segments; segment++)
            {
                float angle = MathHelper.TwoPi * segment / segments;
                Vector3 direction = right * MathF.Cos(angle) + forward * MathF.Sin(angle);
                Vector3 inner = center + direction * 4.8f;
                Vector3 outer = center + direction * 8.2f;
                AddGradientQuad(vertices, previousInner, previousOuter, outer, inner,
                    innerColor, outerColor, outerColor, innerColor);
                previousInner = inner;
                previousOuter = outer;
            }
        }

        if (vertices.Count == 0)
            return;

        GraphicsDevice.BlendState = BlendState.NonPremultiplied;
        GraphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(
                PrimitiveType.TriangleList, vertices.ToArray(), 0, vertices.Count / 3);
        }
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private void DrawArena()
    {
        DrawTriangles(new List<VertexPositionColor>
        {
            new(new Vector3(-ArenaHalfSize, -0.15f, -ArenaHalfSize), Rgb(10, 20, 32)),
            new(new Vector3(ArenaHalfSize, -0.15f, -ArenaHalfSize), Rgb(10, 20, 32)),
            new(new Vector3(ArenaHalfSize, -0.15f, ArenaHalfSize), Rgb(10, 20, 32)),
            new(new Vector3(-ArenaHalfSize, -0.15f, -ArenaHalfSize), Rgb(10, 20, 32)),
            new(new Vector3(ArenaHalfSize, -0.15f, ArenaHalfSize), Rgb(10, 20, 32)),
            new(new Vector3(-ArenaHalfSize, -0.15f, ArenaHalfSize), Rgb(10, 20, 32))
        });

        DrawBattlefieldRoads();
        DrawArenaPlatforms();
        DrawArenaMarkings();

        var vertices = new List<VertexPositionColor>();
        DrawPerimeterMarkers(vertices);
        DrawImpactScars(vertices);
        DrawLines(vertices);
    }

    private void DrawBattlefieldRoads()
    {
        var roads = new List<VertexPositionColor>();
        var streetBands = new (float Center, float Width)[]
        {
            (-120, 14),
            (0, 22),
            (120, 14)
        };
        Color asphalt = Rgb(16, 27, 36);

        foreach ((float center, float width) in streetBands)
            AddGroundRect(roads, 0, center, ArenaHalfSize * 2, width, -0.08f, asphalt);

        foreach ((float centerX, float width) in streetBands)
        {
            float segmentStart = -ArenaHalfSize;
            foreach ((float crossingZ, float crossingWidth) in streetBands)
            {
                float crossingStart = crossingZ - crossingWidth / 2;
                float crossingEnd = crossingZ + crossingWidth / 2;
                if (crossingStart > segmentStart)
                    AddGroundRect(roads, centerX, (segmentStart + crossingStart) / 2,
                        width, crossingStart - segmentStart, -0.08f, asphalt);
                segmentStart = Math.Max(segmentStart, crossingEnd);
            }

            if (segmentStart < ArenaHalfSize)
                AddGroundRect(roads, centerX, (segmentStart + ArenaHalfSize) / 2,
                    width, ArenaHalfSize - segmentStart, -0.08f, asphalt);
        }

        DrawTriangles(roads);

        var markings = new List<VertexPositionColor>();
        Color lane = Rgb(160, 133, 87);
        foreach ((float center, float width) in streetBands)
        {
            AddRoadCenterline(markings, center, width, streetBands, true, lane);
            AddRoadCenterline(markings, center, width, streetBands, false, lane);
        }

        DrawLines(markings);
    }

    private static void AddRoadCenterline(
        List<VertexPositionColor> vertices,
        float roadCenter,
        float roadWidth,
        (float Center, float Width)[] crossingRoads,
        bool horizontal,
        Color color)
    {
        const float dashLength = 9f;
        const float dashGap = 18f;
        const float intersectionMargin = 2f;

        for (float start = -ArenaHalfSize + 12; start < ArenaHalfSize - 12; start += dashLength + dashGap)
        {
            float end = Math.Min(start + dashLength, ArenaHalfSize - 12);
            float midpoint = (start + end) / 2;
            bool insideIntersection = crossingRoads.Any(crossing =>
                Math.Abs(midpoint - crossing.Center) < (crossing.Width + roadWidth) / 2 + intersectionMargin);
            if (insideIntersection)
                continue;

            Vector3 dashStart = horizontal
                ? new Vector3(start, 0.015f, roadCenter)
                : new Vector3(roadCenter, 0.015f, start);
            Vector3 dashEnd = horizontal
                ? new Vector3(end, 0.015f, roadCenter)
                : new Vector3(roadCenter, 0.015f, end);
            AddLine(vertices, dashStart, dashEnd, color);
        }
    }

    private void DrawPerimeterMarkers(List<VertexPositionColor> vertices)
    {
        Color boundary = Rgb(116, 67, 48);
        for (float offset = -ArenaHalfSize; offset < ArenaHalfSize; offset += 24)
        {
            float end = Math.Min(offset + 8, ArenaHalfSize);
            AddLine(vertices, new Vector3(offset, 0.04f, -ArenaHalfSize), new Vector3(end, 0.04f, -ArenaHalfSize), boundary);
            AddLine(vertices, new Vector3(offset, 0.04f, ArenaHalfSize), new Vector3(end, 0.04f, ArenaHalfSize), boundary);
            AddLine(vertices, new Vector3(-ArenaHalfSize, 0.04f, offset), new Vector3(-ArenaHalfSize, 0.04f, end), boundary);
            AddLine(vertices, new Vector3(ArenaHalfSize, 0.04f, offset), new Vector3(ArenaHalfSize, 0.04f, end), boundary);
        }
    }

    private static void DrawImpactScars(List<VertexPositionColor> vertices)
    {
        Vector3[] scarPath =
        {
            new(-52, 0.025f, -72), new(-48, 0.025f, -68), new(-50, 0.025f, -63),
            new(-44, 0.025f, -59), new(-47, 0.025f, -54)
        };
        Color scar = Rgb(53, 56, 55);
        for (int i = 0; i < scarPath.Length - 1; i++)
            AddLine(vertices, scarPath[i], scarPath[i + 1], scar);

        Vector3[] secondScar =
        {
            new(68, 0.025f, 53), new(63, 0.025f, 58), new(65, 0.025f, 64),
            new(59, 0.025f, 70)
        };
        for (int i = 0; i < secondScar.Length - 1; i++)
            AddLine(vertices, secondScar[i], secondScar[i + 1], scar);
    }

    private void DrawArenaPlatforms()
    {
        var surfaces = new List<VertexPositionColor>();
        var markings = new List<VertexPositionColor>();
        Color padSurface = Rgb(15, 29, 39);
        Color padEdge = Rgb(47, 76, 91);
        Color warning = Rgb(111, 73, 52);

        for (int xSign = -1; xSign <= 1; xSign += 2)
        for (int zSign = -1; zSign <= 1; zSign += 2)
        {
            float centerX = xSign * 180;
            float centerZ = zSign * 180;
            AddGroundDisc(surfaces, centerX, centerZ, 10, -0.08f, padSurface, 48);
            AddGroundRing(markings, centerX, centerZ, 10, 0.025f, padEdge, 48);
            AddGroundRing(markings, centerX, centerZ, 8.3f, 0.03f, warning, 40);
            AddGroundRing(markings, centerX, centerZ, 1.4f, 0.035f, warning, 20);

            for (int marker = -1; marker <= 1; marker += 2)
            {
                AddLine(markings,
                    new Vector3(centerX + marker * 3.2f, 0.035f, centerZ - 1.8f),
                    new Vector3(centerX + marker * 3.2f, 0.035f, centerZ + 1.8f),
                    padEdge);
            }
        }

        DrawTriangles(surfaces);
        DrawLines(markings);
    }

    private void DrawArenaMarkings()
    {
        var vertices = new List<VertexPositionColor>();
        Color ringColor = Rgb(50, 86, 105);
        Color laneColor = Rgb(38, 67, 83);

        AddRing(vertices, 27, 0.035f, ringColor, 64);
        AddRing(vertices, 21, 0.035f, laneColor, 64);

        for (int i = 0; i < 8; i++)
        {
            float angle = MathHelper.TwoPi * i / 8;
            Vector3 direction = new(MathF.Cos(angle), 0, MathF.Sin(angle));
            AddLine(vertices, direction * 30 + Vector3.Up * 0.035f,
                direction * 37 + Vector3.Up * 0.035f, laneColor);
        }

        AddRing(vertices, 8, 0.04f, Rgb(81, 118, 137), 32);
        AddRing(vertices, 3.5f, 0.04f, Rgb(104, 75, 58), 24);
        DrawLines(vertices);
    }

    private void AddRing(
        List<VertexPositionColor> vertices,
        float radius,
        float height,
        Color color,
        int segments)
    {
        for (int i = 0; i < segments; i++)
        {
            float start = MathHelper.TwoPi * i / segments;
            float end = MathHelper.TwoPi * (i + 1) / segments;
            AddLine(vertices,
                new Vector3(MathF.Cos(start) * radius, height, MathF.Sin(start) * radius),
                new Vector3(MathF.Cos(end) * radius, height, MathF.Sin(end) * radius),
                color);
        }
    }

    private static void AddGroundRect(
        List<VertexPositionColor> vertices,
        float centerX,
        float centerZ,
        float width,
        float depth,
        float height,
        Color color)
    {
        float halfWidth = width / 2;
        float halfDepth = depth / 2;
        Vector3 a = new(centerX - halfWidth, height, centerZ - halfDepth);
        Vector3 b = new(centerX + halfWidth, height, centerZ - halfDepth);
        Vector3 c = new(centerX + halfWidth, height, centerZ + halfDepth);
        Vector3 d = new(centerX - halfWidth, height, centerZ + halfDepth);
        AddQuad(vertices, a, b, c, d, color);
    }

    private static void AddGroundDisc(
        List<VertexPositionColor> vertices,
        float centerX,
        float centerZ,
        float radius,
        float height,
        Color color,
        int segments)
    {
        Vector3 center = new(centerX, height, centerZ);
        for (int i = 0; i < segments; i++)
        {
            float start = MathHelper.TwoPi * i / segments;
            float end = MathHelper.TwoPi * (i + 1) / segments;
            Vector3 a = center + new Vector3(MathF.Cos(start) * radius, 0, MathF.Sin(start) * radius);
            Vector3 b = center + new Vector3(MathF.Cos(end) * radius, 0, MathF.Sin(end) * radius);
            AddTri(vertices, center, a, b, color);
        }
    }

    private static void AddGroundRing(
        List<VertexPositionColor> vertices,
        float centerX,
        float centerZ,
        float radius,
        float height,
        Color color,
        int segments)
    {
        for (int i = 0; i < segments; i++)
        {
            float start = MathHelper.TwoPi * i / segments;
            float end = MathHelper.TwoPi * (i + 1) / segments;
            AddLine(vertices,
                new Vector3(centerX + MathF.Cos(start) * radius, height, centerZ + MathF.Sin(start) * radius),
                new Vector3(centerX + MathF.Cos(end) * radius, height, centerZ + MathF.Sin(end) * radius),
                color);
        }
    }

    private void DrawLines(List<VertexPositionColor> vertices)
    {
        if (vertices.Count == 0)
            return;

        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.LineList, vertices.ToArray(), 0, vertices.Count / 2);
        }
    }

    private void DrawShips()
    {
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;
        foreach (Ship ship in ships.Where(ship => ship.Alive))
        {
            float scale = ship.IsPlayer
                ? 1f + (ship.Level - 1) * 0.08f
                : 0.72f;
            effect.World = Matrix.CreateScale(scale)
                * Matrix.CreateRotationY(-ship.Heading)
                * Matrix.CreateTranslation(ship.Position);
            ShipMesh model = ship.IsPlayer ? playerModel : botModel;
            ShipMesh.ConfigureTexturedLighting(effect, aircraftTexture);
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                model.Draw(GraphicsDevice);
            }
            effect.TextureEnabled = false;
            effect.LightingEnabled = false;
            effect.Texture = null;

            if (ship.InvulnerableTime > 0)
                DrawShield(ship);
        }
        GraphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
    }

    private void DrawShield(Ship ship)
    {
        const int segments = 32;
        var vertices = new List<VertexPositionColor>(segments * 2);
        float radius = ship.IsPlayer ? 5.3f : 4.2f;
        Color color = ship.IsPlayer ? Rgb(86, 220, 255) : Rgb(255, 183, 105);
        for (int i = 0; i < segments; i++)
        {
            float start = MathHelper.TwoPi * i / segments;
            float end = MathHelper.TwoPi * (i + 1) / segments;
            Vector3 a = ship.Position + new Vector3(MathF.Cos(start) * radius, 0.22f, MathF.Sin(start) * radius);
            Vector3 b = ship.Position + new Vector3(MathF.Cos(end) * radius, 0.22f, MathF.Sin(end) * radius);
            AddLine(vertices, a, b, color);
        }

        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.LineList, vertices.ToArray(), 0, segments);
        }
    }

    private void DrawShots()
    {
        var vertices = new List<VertexPositionColor>();
        Vector3 cameraDirection = Vector3.Normalize(cameraPosition - player.Position);
        foreach (Shot shot in shots)
        {
            Vector3 billboardSide = Vector3.Cross(shot.Direction, cameraDirection);
            if (billboardSide.LengthSquared() < 0.001f)
                billboardSide = Vector3.Up;
            else
                billboardSide.Normalize();

            Vector3 center = shot.Position + Vector3.Up * 2.1f;
            float pulse = 0.88f + MathF.Sin(elapsed * 42 + shot.Position.X * 3) * 0.12f;
            float trailLength = shot.Owner.IsPlayer ? 3.6f : 3.1f;
            Vector3 start = center - shot.Direction * trailLength;
            Vector3 end = center + shot.Direction * 1.3f;

            Vector3 secondSide = Vector3.Normalize(Vector3.Cross(shot.Direction, billboardSide));
            Color glow = new(shot.Color.R, shot.Color.G, shot.Color.B, (byte)52);
            Color body = new(shot.Color.R, shot.Color.G, shot.Color.B, (byte)210);
            Color fading = new(shot.Color.R, shot.Color.G, shot.Color.B, (byte)0);
            Color core = shot.Owner.IsPlayer ? new Color(226, 251, 255, 255)
                : new Color(255, 230, 196, 255);
            DrawBeamRibbon(vertices, start, end, billboardSide, secondSide,
                shot.Width * 2.4f * pulse, fading, glow);
            DrawBeamRibbon(vertices, start + Vector3.Up * 0.025f, end + Vector3.Up * 0.025f,
                billboardSide, secondSide, shot.Width * 0.86f * pulse, fading, body);
            DrawBeamRibbon(vertices, start + Vector3.Up * 0.045f, end + Vector3.Up * 0.045f,
                billboardSide, secondSide, shot.Width * 0.28f * pulse, fading, core);
        }

        DrawGlowTriangles(vertices);
    }

    private static void DrawBeamRibbon(
        List<VertexPositionColor> vertices,
        Vector3 start,
        Vector3 end,
        Vector3 sideA,
        Vector3 sideB,
        float halfWidth,
        Color startColor,
        Color endColor)
    {
        AddGradientQuad(vertices,
            start - sideA * halfWidth,
            start + sideA * halfWidth,
            end + sideA * halfWidth * 0.22f,
            end - sideA * halfWidth * 0.22f,
            startColor, startColor, endColor, endColor);
        AddGradientQuad(vertices,
            start - sideB * halfWidth,
            start + sideB * halfWidth,
            end + sideB * halfWidth * 0.22f,
            end - sideB * halfWidth * 0.22f,
            startColor, startColor, endColor, endColor);
    }

    private void DrawGlowTriangles(List<VertexPositionColor> vertices)
    {
        if (vertices.Count == 0)
            return;

        GraphicsDevice.BlendState = BlendState.Additive;
        GraphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(
                PrimitiveType.TriangleList, vertices.ToArray(), 0, vertices.Count / 3);
        }
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private static void AddGradientQuad(
        List<VertexPositionColor> vertices,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Color colorA,
        Color colorB,
        Color colorC,
        Color colorD)
    {
        vertices.Add(new VertexPositionColor(a, colorA));
        vertices.Add(new VertexPositionColor(b, colorB));
        vertices.Add(new VertexPositionColor(c, colorC));
        vertices.Add(new VertexPositionColor(a, colorA));
        vertices.Add(new VertexPositionColor(c, colorC));
        vertices.Add(new VertexPositionColor(d, colorD));
    }

    private void DrawPickups()
    {
        var vertices = new List<VertexPositionColor>();
        foreach (Pickup pickup in pickups)
        {
            float pulse = 0.8f + 0.2f * MathF.Sin(elapsed * 5 + pickup.Position.X);
            float radius = 0.55f * pulse;
            Vector3 center = pickup.Position + Vector3.Up * (0.8f + pulse * 0.25f);
            Vector3 top = center + Vector3.Up * radius;
            Vector3 bottom = center - Vector3.Up * radius;
            Vector3 left = center + Vector3.Left * radius;
            Vector3 right = center + Vector3.Right * radius;
            Vector3 front = center + Vector3.Forward * radius;
            Vector3 back = center + Vector3.Backward * radius;
            Color cyan = Rgb(104, 221, 255);
            AddTri(vertices, top, left, front, cyan);
            AddTri(vertices, top, front, right, cyan);
            AddTri(vertices, top, right, back, Rgb(189, 248, 255));
            AddTri(vertices, top, back, left, Rgb(166, 236, 255));
            AddTri(vertices, bottom, front, left, Rgb(39, 137, 186));
            AddTri(vertices, bottom, right, front, Rgb(47, 154, 197));
            AddTri(vertices, bottom, back, right, Rgb(35, 122, 169));
            AddTri(vertices, bottom, left, back, Rgb(43, 143, 180));
        }
        DrawTriangles(vertices);
    }

    private void DrawTriangles(List<VertexPositionColor> vertices)
    {
        if (vertices.Count == 0)
            return;
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, vertices.ToArray(), 0, vertices.Count / 3);
        }
    }

    private void DrawHud()
    {
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        DrawPanel(new Rectangle(24, 22, 410, 158), Rgba(9, 17, 30, 218));
        DrawText("AERO ARENA 3D", new Vector2(42, 34), 2, Rgb(111, 221, 255));
        DrawText("PILOT  //  HEAVY ASSAULT", new Vector2(42, 57), 1, Rgb(184, 203, 218));
        DrawText($"KILLS {kills:00}  CRYSTALS {crystals:00}  LEVEL {player.Level}", new Vector2(42, 77), 1,
            Rgb(255, 175, 96));
        string lifeLabel = player.Alive
            ? $"LIFE  {player.Hull:000}"
            : $"RESPAWNING  {Math.Max(0, player.RespawnTime).ToString("0.0", CultureInfo.InvariantCulture)}S";
        DrawText(lifeLabel, new Vector2(42, 99), 1, Rgb(184, 203, 218));
        DrawBar(new Rectangle(95, 102, 210, 8), player.Hull / (float)player.MaxHull,
            player.Alive ? Rgb(62, 208, 245) : Rgb(255, 114, 59));
        DrawText($"XP {player.Experience}/{player.NextLevelExperience}", new Vector2(42, 114), 1, Rgb(184, 203, 218));
        DrawBar(new Rectangle(150, 117, 155, 6), player.ExperienceProgress, Rgb(255, 167, 65));
        string ammoLabel = reloadTimeRemaining > 0
            ? $"RELOADING {reloadTimeRemaining.ToString("0.0", CultureInfo.InvariantCulture)}S"
            : $"AMMO {playerAmmo:00}/{PlayerMagazineSize:00}";
        DrawText(ammoLabel, new Vector2(42, 130), 1,
            reloadTimeRemaining > 0 ? Rgb(255, 186, 84) : Rgb(184, 203, 218));
        DrawBar(new Rectangle(150, 137, 155, 6),
            reloadTimeRemaining > 0 ? 1 - reloadTimeRemaining / PlayerReloadDuration
                : playerAmmo / (float)PlayerMagazineSize,
            reloadTimeRemaining > 0 ? Rgb(255, 167, 65) : Rgb(111, 221, 255));
        string turboLabel = turboActive
            ? "TURBO ACTIVE"
            : turboRechargeRemaining > 0
                ? $"TURBO RECHARGE {turboRechargeRemaining.ToString("0.0", CultureInfo.InvariantCulture)}S"
                : "TURBO READY";
        DrawText(turboLabel, new Vector2(42, 148), 1,
            turboActive ? Rgb(111, 221, 255)
                : turboRechargeRemaining > 0 ? Rgb(180, 193, 205) : Rgb(125, 231, 165));
        float turboProgress = turboTimeRemaining / TurboDuration;
        DrawBar(new Rectangle(150, 155, 155, 6), turboProgress,
            turboActive ? Rgb(255, 183, 86) : Rgb(111, 221, 255));

        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        DrawPanel(new Rectangle(24, height - 58, width - 48, 38), Rgba(9, 17, 30, 204));
        DrawText("WASD MOVE     MOUSE AIM     LEFT CLICK FIRE     RIGHT CLICK RELOAD     HOLD Q TURBO     SPACE BURST     R RESTART     ESC QUIT",
            new Vector2(42, height - 46), 1, Rgb(190, 208, 222));
        DrawText(burstCooldown <= 0 ? "BURST READY" : $"BURST {burstCooldown.ToString("0.0", CultureInfo.InvariantCulture)}S",
            new Vector2(width - 177, 42), 1, burstCooldown <= 0 ? Rgb(255, 186, 84) : Rgb(180, 193, 205));
        DrawBar(new Rectangle(width - 184, 61, 160, 5),
            burstCooldown <= 0 ? 1f : 1 - burstCooldown / 2.5f,
            burstCooldown <= 0 ? Rgb(255, 186, 84) : Rgb(255, 114, 59));
        if (levelUpNoticeTime > 0)
        {
            DrawPanel(new Rectangle(width / 2 - 115, 34, 230, 42), Rgba(37, 24, 13, 225));
            DrawText($"LEVEL UP  {player.Level}", new Vector2(width / 2 - 92, 48), 2, Rgb(255, 189, 79));
        }
        DrawRadar(width - 190, 86, 164);
        spriteBatch.End();
    }

    private void DrawRadar(int x, int y, int size)
    {
        DrawPanel(new Rectangle(x, y, size, size), Rgba(8, 17, 29, 228));
        spriteBatch.Draw(pixel, new Rectangle(x + 8, y + 8, size - 16, size - 16), Rgb(14, 30, 43));

        int mapSize = size - 22;
        int mapX = x + 11;
        int mapY = y + 11;
        float scale = mapSize / (ArenaHalfSize * 2);

        foreach (Ship ship in ships.Where(ship => ship.Alive))
        {
            int pointX = mapX + (int)((ship.Position.X + ArenaHalfSize) * scale);
            int pointY = mapY + (int)((ship.Position.Z + ArenaHalfSize) * scale);
            int pointSize = ship.IsPlayer ? 6 : 4;
            Color pointColor = ship.IsPlayer ? Color.White : ship.Color;
            spriteBatch.Draw(pixel,
                new Rectangle(pointX - pointSize / 2, pointY - pointSize / 2, pointSize, pointSize),
                pointColor);
        }

        foreach (Pickup pickup in pickups)
        {
            int pointX = mapX + (int)((pickup.Position.X + ArenaHalfSize) * scale);
            int pointY = mapY + (int)((pickup.Position.Z + ArenaHalfSize) * scale);
            spriteBatch.Draw(pixel, new Rectangle(pointX - 1, pointY - 1, 3, 3), Rgb(105, 226, 255));
        }
    }

    private void DrawPanel(Rectangle bounds, Color color)
    {
        spriteBatch.Draw(pixel, bounds, color);
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, 1), Rgba(77, 116, 139, 230));
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - 1, bounds.Width, 1), Rgba(29, 58, 76, 230));
    }

    private void DrawBar(Rectangle bounds, float amount, Color color)
    {
        spriteBatch.Draw(pixel, bounds, Rgb(31, 43, 55));
        int fillWidth = (int)(bounds.Width * MathHelper.Clamp(amount, 0, 1));
        if (fillWidth > 0)
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, fillWidth, bounds.Height), color);
    }

    private void DrawText(string text, Vector2 position, int scale, Color color)
    {
        int x = (int)position.X;
        int originX = x;
        foreach (char character in text.ToUpperInvariant())
        {
            if (character == '\n')
            {
                x = originX;
                position.Y += 9 * scale;
                continue;
            }

            string[] glyph = BitmapGlyph(character);
            for (int row = 0; row < glyph.Length; row++)
            for (int column = 0; column < glyph[row].Length; column++)
                if (glyph[row][column] == '1')
                    spriteBatch.Draw(pixel, new Rectangle(x + column * scale,
                        (int)position.Y + row * scale, scale, scale), color);
            x += 6 * scale;
        }
    }

    private static string[] BitmapGlyph(char character)
    {
        return character switch
        {
            'A' => new[] { "01110", "10001", "10001", "11111", "10001", "10001", "10001" },
            'B' => new[] { "11110", "10001", "10001", "11110", "10001", "10001", "11110" },
            'C' => new[] { "01111", "10000", "10000", "10000", "10000", "10000", "01111" },
            'D' => new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" },
            'E' => new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" },
            'F' => new[] { "11111", "10000", "10000", "11110", "10000", "10000", "10000" },
            'G' => new[] { "01111", "10000", "10000", "10111", "10001", "10001", "01111" },
            'H' => new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" },
            'I' => new[] { "11111", "00100", "00100", "00100", "00100", "00100", "11111" },
            'J' => new[] { "00111", "00010", "00010", "00010", "10010", "10010", "01100" },
            'K' => new[] { "10001", "10010", "10100", "11000", "10100", "10010", "10001" },
            'L' => new[] { "10000", "10000", "10000", "10000", "10000", "10000", "11111" },
            'M' => new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" },
            'N' => new[] { "10001", "11001", "10101", "10011", "10001", "10001", "10001" },
            'O' => new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" },
            'P' => new[] { "11110", "10001", "10001", "11110", "10000", "10000", "10000" },
            'Q' => new[] { "01110", "10001", "10001", "10001", "10101", "10010", "01101" },
            'R' => new[] { "11110", "10001", "10001", "11110", "10100", "10010", "10001" },
            'S' => new[] { "01111", "10000", "10000", "01110", "00001", "00001", "11110" },
            'T' => new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" },
            'U' => new[] { "10001", "10001", "10001", "10001", "10001", "10001", "01110" },
            'V' => new[] { "10001", "10001", "10001", "10001", "10001", "01010", "00100" },
            'W' => new[] { "10001", "10001", "10001", "10101", "10101", "10101", "01010" },
            'X' => new[] { "10001", "10001", "01010", "00100", "01010", "10001", "10001" },
            'Y' => new[] { "10001", "10001", "01010", "00100", "00100", "00100", "00100" },
            'Z' => new[] { "11111", "00001", "00010", "00100", "01000", "10000", "11111" },
            '0' => new[] { "01110", "10001", "10011", "10101", "11001", "10001", "01110" },
            '1' => new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },
            '2' => new[] { "01110", "10001", "00001", "00010", "00100", "01000", "11111" },
            '3' => new[] { "11110", "00001", "00001", "01110", "00001", "00001", "11110" },
            '4' => new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },
            '5' => new[] { "11111", "10000", "10000", "11110", "00001", "00001", "11110" },
            '6' => new[] { "01110", "10000", "10000", "11110", "10001", "10001", "01110" },
            '7' => new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },
            '8' => new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },
            '9' => new[] { "01110", "10001", "10001", "01111", "00001", "00001", "01110" },
            '%' => new[] { "11001", "11010", "00100", "01000", "10110", "00110", "00000" },
            '/' => new[] { "00001", "00010", "00010", "00100", "01000", "01000", "10000" },
            '.' => new[] { "00000", "00000", "00000", "00000", "00000", "00110", "00110" },
            ':' => new[] { "00000", "00110", "00110", "00000", "00110", "00110", "00000" },
            '-' => new[] { "00000", "00000", "00000", "11111", "00000", "00000", "00000" },
            '·' => new[] { "00000", "00000", "00100", "00000", "00100", "00000", "00000" },
            _ => new[] { "00000", "00000", "00000", "00000", "00000", "00000", "00000" }
        };
    }

    private static void AddLine(List<VertexPositionColor> vertices, Vector3 start, Vector3 end, Color color)
    {
        vertices.Add(new VertexPositionColor(start, color));
        vertices.Add(new VertexPositionColor(end, color));
    }

    private static void AddQuad(List<VertexPositionColor> vertices, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
    {
        AddTri(vertices, a, b, c, color);
        AddTri(vertices, a, c, d, color);
    }

    private static void AddTri(List<VertexPositionColor> vertices, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        vertices.Add(new VertexPositionColor(a, color));
        vertices.Add(new VertexPositionColor(b, color));
        vertices.Add(new VertexPositionColor(c, color));
    }

    private static Color Rgb(byte r, byte g, byte b) => new(r, g, b);
    private static Color Rgba(byte r, byte g, byte b, byte a) => new(r, g, b, a);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            playerModel?.Dispose();
            botModel?.Dispose();
            battlefield?.Dispose();
            aircraftTexture?.Dispose();
            effect.Dispose();
            spriteBatch.Dispose();
            pixel.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class Ship
    {
        public Ship(string name, Vector3 position, float heading, bool isPlayer, Color color)
        {
            Name = name;
            Position = position;
            Heading = heading;
            IsPlayer = isPlayer;
            Color = color;
        }

        public string Name { get; }
        public Vector3 Position { get; set; }
        public Vector3 Velocity { get; set; }
        public float Heading { get; set; }
        public bool IsPlayer { get; }
        public Color Color { get; }
        public int Index { get; set; }
        public int Hull { get; set; } = PlayerMaxHull;
        public int Experience { get; set; }
        public int MaxHull => IsPlayer ? PlayerMaxHull + (Level - 1) * 20 : 65;
        public float ExperienceProgress
        {
            get
            {
                int currentThreshold = ExperienceRequiredForLevel(Level);
                int nextThreshold = ExperienceRequiredForLevel(Level + 1);
                if (nextThreshold <= currentThreshold)
                    return 1f;
                return MathHelper.Clamp((Experience - currentThreshold)
                    / (float)(nextThreshold - currentThreshold), 0, 1);
            }
        }
        public int NextLevelExperience => ExperienceRequiredForLevel(Level + 1);
        public bool Alive { get; set; } = true;
        public float FireCooldown { get; set; }
        public float RespawnTime { get; set; }
        public float InvulnerableTime { get; set; }
        public float TargetHeading { get; set; }
        public float OrbitDirection { get; set; } = 1;
        public int Level
        {
            get
            {
                int level = 1;
                while (level < int.MaxValue)
                {
                    int currentThreshold = ExperienceRequiredForLevel(level);
                    int nextThreshold = ExperienceRequiredForLevel(level + 1);
                    if (nextThreshold <= currentThreshold || Experience < nextThreshold)
                        break;
                    level++;
                }
                return level;
            }
        }

        private static int ExperienceRequiredForLevel(int level)
        {
            long completedLevels = level - 1L;
            long requirement = 100L * completedLevels
                + 25L * completedLevels * (completedLevels - 1);
            return (int)Math.Min(int.MaxValue, requirement);
        }
    }

    private sealed class Shot
    {
        public Shot(
            Ship owner,
            Vector3 position,
            Vector3 direction,
            float speed,
            int damage,
            Color color,
            float width,
            float maxRange)
        {
            Owner = owner;
            Position = position;
            Direction = direction;
            Speed = speed;
            Damage = damage;
            Color = color;
            Width = width;
            MaxRange = maxRange;
        }

        public Ship Owner { get; }
        public Vector3 Position { get; set; }
        public Vector3 Direction { get; }
        public float Speed { get; }
        public int Damage { get; }
        public Color Color { get; }
        public float Width { get; }
        public float MaxRange { get; }
        public float TravelledDistance { get; set; }
        public float Lifetime { get; set; } = 4.5f;
    }

    private sealed class Pickup
    {
        public Pickup(Vector3 position, int value, int experience)
        {
            Position = position;
            Value = value;
            Experience = experience;
        }

        public Vector3 Position { get; }
        public int Value { get; }
        public int Experience { get; }
        public float Lifetime { get; set; } = 12f;
    }
}
