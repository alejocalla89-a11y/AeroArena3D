using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private const float WorldHalfSize = 3600f;
    private const float MinimumAltitude = 28f;
    private const float MaximumAltitude = 1800f;
    private const float CruiseSpeed = 95f;
    private const float MaximumSpeed = 155f;
    private const float SpeedDisplayMaximum = 320f;
    private const float TurboSpeed = 245f;
    private const float MouseBankSensitivity = 0.007f;
    private const float MaximumBankAngle = 1.15f;
    private const float MaximumPitch = 1.45f;
    private const float RollRate = 2.8f;
    private const float MountainStartRadius = 430f;
    private const float MountainEndRadius = 3200f;
    private const float TerrainHalfExtent = WorldHalfSize + 4000f;
    private const float TerrainTextureTileSize = 180f;
    private const int TerrainTextureSize = 256;
    private const int TerrainGridSegments = 384;
    private const int EscortDroneCount = 4;
    private const float TurboDuration = 3.4f;
    private const float TurboRechargeDuration = 4.2f;
    private const float MissileRechargeDuration = 30f;
    private const float MissileSpeed = 245f;
    private const float PlayerShotSpeed = 520f;
    private const float PlayerShotRange = 300f;
    private const float MissileLifetime = 22f;
    private const float FlareLifetime = 5f;
    private const float FlareRechargeDuration = 7f;
    private const float FlareAttractionRadius = 520f;
    private const float RoundDuration = 180f;
    private const int MountainStreamCount = 8;
    private static readonly int[] LevelThresholds = { 0, 100, 250, 450, 700, 1000, 1375, 1800, 2300, 2875 };
    private static readonly float[] FlightArchRadii = { 2200f, 2560f, 2920f };
    private static readonly AircraftDesign[] AircraftDesigns =
    {
        new("ARCTIC", "ArcticInterceptor.glb", "NEEDLE-DELTA INTERCEPTOR",
            new[] { -1.15f, 1.15f },
            new Color(218, 232, 244), new Color(56, 74, 92),
            new Color(46, 226, 255), new Color(138, 240, 255),
            new Color(72, 224, 255),
            Speed: 1.22f, Agility: 1.26f, ArmorRating: 85, Magazine: 14,
            Reload: 1.7f, Damage: 16,
            SpecialTrait: "DOBLE RIEL + TURBO RAPIDO",
            ShotColor: new Color(86, 238, 255),
            GunOffsets: new[] { -1.75f, 1.75f },
            ShotSpeedMultiplier: 1.32f,
            FireRateMultiplier: 1.18f,
            TurboRechargeMultiplier: 0.65f),
        new("RAPTOR", "VanguardRaptor.glb", "DEPREDADOR DE ALAS INVERTIDAS",
            new[] { 0f },
            new Color(78, 44, 54), new Color(30, 26, 34),
            new Color(255, 72, 42), new Color(255, 204, 96),
            new Color(255, 92, 44),
            Speed: 1.10f, Agility: 1.34f, ArmorRating: 98, Magazine: 16,
            Reload: 1.9f, Damage: 15,
            SpecialTrait: "FUEGO RAPIDO + MISILES VELOCES",
            ShotColor: new Color(255, 126, 58),
            GunOffsets: new[] { -2.45f, 2.45f },
            FireRateMultiplier: 1.35f,
            MissileCooldownMultiplier: 0.60f),
        new("PHANTOM", "SpecterPhantom.glb", "ALA FURTIVA DE SIGILO",
            new[] { -1.45f, 1.45f },
            new Color(56, 76, 68), new Color(24, 34, 34),
            new Color(112, 255, 92), new Color(94, 244, 198),
            new Color(118, 255, 112),
            Speed: 1.12f, Agility: 1.20f, ArmorRating: 94, Magazine: 12,
            Reload: 1.9f, Damage: 30,
            SpecialTrait: "DOBLE MISIL + BENGALAS RAPIDAS",
            ShotColor: new Color(118, 255, 134),
            MissileSalvo: 2,
            FlareCooldownMultiplier: 0.58f),
        new("TEMPEST", "TempestStriker.glb", "ATACANTE DE ARCO TRIPLE",
            new[] { -1.35f, 0f, 1.35f },
            new Color(142, 126, 184), new Color(42, 36, 76),
            new Color(224, 88, 255), new Color(138, 214, 255),
            new Color(206, 112, 255),
            Speed: 1.06f, Agility: 1.14f, ArmorRating: 108, Magazine: 14,
            Reload: 2.1f, Damage: 13,
            SpecialTrait: "TRIPLE CAÑON DE PLASMA",
            ShotColor: new Color(226, 118, 255),
            GunOffsets: new[] { -6.75f, 0f, 6.75f },
            ShotRangeMultiplier: 1.35f),
        new("BASTION", "BastionAssault.glb", "CAÑONERA PESADA DOBLE",
            new[] { -1.55f, 1.55f },
            new Color(196, 206, 218), new Color(62, 74, 90),
            new Color(64, 178, 255), new Color(118, 216, 250),
            new Color(92, 192, 255),
            Speed: 0.94f, Agility: 0.92f, ArmorRating: 152, Magazine: 16,
            Reload: 2.4f, Damage: 23,
            SpecialTrait: "CAÑONES PESADOS + TURBO LARGO",
            ShotColor: new Color(146, 224, 255),
            GunOffsets: new[] { -3.45f, 3.45f },
            TurboDurationMultiplier: 1.45f),
        new("CRUCERO", "Crucero.glb", "CORBETA ACORAZADA AEREA",
            new[] { -1.35f, 1.35f },
            new Color(158, 152, 138), new Color(50, 56, 66),
            new Color(255, 124, 46), new Color(255, 204, 122),
            new Color(255, 136, 56),
            Speed: 0.88f, Agility: 0.84f, ArmorRating: 185, Magazine: 18,
            Reload: 2.8f, Damage: 14,
            SpecialTrait: "CUADRUPLE CAÑON + DOBLE MISIL",
            ShotColor: new Color(255, 162, 72),
            GunOffsets: new[] { -3.2f, -1.1f, 1.1f, 3.2f },
            MissileSalvo: 2,
            ExhaustZ: -5.36f,
            ExhaustY: -0.12f,
            FlightCameraDistance: 40f,
            FlightCameraLookAhead: 29f,
            FlightCameraHeight: 11f)
    };

    private readonly GraphicsDeviceManager graphics;
    private readonly CityBattlefield battlefield = new();
    private readonly List<Aircraft> aircraft = new();
    private readonly List<FlightShot> shots = new();
    private readonly List<GuidedMissile> missiles = new();
    private readonly List<Flare> flares = new();
    private readonly List<CrashEffect> crashEffects = new();
    private readonly List<MissileImpactEffect> missileImpactEffects = new();
    private readonly List<BulletImpactEffect> bulletImpactEffects = new();
    private const int WingTrailCapacity = 28;
    private readonly Vector3[] leftWingTrail = new Vector3[WingTrailCapacity];
    private readonly Vector3[] rightWingTrail = new Vector3[WingTrailCapacity];
    private readonly float[] wingTrailIntensity = new float[WingTrailCapacity];
    private int wingTrailCount;
    private float wingTrailTimer;
    private float muzzleFlashRemaining;
    private float hitMarkerRemaining;
    private bool hitMarkerKill;
    private float damageFlashRemaining;
    private float turboFovBlend;
    private float cameraShakeRemaining;
    private float cameraShakeStrength;
    private const float PlayerDeathDuration = 3.4f;
    private float playerDeathAge;
    private Vector3 playerDeathOrigin;
    private Vector3 playerDeathVelocity;
    private float playerDeathYaw;
    private float playerDeathPitch;
    private float playerDeathRoll;
    private int playerDeathBurstStage;
    private float respawnRevealRemaining;
    private float hangarSwitchPulse;
    private float uiSpeedBar = 0.7f;
    private float uiAgilityBar = 0.7f;
    private float uiArmorBar = 0.6f;
    private float uiFirepowerBar = 0.6f;
    private VertexBuffer skyBuffer = null!;
    private int skyVertexCount;
    private VertexBuffer sunBuffer = null!;
    private int sunVertexCount;
    private VertexBuffer cloudBuffer = null!;
    private int cloudVertexCount;
    private VertexBuffer missileBodyBuffer = null!;
    private int missileBodyVertexCount;
    private VertexBuffer? droneBodyBuffer;
    private int droneBodyVertexCount;
    private int droneBufferDesign = -1;
    private VertexBuffer? bossDroneBuffer;
    private int bossDroneVertexCount;
    private int bossDroneMission = -1;
    private VertexPositionColor[] drawScratch = Array.Empty<VertexPositionColor>();
    private readonly List<VertexPositionColor> dynamicVertices = new(4096);
    private readonly List<VertexPositionColor> dynamicVerticesB = new(1024);
    private readonly List<VertexPositionColor> dynamicVerticesC = new(1024);
    private VertexPositionColor[] cloudShadowVertices = Array.Empty<VertexPositionColor>();
    private float cloudShadowLastRefresh = -1f;
    private readonly BoundingFrustum cameraFrustum = new(Matrix.Identity);
    private TerrainChunkRange[] terrainChunks = Array.Empty<TerrainChunkRange>();
    private TerrainChunkRange[] terrainDetailChunks = Array.Empty<TerrainChunkRange>();
    private readonly FlightArch[] flightArches;
    private readonly VertexPositionColor[] flightArchVertices;
    private readonly VertexPositionColor[] waterfallVertices;
    private readonly VertexPositionColor[] mountainWaterVertices = BuildMountainWaterGeometry();
    private VertexBuffer terrainBuffer = null!;
    private VertexBuffer? terrainDetailBuffer;
    private Task<(TerrainVertex[] Base, TerrainVertex[] Detail)>? terrainBuildTask;
    private bool terrainReady = true;
    private bool startupBuffersPendingCollection;
    private VertexBuffer flightArchBuffer = null!;
    private VertexBuffer waterfallBuffer = null!;
    private VertexBuffer mountainWaterBuffer = null!;
    private readonly Random random = new();
    private readonly EscortDrone[] escortDrones = new EscortDrone[EscortDroneCount];
    private readonly Aircraft player = new(true, Rgb(67, 207, 255));
    private readonly ShipMesh?[] playerModelCache = new ShipMesh?[AircraftDesigns.Length];
    private readonly ShipMesh?[] bossModels = new ShipMesh?[3];
    private ShipMesh playerModel = null!;
    private readonly ShipMesh enemyModel;
    private BasicEffect effect = null!;
    private Effect aircraftEffect = null!;
    private Effect terrainEffect = null!;
    private Effect postEffect = null!;
    private Effect bloomEffect = null!;
    private RenderTarget2D? sceneTarget;
    private RenderTarget2D? bloomTargetA;
    private RenderTarget2D? bloomTargetB;
    private bool bloomEnabled = true;
    private int graphicsQuality = 2;
    private bool postProcessingEnabled = true;
    private Texture2D terrainTexture = null!;
    private Texture2D terrainPatchTexture = null!;
    private Texture2D aircraftTexture = null!;
    private SpriteBatch spriteBatch = null!;
    private Texture2D pixel = null!;
    private Texture2D lobbyGlow = null!;
    private GameAudio audio = null!;
    private Matrix view;
    private Matrix projection;
    private Vector3 cameraPosition;
    private Vector3 aimDirection = -Vector3.UnitZ;
    private KeyboardState previousKeyboard;
    private MouseState previousMouse;
    private float elapsed;
    private float lastSnowDelta = 0.016f;
    private float fpsSmoothed = 60f;
    private readonly System.Diagnostics.Stopwatch frameClock =
        System.Diagnostics.Stopwatch.StartNew();
    private double lastFrameTime;
    private float fireCooldown;
    private float reloadRemaining;
    private float turboRemaining = TurboDuration;
    private bool turboActive;
    private float missileRecharge;
    private float flareRecharge;
    private float mouseBankTarget;
    private float mouseBankSensitivity = MouseBankSensitivity;
    private int mouseLookIgnoreFrames;
    private int mouseAnchorX;
    private int mouseAnchorY;
    private bool invertMouseY;
    private Aircraft? lockedTarget;
    private bool draggingAircraftPreview;
    private bool topDownCamera;
    private float aircraftPreviewYaw = MathHelper.Pi + 0.28f;
    private float aircraftPreviewPitch = -0.06f;
    private int ammunition = 12;
    private int experience;
    private int kills;
    private int score;
    private int bestScore;
    private float roundTimeRemaining = RoundDuration;
    private bool roundWasBest;
    private int levelNoticeFrames;
    private bool wasActive;
    private MenuScreen menuScreen = MenuScreen.Intro;
    private MenuScreen menuReturnScreen = MenuScreen.Main;
    private int menuSelection;
    private int settingsSelection;
    private int aircraftDesignSelection;
    private bool fullScreen;

    public FullFlightGame()
    {
        graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
            HardwareModeSwitch = false,
            // Some Linux drivers cannot create a multisampled window framebuffer.
            PreferMultiSampling = !OperatingSystem.IsLinux(),
            SynchronizeWithVerticalRetrace = true
        };
        Content.RootDirectory = "Content";
        IsFixedTimeStep = true;
        IsMouseVisible = false;
        Window.AllowUserResizing = true;
        Window.Title = "AERO ARENA 3D";

        enemyModel = ShipMesh.Create(Rgb(116, 74, 66), Rgb(46, 39, 43), Rgb(246, 93, 47), Rgb(255, 186, 98));
        flightArches = BuildFlightArches();
        flightArchVertices = BuildFlightArchGeometry(flightArches);
        waterfallVertices = BuildWaterfallGeometry(flightArches);
        CityBattlefield.CarrierSpawn initialSpawn = CityBattlefield.GetCarrierSpawn(0);
        player.Position = initialSpawn.Position;
        player.Yaw = initialSpawn.Yaw;
        aircraft.Add(player);
        for (int i = 0; i < escortDrones.Length; i++)
        {
            escortDrones[i] = new EscortDrone
            {
                Position = GetRandomEscortOffset(),
                Target = GetRandomEscortOffset(),
                TimeToRetarget = 0.8f + (float)random.NextDouble() * 1.8f,
                RotorAngle = (float)random.NextDouble() * MathHelper.TwoPi,
                RotorSpeed = (random.Next(2) == 0 ? -1f : 1f)
                    * (6f + (float)random.NextDouble() * 3f)
            };
        }
        ApplySavedSettings();
        InitializeMultiplayer();
        player.Hull = MaxHull;
        player.Airspeed = PlayerCruiseSpeed;
        ammunition = PlayerMagazineSize;
        CreateEnemies();
    }

    private AircraftDesign PlayerDesign => AircraftDesigns[aircraftDesignSelection];
    private float PlayerSpeedLimit => MaximumSpeed * PlayerDesign.Speed;
    private float PlayerTurboSpeed => TurboSpeed * PlayerDesign.Speed;
    private float PlayerCruiseSpeed => CruiseSpeed * PlayerDesign.Speed;
    private int PlayerMagazineSize => PlayerDesign.Magazine;
    private float PlayerReloadDuration => PlayerDesign.Reload;
    private int PlayerShotDamage => PlayerDesign.Damage + (PlayerLevel - 1) * 3;
    private int MaxHull => PlayerDesign.ArmorRating + (PlayerLevel - 1) * 15;
    private float PlayerTurboDuration => TurboDuration * PlayerDesign.TurboDurationMultiplier;
    private float PlayerTurboRechargeDuration => TurboRechargeDuration * PlayerDesign.TurboRechargeMultiplier;
    private float PlayerMissileCooldown => MissileRechargeDuration * PlayerDesign.MissileCooldownMultiplier;
    private float PlayerFlareCooldown => FlareRechargeDuration * PlayerDesign.FlareCooldownMultiplier;

    protected override void Initialize()
    {
        base.Initialize();
        ApplyDisplayMode();
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        CenterMouse();
        UpdateCamera();
    }

    protected override void LoadContent()
    {
        effect = new BasicEffect(GraphicsDevice)
        {
            VertexColorEnabled = true,
            LightingEnabled = false,
            TextureEnabled = false,
            FogEnabled = true,
            FogColor = new Vector3(0.52f, 0.69f, 0.76f),
            FogStart = 1350f,
            FogEnd = 7200f
        };
        aircraftEffect = Content.Load<Effect>("Effects/Aircraft");
        terrainEffect = Content.Load<Effect>("Effects/Terrain");
        postEffect = Content.Load<Effect>("Effects/Post");
        bloomEffect = Content.Load<Effect>("Effects/Bloom");
        terrainTexture = CreateTerrainDetailTexture();
        terrainPatchTexture = CreateTerrainPatchTexture();
        aircraftTexture = ShipMesh.CreateAircraftTexture(GraphicsDevice);
        battlefield.LoadContent(GraphicsDevice);
        SelectAircraftDesign(aircraftDesignSelection);
        LoadBossModels();
        VertexPositionColor[] sky = BuildSkyDome();
        skyVertexCount = sky.Length;
        skyBuffer = CreateVertexBuffer(sky);
        VertexPositionColor[] sun = BuildSunDome();
        sunVertexCount = sun.Length;
        sunBuffer = CreateVertexBuffer(sun);
        VertexPositionColor[] clouds = BuildCloudDome();
        cloudVertexCount = clouds.Length;
        cloudBuffer = CreateVertexBuffer(clouds);
        VertexPositionColor[] missileBody = BuildMissileBodyGeometry();
        missileBodyVertexCount = missileBody.Length;
        missileBodyBuffer = CreateVertexBuffer(missileBody);
        flightArchBuffer = CreateVertexBuffer(flightArchVertices);
        waterfallBuffer = CreateVertexBuffer(waterfallVertices);
        mountainWaterBuffer = CreateVertexBuffer(mountainWaterVertices);
        spriteBatch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
        lobbyGlow = CreateLobbyGlowTexture(128);
        introLogo = LoadIntroLogo();
        audio = new GameAudio();
        terrainReady = false;
        terrainBuildTask = Task.Run(BuildDistantTerrain);
    }

    protected override void Update(GameTime gameTime)
    {
        float delta = Math.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 0.05f);
        elapsed += delta;
        lastSnowDelta = delta;
        UpdateDynamicMusic(delta);
        UpdateMultiplayer(delta);
        if (!terrainReady)
        {
            UpdateTerrainLoad();
            base.Update(gameTime);
            return;
        }
        if (startupBuffersPendingCollection)
        {
            // Release the temporary vertex arrays after all three intro worlds are uploaded.
            startupBuffersPendingCollection = false;
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
        UpdateFlightAudio(delta);
        UpdateEscortDrones(delta);
        KeyboardState keyboard = Keyboard.GetState();
        MouseState mouse = Mouse.GetState();

        bool altEnter = (keyboard.IsKeyDown(Keys.LeftAlt) || keyboard.IsKeyDown(Keys.RightAlt))
            && keyboard.IsKeyDown(Keys.Enter) && previousKeyboard.IsKeyUp(Keys.Enter);
        bool f11 = keyboard.IsKeyDown(Keys.F11) && previousKeyboard.IsKeyUp(Keys.F11);
        if (f11 || altEnter)
        {
            ToggleFullScreen();
            previousKeyboard = keyboard;
            previousMouse = mouse;
            wasActive = IsActive;
            base.Update(gameTime);
            return;
        }

        if (menuScreen == MenuScreen.Intro)
        {
            UpdateIntro(keyboard, mouse, delta);
            previousKeyboard = keyboard;
            previousMouse = mouse;
            wasActive = IsActive;
            base.Update(gameTime);
            return;
        }

        if (lobbyRevealRemaining > 0f)
            lobbyRevealRemaining = Math.Max(0f, lobbyRevealRemaining - delta);

        if (menuScreen != MenuScreen.Playing)
        {
            UpdateMenuInput(keyboard, mouse);
            UpdateCamera();
            previousKeyboard = keyboard;
            previousMouse = mouse;
            wasActive = IsActive;
            base.Update(gameTime);
            return;
        }

        if (!IsActive)
        {
            PauseGame();
            previousKeyboard = keyboard;
            previousMouse = mouse;
            wasActive = IsActive;
            base.Update(gameTime);
            return;
        }

        if (keyboard.IsKeyDown(Keys.Escape) && previousKeyboard.IsKeyUp(Keys.Escape))
        {
            PauseGame();
            previousKeyboard = keyboard;
            previousMouse = mouse;
            base.Update(gameTime);
            return;
        }

        if (UpdateCampaignCinematic(keyboard, mouse, delta))
        {
            previousKeyboard = keyboard;
            previousMouse = mouse;
            wasActive = IsActive;
            base.Update(gameTime);
            return;
        }
        if (keyboard.IsKeyDown(Keys.E) && previousKeyboard.IsKeyUp(Keys.E))
            topDownCamera = !topDownCamera;
        if (keyboard.IsKeyDown(Keys.F2) && previousKeyboard.IsKeyUp(Keys.F2))
            postProcessingEnabled = !postProcessingEnabled;
        if (keyboard.IsKeyDown(Keys.Tab) && previousKeyboard.IsKeyUp(Keys.Tab))
            CycleTargetLock();
        if (keyboard.IsKeyDown(Keys.F) && previousKeyboard.IsKeyUp(Keys.F))
            DeployFlares();
        if (lockedTarget is not { Alive: true })
            lockedTarget = null;

        bool regainedFocus = IsActive && !wasActive;
        if (regainedFocus)
            ResetMouseLook(resetOrientation: false);
        UpdateFlightControlInput(keyboard, mouse);
        UpdateLook(mouse, !regainedFocus && !flightPointerMode);
        UpdateTurbo(keyboard, delta);
        UpdatePlayer(keyboard, delta);
        UpdateEnemies(delta);
        UpdateSpaceMeteorites(delta);
        ResolveAircraftCollisions();
        UpdateShots(delta);
        UpdateMissiles(delta);
        UpdateMissileImpactEffects(delta);
        UpdateBulletImpactEffects(delta);
        UpdateFlares(delta);
        UpdateCrashEffects(delta);
        UpdateWingContrails(delta);
        UpdateTimers(delta);
        UpdateWeapons(keyboard, mouse, delta);
        UpdateCamera();
        if (currentGameMode == GameMode.SoloArena)
        {
            roundTimeRemaining = Math.Max(0f, roundTimeRemaining - delta);
            if (roundTimeRemaining <= 0f)
                EndRound();
        }

        previousKeyboard = keyboard;
        previousMouse = mouse;
        wasActive = IsActive;
        base.Update(gameTime);
    }

    // Cada dimension tiene su propio tema de jefe.
    private GameAudio.MusicTrack CurrentBossMusicTrack => IsSpaceMap
        ? GameAudio.MusicTrack.BossSpace
        : (IsSnowMap ? GameAudio.MusicTrack.BossSnow : GameAudio.MusicTrack.Boss);

    private void UpdateDynamicMusic(float delta)
    {
        if (audio is null)
            return;

        GameAudio.MusicTrack desired;
        bool ducked = false;

        if (!terrainReady || menuScreen == MenuScreen.Intro)
        {
            desired = GameAudio.MusicTrack.Intro;
        }
        else if (menuScreen == MenuScreen.RoundOver)
        {
            desired = GameAudio.MusicTrack.WarpVictory;
        }
        else if (menuScreen == MenuScreen.Paused)
        {
            desired = currentGameMode == GameMode.Campaign && campaignPhase is CampaignPhase.BossCombat or CampaignPhase.BossIntroCinematic
                ? CurrentBossMusicTrack
                : (IsSpaceMap ? GameAudio.MusicTrack.SpaceCombat : (IsSnowMap ? GameAudio.MusicTrack.SnowCombat : GameAudio.MusicTrack.Combat));
            ducked = true;
        }
        else if (menuScreen != MenuScreen.Playing)
        {
            desired = GameAudio.MusicTrack.Lobby;
        }
        else if (currentGameMode == GameMode.Campaign)
        {
            GameAudio.MusicTrack dimCombatTrack = IsSpaceMap
                ? GameAudio.MusicTrack.SpaceCombat
                : (IsSnowMap ? GameAudio.MusicTrack.SnowCombat : GameAudio.MusicTrack.Combat);
            desired = campaignPhase switch
            {
                CampaignPhase.BossIntroCinematic or CampaignPhase.BossCombat => CurrentBossMusicTrack,
                CampaignPhase.BossDeathCinematic or CampaignPhase.MissionClearCinematic or CampaignPhase.CampaignVictory => GameAudio.MusicTrack.WarpVictory,
                CampaignPhase.BriefingCinematic when arrivedViaCarrierJump => GameAudio.MusicTrack.WarpVictory,
                _ => dimCombatTrack
            };
        }
        else
        {
            desired = GameAudio.MusicTrack.Combat;
        }

        audio.UpdateMusic(desired, delta, ducked);
    }

    protected override void Draw(GameTime gameTime)
    {
        Program.FirstFrameRendered = true;
        WriteQualityState();
        double frameTime = frameClock.Elapsed.TotalSeconds;
        double frameSeconds = frameTime - lastFrameTime;
        lastFrameTime = frameTime;
        if (frameSeconds > 0.0005)
            fpsSmoothed = MathHelper.Lerp(fpsSmoothed,
                (float)(1.0 / frameSeconds), 0.08f);

        if (!terrainReady)
        {
            DrawLoadingScreen();
            base.Draw(gameTime);
            return;
        }

        if (menuScreen == MenuScreen.Intro)
        {
            DrawWorldScene();
            DrawIntroOverlay();
            base.Draw(gameTime);
            return;
        }

        if (menuScreen != MenuScreen.Playing)
        {
            DrawLobbyScene();
            DrawLobby();
            base.Draw(gameTime);
            return;
        }

        DrawWorldScene();
        DrawHud();
        base.Draw(gameTime);
    }

    private void DrawWorldScene()
    {
        bool usePostProcessing = postProcessingEnabled;
        if (usePostProcessing)
        {
            EnsureSceneTarget();
            GraphicsDevice.SetRenderTarget(sceneTarget);
        }

        Color baseSky = IsSnowMap ? Rgb(186, 206, 224) : Rgb(112, 160, 181);
        Color skyClear = IsSpaceMap
            ? Rgb(4, 6, 14)
            : Color.Lerp(baseSky, Rgb(22, 18, 28), bossWorldDarken * 0.78f);
        GraphicsDevice.Clear(skyClear);
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;

        if (IsSpaceMap)
        {
            DrawSpaceEnvironment();
        }
        else if (IsSnowMap)
        {
            DrawSnowWorld();
        }
        else
        {
            Vector3 prevFog = effect.FogColor;
            Vector3 envDiffuse = IsSnowMap ? new Vector3(0.94f, 0.98f, 1.06f) : Vector3.One;
            Vector3 envFog = IsSnowMap ? new Vector3(0.79f, 0.86f, 0.94f) : prevFog;
            if (bossWorldDarken > 0.01f)
            {
                Vector3 stormTint = new(
                    bossWorldTint.R / 255f,
                    bossWorldTint.G / 255f,
                    bossWorldTint.B / 255f);
                envDiffuse = Vector3.Lerp(envDiffuse,
                    stormTint * 1.65f + new Vector3(0.14f, 0.14f, 0.18f), bossWorldDarken * 0.80f);
                envFog = Vector3.Lerp(envFog, stormTint * 1.25f, bossWorldDarken * 0.82f);
            }
            effect.DiffuseColor = envDiffuse;
            effect.FogColor = envFog;
            DrawSky();
            DrawSun();
            DrawClouds();
            DrawGround();
            battlefield.Draw(GraphicsDevice, effect, view, projection);
            effect.DiffuseColor = Vector3.One;
            DrawSkyCarrierAnimations();
            effect.FogColor = prevFog;
        }
        DrawAircraft();
        DrawRemotePlayers();
        DrawBossVisualEffects();
        DrawCarrierDimensionJumpVfx();
        UpdateAndDrawFallingSnow(lastSnowDelta);
        DrawFlightEscortDrones();
        DrawAircraftNavigationLights();
        DrawWingContrails();
        DrawCrashEffects();
        DrawMissileImpactEffects();
        DrawBulletImpactEffects();
        DrawTurboEffects();
        DrawMuzzleFlash();
        DrawShots();
        DrawMissiles();
        DrawFlares();

        if (usePostProcessing)
        {
            DrawScenePostProcess();
            GraphicsDevice.BlendState = BlendState.Opaque;
        }
    }

    private void LoadBossModels()
    {
        (string File, Color Armor, Color Dark, Color Accent, Color Core)[] specs =
        {
            ("BossValkyrie.glb", Rgb(168, 72, 58), Rgb(44, 34, 42), Rgb(255, 198, 74), Rgb(136, 242, 255)),
            ("BossGoliath.glb", Rgb(134, 142, 152), Rgb(48, 54, 64), Rgb(255, 68, 62), Rgb(255, 196, 86)),
            ("BossHyperion.glb", Rgb(118, 108, 148), Rgb(28, 24, 42), Rgb(232, 74, 255), Rgb(112, 246, 255))
        };
        for (int i = 0; i < specs.Length; i++)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", specs[i].File);
            if (File.Exists(path))
                bossModels[i] = ShipMesh.LoadGlb(path, specs[i].Armor, specs[i].Dark, specs[i].Accent, specs[i].Core);
        }
    }

    private void UpdateTerrainLoad()
    {
        if (terrainBuildTask is null || !terrainBuildTask.IsCompleted)
            return;

        (TerrainVertex[] baseVertices, TerrainVertex[] detailVertices) =
            terrainBuildTask.GetAwaiter().GetResult();
        terrainBuffer = CreateTerrainVertexBuffer(baseVertices, out terrainChunks);
        terrainDetailBuffer = CreateTerrainVertexBuffer(detailVertices, out terrainDetailChunks);
        terrainBuildTask = null;
        terrainReady = true;
        StartIntroSequence();
        startupBuffersPendingCollection = true;
    }

    private void DrawLoadingScreen()
    {
        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        int centerX = width / 2;
        int centerY = height / 2;
        GraphicsDevice.Clear(Rgb(3, 6, 12));

        // Sleek cinema splash: pure dark backdrop with smooth fade-in of the emblem & title straight into the Intro!
        float fadeIn = SmoothStep01(elapsed / 0.85f);
        float titleAppear = SmoothStep01((elapsed - 0.25f) / 0.75f);

        spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);
        if (lobbyGlow is not null && fadeIn > 0.01f)
        {
            int glowSize = (int)(Math.Min(width, height) * 0.62f);
            spriteBatch.Draw(lobbyGlow,
                new Rectangle(centerX - glowSize / 2, centerY - glowSize / 2 - 22, glowSize, glowSize),
                Color.FromNonPremultiplied(56, 178, 224, (int)(44 * fadeIn)));
        }

        if (introLogo is not null && fadeIn > 0.01f)
        {
            float scale = MathHelper.Lerp(0.92f, 1.00f, fadeIn) + 0.012f * MathF.Sin(elapsed * 2.4f);
            int logoSize = (int)(Math.Clamp((int)(height * 0.30f), 145, 250) * scale);
            spriteBatch.Draw(introLogo,
                new Rectangle(centerX - logoSize / 2, centerY - logoSize / 2 - 42, logoSize, logoSize),
                Color.White * fadeIn);
        }
        spriteBatch.End();

        if (titleAppear > 0.01f)
        {
            spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.PointClamp);
            const string title = "AERO ARENA 3D";
            int titleScale = height >= 700 ? 4 : 3;
            int titleW = title.Length * 6 * titleScale;
            int titleY = centerY + Math.Clamp((int)(height * 0.13f), 64, 112);
            DrawMenuText(title, centerX - titleW / 2, titleY,
                FadeColor(232, 246, 255, titleAppear), titleScale);

            int lineW = (int)(Math.Min(360, titleW + 24) * titleAppear);
            if (lineW > 2)
            {
                spriteBatch.Draw(pixel,
                    new Rectangle(centerX - lineW / 2, titleY + titleScale * 8 + 10, lineW, 2),
                    FadeColor(86, 218, 248, 0.72f * titleAppear));
            }
            spriteBatch.End();
        }
    }

    private void DrawGround()
    {
        DrawTerrain();
        DrawCloudShadows();
        DrawAircraftShadows();
        DrawStaticTriangles(flightArchBuffer, flightArchVertices.Length);
        DrawTranslucentTriangles(waterfallBuffer, waterfallVertices.Length);
        DrawTranslucentTriangles(mountainWaterBuffer, mountainWaterVertices.Length);
        DrawWaterfallFlow();
        DrawMountainStreamFlow();
    }
}


