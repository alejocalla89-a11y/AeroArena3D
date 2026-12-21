using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private void UpdateMenuInput(KeyboardState keyboard, MouseState mouse)
    {
        bool upPressed = keyboard.IsKeyDown(Keys.Up) && previousKeyboard.IsKeyUp(Keys.Up);
        bool downPressed = keyboard.IsKeyDown(Keys.Down) && previousKeyboard.IsKeyUp(Keys.Down);
        bool leftPressed = keyboard.IsKeyDown(Keys.Left) && previousKeyboard.IsKeyUp(Keys.Left);
        bool rightPressed = keyboard.IsKeyDown(Keys.Right) && previousKeyboard.IsKeyUp(Keys.Right);
        bool selectPressed = keyboard.IsKeyDown(Keys.Enter) && previousKeyboard.IsKeyUp(Keys.Enter);
        bool backPressed = keyboard.IsKeyDown(Keys.Escape) && previousKeyboard.IsKeyUp(Keys.Escape);
        bool clickPressed = mouse.LeftButton == ButtonState.Pressed
            && previousMouse.LeftButton == ButtonState.Released;

        UpdateAircraftPreviewInput(mouse, clickPressed);

        if (menuScreen == MenuScreen.RoundOver)
        {
            UpdateRoundOverInput(mouse, upPressed, downPressed,
                selectPressed, backPressed, clickPressed);
            return;
        }

        if (clickPressed && HandleLobbyTabClick(mouse))
            return;

        if (menuScreen == MenuScreen.Main && clickPressed)
        {
            if (GetLobbyStartButton().Contains(mouse.X, mouse.Y))
            {
                StartGame();
                return;
            }
            if (GetLobbyDesignButton().Contains(mouse.X, mouse.Y))
            {
                OpenAircraftSelection(MenuScreen.Main);
                return;
            }
            if (GetLobbyModeButton().Contains(mouse.X, mouse.Y))
            {
                currentGameMode = currentGameMode == GameMode.Campaign
                    ? GameMode.SoloArena
                    : GameMode.Campaign;
                audio?.PlayUi();
                return;
            }
        }

        if (menuScreen == MenuScreen.AircraftSelection && clickPressed)
        {
            if (GetAircraftPreviousButton().Contains(mouse.X, mouse.Y))
            {
                SelectAircraftDesign((aircraftDesignSelection + AircraftDesigns.Length - 1)
                    % AircraftDesigns.Length);
                return;
            }
            if (GetAircraftNextButton().Contains(mouse.X, mouse.Y))
            {
                SelectAircraftDesign((aircraftDesignSelection + 1) % AircraftDesigns.Length);
                return;
            }
        }

        if (menuScreen == MenuScreen.Main || menuScreen == MenuScreen.Paused)
        {
            int optionCount = menuScreen == MenuScreen.Paused ? 5 : 4;
            if (upPressed)
                menuSelection = (menuSelection + optionCount - 1) % optionCount;
            if (downPressed)
                menuSelection = (menuSelection + 1) % optionCount;

            if (backPressed && menuScreen == MenuScreen.Main)
            {
                Exit();
                return;
            }
            if (backPressed && menuScreen == MenuScreen.Paused)
            {
                ResumeGame();
                return;
            }
            if (!selectPressed)
                return;

            if (menuScreen == MenuScreen.Main)
            {
                switch (menuSelection)
                {
                    case 0:
                        StartGame();
                        break;
                    case 1:
                        OpenAircraftSelection(MenuScreen.Main);
                        break;
                    case 2:
                        OpenSettings(MenuScreen.Main);
                        break;
                    case 3:
                        Exit();
                        break;
                }
                return;
            }

            switch (menuSelection)
            {
                case 0:
                    ResumeGame();
                    break;
                case 1:
                    StartGame();
                    break;
                case 2:
                    OpenAircraftSelection(MenuScreen.Paused);
                    break;
                case 3:
                    OpenSettings(MenuScreen.Paused);
                    break;
                case 4:
                    DisconnectOnline();
                    menuScreen = MenuScreen.Main;
                    menuSelection = 0;
                    IsMouseVisible = true;
                    break;
            }
            return;
        }

        if (menuScreen == MenuScreen.OnlineLobby)
        {
            UpdateOnlineLobbyInput(keyboard, mouse, clickPressed);
            return;
        }

        if (menuScreen == MenuScreen.Settings)
        {
            const int optionCount = 5;
            if (upPressed)
                settingsSelection = (settingsSelection + optionCount - 1) % optionCount;
            if (downPressed)
                settingsSelection = (settingsSelection + 1) % optionCount;
            if (backPressed || (selectPressed && settingsSelection == 4))
            {
                ReturnFromSubmenu();
                return;
            }

            if (settingsSelection == 0)
            {
                if (leftPressed)
                {
                    mouseBankSensitivity = Math.Max(0.003f, mouseBankSensitivity - 0.001f);
                    SaveSettings();
                }
                if (rightPressed)
                {
                    mouseBankSensitivity = Math.Min(0.015f, mouseBankSensitivity + 0.001f);
                    SaveSettings();
                }
            }
            else if (settingsSelection == 1 && (leftPressed || rightPressed || selectPressed))
            {
                invertMouseY = !invertMouseY;
                SaveSettings();
            }
            else if (settingsSelection == 2 && (leftPressed || rightPressed || selectPressed))
                ToggleFullScreen();
            else if (settingsSelection == 3 && (leftPressed || rightPressed || selectPressed))
            {
                int direction = leftPressed ? -1 : 1;
                graphicsQuality = (graphicsQuality + 3 + direction) % 3;
                ApplyQualityPreset();
                SaveSettings();
            }
            return;
        }

        if (menuScreen == MenuScreen.AircraftSelection)
        {
            if (leftPressed)
                SelectAircraftDesign((aircraftDesignSelection + AircraftDesigns.Length - 1)
                    % AircraftDesigns.Length);
            if (rightPressed)
                SelectAircraftDesign((aircraftDesignSelection + 1) % AircraftDesigns.Length);
            if (backPressed || selectPressed)
                ReturnFromSubmenu();
        }
    }

    private void UpdateAircraftPreviewInput(MouseState mouse, bool clickPressed)
    {
        if (menuScreen != MenuScreen.Main)
        {
            draggingAircraftPreview = false;
            return;
        }

        if (mouse.LeftButton == ButtonState.Released)
        {
            draggingAircraftPreview = false;
            return;
        }

        Rectangle previewBounds = new(
            (int)(GraphicsDevice.Viewport.Width * 0.22f),
            72,
            (int)(GraphicsDevice.Viewport.Width * 0.56f),
            Math.Max(0, GraphicsDevice.Viewport.Height - 120));

        if (clickPressed)
        {
            draggingAircraftPreview = previewBounds.Contains(mouse.X, mouse.Y);
            return;
        }

        if (hangarSwitchPulse > 0f)
            hangarSwitchPulse = Math.Max(0f, hangarSwitchPulse - 0.032f);
        AircraftDesign curD = PlayerDesign;
        float tSpd = MathHelper.Clamp(curD.Speed / 1.25f, 0.1f, 1f);
        float tAgi = MathHelper.Clamp(curD.Agility / 1.38f, 0.1f, 1f);
        float tArm = MathHelper.Clamp(curD.ArmorRating / 190f, 0.1f, 1f);
        int barrels = curD.GunOffsets is { Length: > 0 } ? curD.GunOffsets.Length : 1;
        float tFire = MathHelper.Clamp((curD.Damage * barrels * curD.FireRateMultiplier) / 62f, 0.15f, 1f);
        uiSpeedBar = MathHelper.Lerp(uiSpeedBar, tSpd, 0.14f);
        uiAgilityBar = MathHelper.Lerp(uiAgilityBar, tAgi, 0.14f);
        uiArmorBar = MathHelper.Lerp(uiArmorBar, tArm, 0.14f);
        uiFirepowerBar = MathHelper.Lerp(uiFirepowerBar, tFire, 0.14f);

        if (!draggingAircraftPreview)
        {
            // Smooth cinematic turntable showcase auto-rotation
            aircraftPreviewYaw = MathHelper.WrapAngle(aircraftPreviewYaw + 0.0042f);
            return;
        }

        int deltaX = mouse.X - previousMouse.X;
        int deltaY = mouse.Y - previousMouse.Y;
        aircraftPreviewYaw -= deltaX * 0.012f;
        aircraftPreviewPitch = MathHelper.Clamp(
            aircraftPreviewPitch + deltaY * 0.01f, -1.45f, 1.45f);
    }

    private void StartGame()
    {
        Restart();
        PrepareQualityBoundaryScenario();
        menuScreen = MenuScreen.Playing;
        flightPointerMode = false;
        IsMouseVisible = false;
        ResetMouseLook(resetOrientation: true);
        audio?.PlayUi();
    }

    private void EndRound()
    {
        roundTimeRemaining = 0f;
        roundWasBest = score > bestScore;
        if (roundWasBest)
            bestScore = score;
        SaveSettings();
        menuScreen = MenuScreen.RoundOver;
        menuSelection = 0;
        IsMouseVisible = true;
        audio?.PlayUi();
    }

    private void UpdateRoundOverInput(MouseState mouse, bool upPressed, bool downPressed,
        bool selectPressed, bool backPressed, bool clickPressed)
    {
        Rectangle flyAgain = GetRoundOverFlyAgainButton();
        Rectangle mainMenu = GetRoundOverMainMenuButton();
        if (flyAgain.Contains(mouse.X, mouse.Y))
            menuSelection = 0;
        else if (mainMenu.Contains(mouse.X, mouse.Y))
            menuSelection = 1;

        if (upPressed || downPressed)
            menuSelection = 1 - menuSelection;

        if ((clickPressed && flyAgain.Contains(mouse.X, mouse.Y))
            || (selectPressed && menuSelection == 0))
        {
            StartGame();
            return;
        }
        if ((clickPressed && mainMenu.Contains(mouse.X, mouse.Y))
            || backPressed || (selectPressed && menuSelection == 1))
            ReturnToMainMenu();
    }

    private void ReturnToMainMenu()
    {
        menuScreen = MenuScreen.Main;
        menuSelection = 0;
        IsMouseVisible = true;
        audio?.PlayUi();
    }

    private void PauseGame()
    {
        menuScreen = MenuScreen.Paused;
        menuSelection = 0;
        IsMouseVisible = true;
        UpdateCamera();
    }

    private void ResumeGame()
    {
        menuScreen = MenuScreen.Playing;
        flightPointerMode = false;
        IsMouseVisible = false;
        ResetMouseLook(resetOrientation: false);
        audio?.PlayUi();
    }

    private void OpenSettings(MenuScreen returnScreen)
    {
        menuReturnScreen = returnScreen;
        settingsSelection = 0;
        menuScreen = MenuScreen.Settings;
        IsMouseVisible = true;
        audio?.PlayUi();
    }

    private void OpenAircraftSelection(MenuScreen returnScreen)
    {
        menuReturnScreen = returnScreen;
        menuScreen = MenuScreen.AircraftSelection;
        IsMouseVisible = true;
        audio?.PlayUi();
    }

    private void ReturnFromSubmenu()
    {
        menuScreen = menuReturnScreen;
        IsMouseVisible = menuScreen != MenuScreen.Playing;
    }

    private void ApplyDisplayMode()
    {
        DisplayMode mode = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
        graphics.HardwareModeSwitch = false;
        if (fullScreen)
        {
            Window.IsBorderless = true;
            graphics.PreferredBackBufferWidth = mode.Width;
            graphics.PreferredBackBufferHeight = mode.Height;
            graphics.IsFullScreen = true;
        }
        else
        {
            Window.IsBorderless = false;
            graphics.IsFullScreen = false;
            graphics.PreferredBackBufferWidth = Math.Min(1280, Math.Max(800, mode.Width - 80));
            graphics.PreferredBackBufferHeight = Math.Min(720, Math.Max(600, mode.Height - 100));
        }

        graphics.ApplyChanges();
        if (fullScreen)
            Window.Position = Point.Zero;
        else
        {
            Window.Position = new Point(
                Math.Max(0, (mode.Width - graphics.PreferredBackBufferWidth) / 2),
                Math.Max(0, (mode.Height - graphics.PreferredBackBufferHeight) / 2));
        }
    }

    private void ToggleFullScreen()
    {
        fullScreen = !fullScreen;
        ApplyDisplayMode();
        if (menuScreen == MenuScreen.Playing)
            ResetMouseLook(resetOrientation: false);
        else
            CenterMouse();
        SaveSettings();
        audio?.PlayUi();
    }

    private void SelectAircraftDesign(int selection)
    {
        aircraftDesignSelection = selection;
        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        ShipMesh? cached = playerModelCache[aircraftDesignSelection];
        if (cached is null)
        {
            string modelPath = Path.Combine(
                AppContext.BaseDirectory, "Assets", design.ModelFile);
            cached = ShipMesh.LoadGlb(
                modelPath, design.Armor, design.DarkArmor, design.Accent, design.Canopy);
            playerModelCache[aircraftDesignSelection] = cached;
        }
        playerModel = cached;
        hangarSwitchPulse = 1f;
        if (menuReturnScreen == MenuScreen.Paused)
        {
            player.Hull = Math.Min(player.Hull, MaxHull);
            ammunition = Math.Min(ammunition, PlayerMagazineSize);
        }
        else
        {
            player.Hull = MaxHull;
            ammunition = PlayerMagazineSize;
        }
        SaveSettings();
        audio?.PlayUi();
    }

    private Rectangle GetAircraftPreviousButton()
    {
        int w = GraphicsDevice.Viewport.Width;
        int h = GraphicsDevice.Viewport.Height;
        return new Rectangle(Math.Max(28, w / 2 - 420), h / 2 - 28, 124, 52);
    }

    private Rectangle GetAircraftNextButton()
    {
        int w = GraphicsDevice.Viewport.Width;
        int h = GraphicsDevice.Viewport.Height;
        return new Rectangle(Math.Min(w - 152, w / 2 + 296), h / 2 - 28, 124, 52);
    }

    private Texture2D CreateLobbyGlowTexture(int size)
    {
        var texture = new Texture2D(GraphicsDevice, size, size);
        var data = new Color[size * size];
        float half = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x - half) / half;
            float dy = (y - half) / half;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            float amount = MathHelper.Clamp(1f - distance, 0f, 1f);
            amount = amount * amount * (3f - 2f * amount);
            amount *= amount;
            // SpriteBatch blends premultiplied alpha, so the colour channels must
            // already carry the falloff or the quad washes out into a flat panel.
            byte value = (byte)(amount * 255f);
            data[y * size + x] = new Color(value, value, value, value);
        }
        texture.SetData(data);
        return texture;
    }

    private void DrawLobbyVignette(int width, int height)
    {
        const int bands = 12;
        int depth = Math.Max(56, height / 6);
        int thickness = Math.Max(1, depth / bands);
        for (int band = 0; band < bands; band++)
        {
            float amount = 1f - band / (float)bands;
            byte alpha = (byte)(54 * amount * amount);
            int offset = band * thickness;
            spriteBatch.Draw(pixel, new Rectangle(0, offset, width, thickness),
                Rgba(2, 7, 13, alpha));
            spriteBatch.Draw(pixel, new Rectangle(0, height - offset - thickness,
                width, thickness), Rgba(2, 7, 13, alpha));
            spriteBatch.Draw(pixel, new Rectangle(offset, 0, thickness, height),
                Rgba(2, 7, 13, alpha));
            spriteBatch.Draw(pixel, new Rectangle(width - offset - thickness, 0,
                thickness, height), Rgba(2, 7, 13, alpha));
        }
    }

    private void DrawLobbyScene()
    {
        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        int horizon = (int)(height * 0.60f);
        AircraftDesign design = PlayerDesign;
        Color accent = design.Accent;
        Color accentBright = Color.Lerp(accent, Color.White, 0.45f);

        GraphicsDevice.Clear(Rgb(5, 11, 20));
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;

        // 1. Rich atmospheric sci-fi hangar backdrop with dynamic aircraft accent lighting
        spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);
        Color topWall = Color.Lerp(Rgb(7, 16, 28), accent, 0.05f);
        Color botWall = Color.Lerp(Rgb(18, 38, 54), accent, 0.14f);
        for (int row = 0; row < horizon; row += 4)
        {
            float amount = row / (float)Math.Max(1, horizon);
            spriteBatch.Draw(pixel, new Rectangle(0, row, width, 4),
                Color.Lerp(topWall, botWall, amount * amount * 0.65f + amount * 0.35f));
        }
        // Reflective polished hangar deck gradient
        for (int row = horizon; row < height; row += 4)
        {
            float amount = (row - horizon) / (float)Math.Max(1, height - horizon);
            spriteBatch.Draw(pixel, new Rectangle(0, row, width, 4),
                Color.Lerp(Rgb(16, 28, 38), Rgb(7, 13, 21), amount));
        }

        // Architectural steel hangar ribs & recessed window light slits
        int beamSpacing = Math.Max(120, width / 9);
        for (int beamX = -beamSpacing / 2; beamX <= width + beamSpacing; beamX += beamSpacing)
        {
            spriteBatch.Draw(pixel, new Rectangle(beamX, 0, 10, horizon), FadeColor(4, 10, 18, 0.72f));
            spriteBatch.Draw(pixel, new Rectangle(beamX + 10, 0, 2, horizon), FadeColor(accent.R, accent.G, accent.B, 0.24f));
            spriteBatch.Draw(pixel, new Rectangle(beamX - 2, 0, 2, horizon), FadeColor(92, 148, 174, 0.18f));
        }

        // Horizon light strip & catwalk trusses
        spriteBatch.Draw(pixel, new Rectangle(0, horizon - 3, width, 4), FadeColor(accent.R, accent.G, accent.B, 0.35f));
        spriteBatch.Draw(pixel, new Rectangle(0, horizon - 1, width, 2), FadeColor(accentBright.R, accentBright.G, accentBright.B, 0.55f));
        for (int rail = 0; rail < 3; rail++)
        {
            int y = horizon - 78 + rail * 26;
            spriteBatch.Draw(pixel, new Rectangle(0, y, width, 1), FadeColor(90, 144, 168, 0.32f));
        }

        // Volumetric drifting overhead hangar floodlights (soft radial cones)
        float beamSway = MathF.Sin(elapsed * 0.45f) * 28f;
        for (int s = -1; s <= 1; s += 2)
        {
            int bx = width / 2 + (int)(s * width * 0.20f + beamSway * s);
            spriteBatch.Draw(lobbyGlow, new Rectangle(bx - 190, -40, 380, (int)(height * 0.78f)),
                FadeColor(accent.R, accent.G, accent.B, 0.14f));
        }

        // Central dynamic accent halo behind the aircraft (pulses softly + flashes on aircraft switch!)
        int platformX = width / 2;
        int platformY = (int)(height * 0.75f);
        float haloPulse = 0.88f + 0.12f * MathF.Sin(elapsed * 2.1f) + hangarSwitchPulse * 0.45f;
        spriteBatch.Draw(lobbyGlow,
            new Rectangle(platformX - (int)(width * 0.36f), (int)(height * 0.10f),
                (int)(width * 0.72f), (int)(height * 0.86f)),
            FadeColor(accent.R, accent.G, accent.B, 0.24f * haloPulse));
        spriteBatch.Draw(lobbyGlow,
            new Rectangle(platformX - (int)(width * 0.20f), (int)(height * 0.24f),
                (int)(width * 0.40f), (int)(height * 0.52f)),
            FadeColor(accentBright.R, accentBright.G, accentBright.B, 0.22f * haloPulse));
        spriteBatch.Draw(lobbyGlow,
            new Rectangle(platformX - (int)(width * 0.28f), platformY - 48,
                (int)(width * 0.56f), 110),
            FadeColor(accent.R, accent.G, accent.B, 0.26f * haloPulse));

        // Perspective hangar floor grid + animated holographic scanline wave
        int floorY = horizon + 12;
        float scanWave = (elapsed * 0.38f) % 1f;
        for (int row = 0; row < 8; row++)
        {
            float progress = (row + 1) / 8f;
            int y = floorY + (int)(progress * progress * (height - floorY));
            float scanBoost = MathF.Max(0f, 1f - MathF.Abs(progress - scanWave) * 5.5f);
            spriteBatch.Draw(pixel, new Rectangle(0, y, width, scanBoost > 0.3f ? 2 : 1),
                FadeColor(accentBright.R, accentBright.G, accentBright.B, 0.20f + scanBoost * 0.45f));
        }
        for (int lane = -6; lane <= 6; lane++)
        {
            Vector2 start = new(width / 2f + lane * 14, horizon + 6);
            Vector2 end = new(width / 2f + lane * width * 0.15f, height);
            DrawRadarLine(start, end, FadeColor(102, 162, 186, 0.26f));
        }

        // Animated 2D holographic tactical radar sweep behind the jet
        float radarR = Math.Min(width * 0.23f, 236f);
        DrawRadarRing(platformX, platformY, radarR, 72, FadeColor(accent.R, accent.G, accent.B, 0.36f));
        DrawRadarRing(platformX, platformY, radarR * 0.78f, 72, FadeColor(accentBright.R, accentBright.G, accentBright.B, 0.28f));
        float sweepAng = elapsed * 0.85f;
        Vector2 sweepEnd = new(platformX + MathF.Cos(sweepAng) * radarR, platformY + MathF.Sin(sweepAng) * radarR * 0.36f);
        DrawRadarLine(new Vector2(platformX, platformY), sweepEnd, FadeColor(accentBright.R, accentBright.G, accentBright.B, 0.55f));

        // 42 Floating luminous atmospheric dust motes drifting upward in the hangar light
        for (int p = 0; p < 42; p++)
        {
            float seed = p * 19.37f;
            float pxNorm = ((seed * 0.173f) % 1f + MathF.Sin(elapsed * 0.35f + seed) * 0.025f + 1f) % 1f;
            float pyNorm = 1f - ((elapsed * (0.04f + (p % 5) * 0.014f) + seed * 0.29f) % 1f);
            float alpha = MathF.Sin(pyNorm * MathF.PI) * (0.35f + 0.35f * MathF.Sin(elapsed * 3.1f + seed));
            int sz = (p % 4 == 0) ? 3 : 2;
            Color moteCol = (p % 3 == 0)
                ? FadeColor(accentBright.R, accentBright.G, accentBright.B, alpha)
                : FadeColor(196, 232, 248, alpha * 0.75f);
            spriteBatch.Draw(pixel, new Rectangle((int)(pxNorm * width), (int)(pyNorm * height), sz, sz), moteCol);
        }

        spriteBatch.End();

        // 2. Live 3D Hangar Showcase: Holographic 3D Turntable + Hovering Jet + Idle Thrusters + Escort Drones
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        GraphicsDevice.Clear(ClearOptions.DepthBuffer, Color.Black, 1f, 0);
        Matrix previousView = view;
        Matrix previousProjection = projection;
        Vector3 previousCameraPosition = cameraPosition;

        // Subtle breathing cinematic camera drift in the hangar
        float camDriftX = MathF.Sin(elapsed * 0.42f) * 1.45f;
        float camDriftY = MathF.Cos(elapsed * 0.55f) * 0.45f;
        float zoomDist = menuScreen == MenuScreen.AircraftSelection ? -26.5f : -30.5f;
        cameraPosition = new Vector3(camDriftX, 5.1f + camDriftY, zoomDist);
        view = Matrix.CreateLookAt(cameraPosition, new Vector3(0f, 0.15f, 0f), Vector3.Up);
        projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(38f), GraphicsDevice.Viewport.AspectRatio, 0.1f, 160f);

        // Draw 3D rotating holographic turntable rings beneath the hovering jet
        DrawLobbyTurntable3D(accent, accentBright);

        float hover = MathF.Sin(elapsed * 1.65f);
        float flightSway = MathF.Sin(elapsed * 0.85f + 0.7f);
        float switchPop = 1f + hangarSwitchPulse * 0.08f;
        Matrix previewWorld = Matrix.CreateScale(1.06f * switchPop)
            * Matrix.CreateRotationZ(flightSway * 0.022f)
            * Matrix.CreateRotationY(aircraftPreviewYaw)
            * Matrix.CreateRotationX(aircraftPreviewPitch + flightSway * 0.018f);
        previewWorld.Translation = new Vector3(0f, hover * 0.36f + hangarSwitchPulse * 0.4f, 0f);

        effect.World = previewWorld;
        effect.View = view;
        effect.Projection = projection;
        ShipMesh.ConfigureTexturedLighting(effect, aircraftTexture);
        effect.AmbientLightColor = new Vector3(0.62f, 0.65f, 0.70f);
        effect.DirectionalLight0.DiffuseColor = new Vector3(0.80f, 0.82f, 0.86f);
        effect.DirectionalLight1.Enabled = true;
        effect.DirectionalLight1.Direction =
            Vector3.Normalize(new Vector3(0.45f, -0.3f, 0.8f));
        effect.DirectionalLight1.DiffuseColor = new Vector3(
            0.18f + accent.R / 255f * 0.22f,
            0.18f + accent.G / 255f * 0.22f,
            0.22f + accent.B / 255f * 0.22f);
        effect.DirectionalLight1.SpecularColor = Vector3.Zero;
        GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            playerModel.Draw(GraphicsDevice);
        }
        effect.TextureEnabled = false;
        effect.LightingEnabled = false;
        effect.Texture = null;

        // Live pulsing idle plasma thruster flames & wingtip nav strobes right in the hangar!
        DrawLobbyJetEffects(previewWorld, design);
        DrawLobbyEscortDrones(previewWorld);

        GraphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
        view = previousView;
        projection = previousProjection;
        cameraPosition = previousCameraPosition;
    }

    private void DrawLobbyTurntable3D(Color accent, Color accentBright)
    {
        List<VertexPositionColor> glowVerts = dynamicVertices;
        glowVerts.Clear();

        Vector3 padCenter = new(0f, -3.55f, 0f);
        float spinA = elapsed * 0.45f;
        float spinB = -elapsed * 0.78f;

        // Outer segmented holographic projection ring
        const int segs = 48;
        for (int i = 0; i < segs; i++)
        {
            if (i % 6 == 5) continue; // Crisp tactical gaps
            float a0 = spinA + MathHelper.TwoPi * i / segs;
            float a1 = spinA + MathHelper.TwoPi * (i + 1) / segs;
            Vector3 d0 = new(MathF.Cos(a0), 0f, MathF.Sin(a0));
            Vector3 d1 = new(MathF.Cos(a1), 0f, MathF.Sin(a1));
            Color col = Rgba(accent.R, accent.G, accent.B, 145);
            Color clear = Rgba(accent.R, accent.G, accent.B, 0);
            AddColoredQuad(glowVerts,
                padCenter + d0 * 8.6f, padCenter + d1 * 8.6f,
                padCenter + d1 * 9.5f, padCenter + d0 * 9.5f,
                col, col, clear, clear);
            // Subtle rising vertical holographic light curtain
            AddColoredQuad(glowVerts,
                padCenter + d0 * 8.9f, padCenter + d1 * 8.9f,
                padCenter + d1 * 8.9f + Vector3.Up * 1.45f, padCenter + d0 * 8.9f + Vector3.Up * 1.45f,
                Rgba(accent.R, accent.G, accent.B, 68), Rgba(accent.R, accent.G, accent.B, 68), clear, clear);
        }

        // Counter-rotating inner precision ring
        for (int i = 0; i < 36; i++)
        {
            if (i % 3 == 2) continue;
            float a0 = spinB + MathHelper.TwoPi * i / 36f;
            float a1 = spinB + MathHelper.TwoPi * (i + 1) / 36f;
            Vector3 d0 = new(MathF.Cos(a0), 0f, MathF.Sin(a0));
            Vector3 d1 = new(MathF.Cos(a1), 0f, MathF.Sin(a1));
            Color cIn = Rgba(accentBright.R, accentBright.G, accentBright.B, 185);
            AddColoredQuad(glowVerts,
                padCenter + d0 * 5.8f, padCenter + d1 * 5.8f,
                padCenter + d1 * 6.3f, padCenter + d0 * 6.3f,
                cIn, cIn, cIn, cIn);
        }

        // Holographic switch scan ring rising upward when switching aircraft!
        if (hangarSwitchPulse > 0.02f)
        {
            float riseY = MathHelper.Lerp(-3.5f, 3.8f, 1f - hangarSwitchPulse);
            byte a = (byte)(210f * hangarSwitchPulse);
            AddCrashRing(glowVerts, new Vector3(0f, riseY, 0f), Vector3.UnitX, Vector3.UnitZ,
                7.6f, 0.55f, Rgba(accentBright.R, accentBright.G, accentBright.B, a));
        }

        DrawAdditiveTriangles(glowVerts);
    }

    private void DrawLobbyJetEffects(Matrix previewWorld, AircraftDesign design)
    {
        List<VertexPositionColor> glowVerts = dynamicVertices;
        glowVerts.Clear();

        Vector3 right = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, previewWorld));
        Vector3 up = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, previewWorld));
        Vector3 forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, previewWorld));
        Vector3 backward = -forward;
        Vector3 origin = previewWorld.Translation;

        Vector3 toCam = Vector3.Normalize(cameraPosition - origin);
        Vector3 camR = Vector3.Cross(up, toCam);
        if (camR.LengthSquared() < 0.001f) camR = right;
        else camR.Normalize();
        Vector3 camU = Vector3.Normalize(Vector3.Cross(toCam, camR));

        // Live pulsing idle plasma thruster flames on all engine nozzles
        float pulse = 0.82f + 0.18f * MathF.Sin(elapsed * 18f);
        Color exCol = design.ExhaustColor;
        foreach (float offset in design.EngineOffsets)
        {
            Vector3 nozzle = Vector3.Transform(new Vector3(offset, design.ExhaustY, design.ExhaustZ), previewWorld);
            float flameLen = (2.6f + pulse * 0.85f);
            ShipMesh.AddFlameShell(glowVerts, nozzle, backward, camR, camU,
                flameLen, 0.42f * pulse,
                new Color(exCol.R, exCol.G, exCol.B, (byte)165),
                elapsed * 1.4f + offset, 10, 4);
            ShipMesh.AddFlameShell(glowVerts, nozzle, backward, camR, camU,
                flameLen * 0.58f, 0.20f * pulse,
                new Color(242, 250, 255, 240),
                elapsed * 1.9f + offset, 8, 4);
            AddGlowDisc(glowVerts, nozzle + backward * 0.25f, camR, camU,
                0.95f * pulse, 0.95f * pulse,
                Rgba(exCol.R, exCol.G, exCol.B, 145),
                Rgba(exCol.R, exCol.G, exCol.B, 0), 10);
        }

        // Wingtip navigation lights (port red, starboard green, blinking dorsal beacon)
        Vector3 leftTip = Vector3.Transform(new Vector3(-6.4f, 0.28f, -0.8f), previewWorld);
        Vector3 rightTip = Vector3.Transform(new Vector3(6.4f, 0.28f, -0.8f), previewWorld);
        AddGlowDisc(glowVerts, leftTip, camR, camU, 0.42f, 0.42f,
            Rgba(255, 62, 54, 225), Rgba(255, 50, 40, 0), 8);
        AddGlowDisc(glowVerts, rightTip, camR, camU, 0.42f, 0.42f,
            Rgba(74, 255, 138, 225), Rgba(50, 235, 110, 0), 8);

        float blink = MathF.Pow(0.5f + 0.5f * MathF.Sin(elapsed * 4.8f), 4f);
        if (blink > 0.1f)
        {
            Vector3 beaconPos = Vector3.Transform(new Vector3(0f, 0.88f, -2.4f), previewWorld);
            AddGlowDisc(glowVerts, beaconPos, camR, camU, 0.35f + blink * 0.38f, 0.35f + blink * 0.38f,
                Rgba(255, 92, 62, (byte)(240f * blink)), Rgba(255, 60, 40, 0), 8);
        }

        DrawAdditiveTriangles(glowVerts);
    }

    private Rectangle GetLobbyModeButton()
    {
        int x = Math.Max(24, GraphicsDevice.Viewport.Width - 322);
        int y = GraphicsDevice.Viewport.Height / 2 - 48;
        return new Rectangle(x + 22, y + 102, 254, 42);
    }

    private Rectangle GetLobbyStartButton()
    {
        int x = Math.Max(24, GraphicsDevice.Viewport.Width - 322);
        int y = GraphicsDevice.Viewport.Height / 2 - 48;
        return new Rectangle(x + 24, y + 178, 250, 58);
    }

    private Rectangle GetLobbyDesignButton()
    {
        int y = Math.Max(116, GraphicsDevice.Viewport.Height - 178);
        return new Rectangle(44, y + 62, 224, 42);
    }

    private Rectangle GetRoundOverFlyAgainButton()
    {
        int panelX = (GraphicsDevice.Viewport.Width - 640) / 2;
        int panelY = (GraphicsDevice.Viewport.Height - 500) / 2;
        return new Rectangle(panelX + 50, panelY + 330, 250, 48);
    }

    private Rectangle GetRoundOverMainMenuButton()
    {
        int panelX = (GraphicsDevice.Viewport.Width - 640) / 2;
        int panelY = (GraphicsDevice.Viewport.Height - 500) / 2;
        return new Rectangle(panelX + 340, panelY + 330, 250, 48);
    }

    private Rectangle GetLobbyPlayTab() => new(326, 18, 112, 42);

    private Rectangle GetLobbyHangarTab() => new(446, 18, 142, 42);

    private Rectangle GetLobbyOnlineTab() => new(594, 18, 146, 42);
    private Rectangle GetLobbySettingsTab() => new(752, 18, 152, 42);

    private bool HandleLobbyTabClick(MouseState mouse)
    {
        bool pauseContext = menuScreen == MenuScreen.Paused
            || ((menuScreen is MenuScreen.Settings or MenuScreen.AircraftSelection)
                && menuReturnScreen == MenuScreen.Paused);
        MenuScreen returnScreen = pauseContext ? MenuScreen.Paused : MenuScreen.Main;

        if (GetLobbyPlayTab().Contains(mouse.X, mouse.Y))
        {
            if (IsOnlineClient && !netSession.Connected) DisconnectOnline();
            if (pauseContext)
                ResumeGame();
            else
            {
                menuScreen = MenuScreen.Main;
                menuSelection = 0;
                IsMouseVisible = true;
            }
            return true;
        }

        if (GetLobbyHangarTab().Contains(mouse.X, mouse.Y))
        {
            if (IsOnlineClient && !netSession.Connected) DisconnectOnline();
            OpenAircraftSelection(returnScreen);
            return true;
        }

        if (GetLobbyOnlineTab().Contains(mouse.X, mouse.Y))
        {
            menuScreen = MenuScreen.OnlineLobby;
            onlineMenuSelection = 0;
            onlineEditingIp = false;
            audio?.PlayUi();
            return true;
        }
        if (GetLobbySettingsTab().Contains(mouse.X, mouse.Y))
        {
            if (IsOnlineClient && !netSession.Connected) DisconnectOnline();
            OpenSettings(returnScreen);
            return true;
        }

        return false;
    }

    private void DrawLobby()
    {
        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        DrawLobbyVignette(width, height);

        spriteBatch.Draw(pixel, new Rectangle(0, 0, width, 72), Rgba(4, 11, 20, 226));
        spriteBatch.Draw(pixel, new Rectangle(0, 72, width, 2), Rgba(58, 134, 158, 120));
        spriteBatch.Draw(pixel, new Rectangle(0, 72, width, 1), Rgba(122, 218, 241, 170));
        int titleX = introLogo is not null ? 66 : 36;
        DrawMenuText("AERO", titleX, 20, Rgb(123, 225, 251), 2);
        DrawMenuText("ARENA", titleX + 52, 20, Rgb(236, 244, 248), 2);
        DrawMenuText("COMBATE AEREO 3D", titleX + 140, 26, Rgb(135, 160, 176), 1);

        Rectangle playTab = GetLobbyPlayTab();
        Rectangle hangarTab = GetLobbyHangarTab();
        Rectangle onlineTab = GetLobbyOnlineTab();
        Rectangle settingsTab = GetLobbySettingsTab();
        DrawLobbyTab(playTab, "JUGAR", menuScreen == MenuScreen.Main);
        DrawLobbyTab(hangarTab, "HANGAR", menuScreen == MenuScreen.AircraftSelection);
        DrawLobbyTab(onlineTab, "ONLINE", menuScreen == MenuScreen.OnlineLobby);
        DrawLobbyTab(settingsTab, "AJUSTES", menuScreen == MenuScreen.Settings);
        DrawMenuText("SISTEMAS LISTOS", width - 172, 27, Rgb(132, 235, 186), 1);
        float readyPulse = 0.65f + 0.35f * MathF.Sin(elapsed * 4.2f);
        spriteBatch.Draw(pixel, new Rectangle(width - 218, 27, 12, 12), FadeColor(82, 240, 165, 0.25f * readyPulse));
        spriteBatch.Draw(pixel, new Rectangle(width - 215, 30, 6, 6), Rgb(86, 242, 168));
        // Mini animated telemetry equalizer bars
        for (int b = 0; b < 5; b++)
        {
            int bh = 4 + (int)(MathF.Abs(MathF.Sin(elapsed * (3.2f + b * 0.7f) + b * 1.3f)) * 12f);
            spriteBatch.Draw(pixel, new Rectangle(width - 252 + b * 5, 40 - bh, 3, bh),
                FadeColor(98, 224, 250, 0.78f));
        }

        if (menuScreen == MenuScreen.Main)
        {
            DrawMainLobby(width, height);
        }
        else if (menuScreen == MenuScreen.AircraftSelection)
        {
            DrawHangarSelectionOverlay(width, height);
        }
        else
        {
            const int panelWidth = 640;
            const int panelHeight = 500;
            int panelX = (width - panelWidth) / 2;
            int panelY = (height - panelHeight) / 2;
            DrawPanel(new Rectangle(panelX, panelY, panelWidth, panelHeight), Rgba(7, 18, 30, 238));
            switch (menuScreen)
            {
                case MenuScreen.Paused:
                    DrawMenuText("VUELO EN PAUSA", panelX + 50, panelY + 46, Rgb(255, 190, 96), 2);
                    DrawMenuOptions(panelX, panelY + 114,
                        new[] { "REANUDAR VUELO", "REINICIAR MISION", "DISEÑO DE NAVE", "CONFIGURACION", "MENU PRINCIPAL" },
                        menuSelection);
                    DrawMenuText("W/S MOTOR  A/D ALABEO  Q TURBO  CLIC IZQ DISPARO  R/CLIC DER RECARGA",
                        panelX + 50, panelY + 412, Rgb(146, 182, 200), 1);
                    DrawMenuText("TAB FIJAR  M MISIL  ESPACIO DISPARO  F3 CURSOR  F BENGALAS",
                        panelX + 50, panelY + 428, Rgb(146, 182, 200), 1);
                    DrawMenuText("ESC REANUDAR", panelX + 50, panelY + 452, Rgb(133, 170, 190), 1);
                    break;
                case MenuScreen.RoundOver:
                    bool wonCampaign = currentGameMode == GameMode.Campaign && campaignPhase == CampaignPhase.CampaignVictory;
                    DrawMenuText(wonCampaign ? "¡VICTORIA DE CAMPAÑA!" : "RONDA COMPLETADA",
                        panelX + 50, panelY + 48,
                        wonCampaign ? Rgb(118, 248, 162) : Rgb(255, 190, 96), 2);
                    DrawMenuText($"PUNTAJE {score:00000}", panelX + 50, panelY + 104,
                        Rgb(236, 244, 248), 3);
                    DrawMenuText($"MEJOR   {bestScore:00000}", panelX + 50, panelY + 148,
                        Rgb(160, 199, 215), 1);
                    if (roundWasBest)
                        DrawMenuText("NUEVO RECORD", panelX + 50, panelY + 166,
                            Rgb(255, 213, 59), 1);
                    DrawMenuText($"BAJAS {kills:00}   NIVEL {PlayerLevel:00}   NAVE {PlayerDesign.Name}",
                        panelX + 50, panelY + 196, Rgb(196, 218, 228), 1);
                    Rectangle flyAgain = GetRoundOverFlyAgainButton();
                    Rectangle mainMenu = GetRoundOverMainMenuButton();
                    DrawRoundOverButton(flyAgain, "VOLAR DE NUEVO", menuSelection == 0);
                    DrawRoundOverButton(mainMenu, "MENU PRINCIPAL", menuSelection == 1);
                    DrawMenuText("ENTER ELEGIR   ESC MENU PRINCIPAL", panelX + 50, panelY + 438,
                        Rgb(133, 170, 190), 1);
                    break;
                case MenuScreen.OnlineLobby:
                    DrawMenuText($"MULTIJUGADOR ONLINE  (HASTA {netSession.MaximumParticipants} PILOTOS)", panelX + 50, panelY + 42, Rgb(98, 232, 255), 2);
                    DrawMenuText($"TU IP LOCAL / VPN:  {onlineLocalIpDisplay}   PUERTO {netSession.Configuration.Port}",
                        panelX + 50, panelY + 76, Rgb(168, 212, 228), 1);
                    string visibleAddress = onlineIpInput.Length > 29
                        ? "..." + onlineIpInput[^26..]
                        : onlineIpInput;
                    string ipLabel = $"SERVIDOR: {visibleAddress.ToUpperInvariant()}{(onlineEditingIp ? "_" : "")}";
                    DrawMenuOptions(panelX, panelY + 114,
                        new[]
                        {
                            "CREAR SALA COOP  (JEFES)",
                            "CREAR SALA PVP  (MAPA ABIERTO)",
                            ipLabel,
                            "UNIRSE A SALA",
                            "VOLVER"
                        }, onlineMenuSelection);
                    string onlineStatus = onlineReconnecting
                        ? "SERVIDOR DESCONECTADO. RECONECTANDO AUTOMATICAMENTE..."
                        : netSession.StatusMessage;
                    if (onlineStatus.Length > 79) onlineStatus = onlineStatus[..76] + "...";
                    DrawMenuText($"ESTADO: {onlineStatus.ToUpperInvariant()}",
                        panelX + 50, panelY + 414,
                        netSession.Connected ? Rgb(118, 245, 162) : Rgb(255, 206, 96), 1);
                    DrawMenuText("ENTER EDITA LA DIRECCION IP O EL NOMBRE DNS DEL SERVIDOR",
                        panelX + 50, panelY + 442, Rgb(133, 170, 190), 1);
                    break;
                case MenuScreen.Settings:
                    DrawMenuText("CONFIGURACION", panelX + 50, panelY + 55, Rgb(255, 190, 96), 2);
                    string sensitivity = $"SENSIBILIDAD RATON {Math.Round(mouseBankSensitivity * 1000):000}";
                    DrawMenuOptions(panelX, panelY + 142,
                        new[]
                        {
                            sensitivity,
                            $"INVERTIR EJE Y {(invertMouseY ? "SI" : "NO")}",
                            $"PANTALLA COMPLETA {(fullScreen ? "SI" : "NO")}",
                            $"GRAFICOS {GraphicsQualityName}",
                            "VOLVER"
                        }, settingsSelection);
                    DrawMenuText("IZQUIERDA / DERECHA CAMBIAR VALOR", panelX + 50, panelY + 438,
                        Rgb(133, 170, 190), 1);
                    break;
                case MenuScreen.AircraftSelection:
                    DrawMenuText("HANGAR DE NAVES", panelX + 50, panelY + 55, Rgb(255, 190, 96), 2);
                    Rectangle previousAircraft = GetAircraftPreviousButton();
                    Rectangle nextAircraft = GetAircraftNextButton();
                    spriteBatch.Draw(pixel, previousAircraft, Rgba(33, 72, 92, 238));
                    spriteBatch.Draw(pixel, nextAircraft, Rgba(33, 72, 92, 238));
                    DrawMenuText("ANTERIOR", previousAircraft.X + 15,
                        previousAircraft.Y + 15, Rgb(160, 235, 251), 1);
                    DrawMenuText("SIGUIENTE", nextAircraft.X + 33,
                        nextAircraft.Y + 15, Rgb(160, 235, 251), 1);
                    AircraftDesign selectedDesign = PlayerDesign;
                    DrawMenuText(selectedDesign.Name,
                        panelX + 215, panelY + 208, Rgb(235, 244, 249), 2);
                    DrawMenuText(selectedDesign.Role,
                        panelX + 50, panelY + 246, Rgb(133, 170, 190), 1);
                    DrawMenuText($"SPD {MathF.Round(MaximumSpeed * selectedDesign.Speed):000}   AGI {selectedDesign.Agility * 100f:000}   ARM {selectedDesign.ArmorRating:000}",
                        panelX + 50, panelY + 278, Rgb(196, 218, 228), 1);
                    DrawMenuText($"GUN {selectedDesign.Magazine:00}   RELOAD {selectedDesign.Reload.ToString("0.0", CultureInfo.InvariantCulture)}S   DMG {selectedDesign.Damage:00}",
                        panelX + 50, panelY + 300, Rgb(196, 218, 228), 1);
                    DrawMenuText($"ESPECIAL  {selectedDesign.SpecialTrait}",
                        panelX + 50, panelY + 322, Rgb(255, 204, 102), 1);
                    DrawMenuText($"{aircraftDesignSelection + 1:00} / {AircraftDesigns.Length:00}",
                        panelX + 50, panelY + 348, Rgb(160, 199, 215), 1);
                    DrawAircraftSwatches(panelX + 50, panelY + 382);
                    DrawMenuText("ENTER APLICAR Y VOLVER", panelX + 50, panelY + 438,
                        Rgb(133, 170, 190), 1);
                    break;
            }
        }

        spriteBatch.Draw(pixel, new Rectangle(0, height - 52, width, 52), Rgba(4, 11, 20, 168));
        spriteBatch.Draw(pixel, new Rectangle(0, height - 52, width, 1), Rgba(58, 134, 158, 110));
        DrawMenuText(menuScreen == MenuScreen.Main
            ? "FLECHAS NAVEGAR     ENTER ELEGIR     ESC SALIR"
            : "ESC VOLVER     ENTER ELEGIR", 34, height - 31, Rgb(141, 168, 184), 1);
        spriteBatch.End();

        if (introLogo is not null)
        {
            spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);
            spriteBatch.Draw(introLogo, new Rectangle(16, 14, 42, 42), Color.White);
            spriteBatch.End();
        }

        if (lobbyRevealRemaining > 0f)
        {
            float veil = SmoothStep01(lobbyRevealRemaining / LobbyRevealDuration);
            spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.PointClamp);
            spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                FadeColor(4, 11, 20, veil));
            spriteBatch.End();
        }
    }

    private void DrawHangarSelectionOverlay(int width, int height)
    {
        MouseState mouse = Mouse.GetState();
        AircraftDesign design = PlayerDesign;
        Color accent = design.Accent;

        // Sleek flanking < PREV and NEXT > buttons leaving the 3D jet 100% unobstructed in center!
        Rectangle prevBtn = GetAircraftPreviousButton();
        Rectangle nextBtn = GetAircraftNextButton();
        bool prevHover = prevBtn.Contains(mouse.X, mouse.Y);
        bool nextHover = nextBtn.Contains(mouse.X, mouse.Y);

        DrawPanel(prevBtn, prevHover ? FadeColor(28, 74, 98, 0.92f) : FadeColor(8, 20, 34, 0.84f));
        spriteBatch.Draw(pixel, new Rectangle(prevBtn.X, prevBtn.Y, 3, prevBtn.Height),
            prevHover ? Rgb(140, 240, 255) : accent);
        DrawMenuText("< ANT", prevBtn.X + 26, prevBtn.Y + 19,
            prevHover ? Rgb(245, 252, 255) : Rgb(175, 232, 248), 2);

        DrawPanel(nextBtn, nextHover ? FadeColor(28, 74, 98, 0.92f) : FadeColor(8, 20, 34, 0.84f));
        spriteBatch.Draw(pixel, new Rectangle(nextBtn.Right - 3, nextBtn.Y, 3, nextBtn.Height),
            nextHover ? Rgb(140, 240, 255) : accent);
        DrawMenuText("SIG >", nextBtn.X + 26, nextBtn.Y + 19,
            nextHover ? Rgb(245, 252, 255) : Rgb(175, 232, 248), 2);

        // Sleek bottom tactical spec dock (compact, translucent, full stats + livery swatches)
        int dockW = Math.Min(820, width - 48);
        int dockH = 148;
        int dockX = (width - dockW) / 2;
        int dockY = height - dockH - 64;
        DrawPanel(new Rectangle(dockX, dockY, dockW, dockH), FadeColor(6, 15, 26, 0.88f));
        spriteBatch.Draw(pixel, new Rectangle(dockX, dockY, dockW, 2), accent);

        DrawMenuText(design.Name, dockX + 26, dockY + 18, Rgb(244, 250, 255), 3);
        DrawMenuText(design.Role, dockX + 26, dockY + 52, Rgb(154, 194, 212), 1);
        DrawMenuText($"ESPECIAL  {design.SpecialTrait}", dockX + 26, dockY + 74, Rgb(255, 206, 102), 1);
        DrawAircraftSwatches(dockX + 26, dockY + 100);
        DrawMenuText($"{aircraftDesignSelection + 1:00} / {AircraftDesigns.Length:00}   ARRASTRA PARA GIRAR   ENTER APLICAR",
            dockX + 26, dockY + 124, Rgb(134, 174, 194), 1);

        // Right-side animated stat bars inside dock
        int barX = dockX + dockW - 320;
        DrawAnimatedStatRow(barX, dockY + 22, "VELOCIDAD", uiSpeedBar, Rgb(86, 224, 255));
        DrawAnimatedStatRow(barX, dockY + 50, "AGILIDAD", uiAgilityBar, Rgb(118, 245, 162));
        DrawAnimatedStatRow(barX, dockY + 78, "BLINDAJE", uiArmorBar, Rgb(255, 196, 92));
        DrawAnimatedStatRow(barX, dockY + 106, "POTENCIA", uiFirepowerBar, accent);
    }

    private void DrawAnimatedStatRow(int x, int y, string label, float value, Color barColor)
    {
        DrawMenuText(label, x, y, Rgb(168, 198, 214), 1);
        var rect = new Rectangle(x + 92, y + 2, 196, 8);
        spriteBatch.Draw(pixel, rect, FadeColor(28, 46, 62, 0.88f));
        int fillW = (int)(rect.Width * MathHelper.Clamp(value, 0.05f, 1f));
        spriteBatch.Draw(pixel, new Rectangle(rect.X, rect.Y, fillW, rect.Height), barColor);
        spriteBatch.Draw(pixel, new Rectangle(rect.X, rect.Y, fillW, 2), Color.Lerp(barColor, Color.White, 0.45f));
    }

    private void DrawMainLobby(int width, int height)
    {
        MouseState mouse = Mouse.GetState();
        AircraftDesign design = PlayerDesign;
        Color accent = design.Accent;

        int leftY = 104;
        int leftHeight = Math.Max(430, height - 172);
        DrawPanel(new Rectangle(24, leftY, 276, leftHeight), FadeColor(6, 16, 28, 0.86f));
        spriteBatch.Draw(pixel, new Rectangle(24, leftY, 3, leftHeight), accent);
        spriteBatch.Draw(pixel, new Rectangle(24, leftY, 276, 2), FadeColor(accent.R, accent.G, accent.B, 0.55f));

        DrawMenuText("INFORME DE VUELO", 44, leftY + 22, Rgb(131, 224, 249), 1);
        spriteBatch.Draw(pixel, new Rectangle(44, leftY + 38, 62, 2), accent);
        DrawMenuText("NAVE ACTIVA", 44, leftY + 56, Rgb(134, 159, 174), 1);
        DrawMenuText(design.Name, 44, leftY + 76, Rgb(247, 250, 255), 3);
        DrawMenuText(design.Role, 44, leftY + 112, Rgb(186, 206, 218), 1);
        spriteBatch.Draw(pixel, new Rectangle(44, leftY + 134, 232, 1), FadeColor(accent.R, accent.G, accent.B, 0.35f));

        // Animated visual stat bars
        DrawLobbyStatBar(44, leftY + 154, "VEL. MAX", $"{MathF.Round(MaximumSpeed * design.Speed):000}", uiSpeedBar, Rgb(86, 224, 255));
        DrawLobbyStatBar(44, leftY + 196, "AGILIDAD", $"{design.Agility * 100f:000}", uiAgilityBar, Rgb(118, 245, 162));
        DrawLobbyStatBar(44, leftY + 238, "BLINDAJE", $"{design.ArmorRating:000}", uiArmorBar, Rgb(255, 196, 92));
        DrawLobbyStatBar(44, leftY + 280, "POTENCIA", $"{design.Magazine:00} RDS", uiFirepowerBar, accent);

        DrawMenuText("SISTEMA ESPECIAL", 44, leftY + 328, Rgb(134, 164, 180), 1);
        DrawMenuText(design.SpecialTrait, 44, leftY + 346, Rgb(255, 206, 102), 1);

        Rectangle changeAircraft = GetLobbyDesignButton();
        bool changeHover = changeAircraft.Contains(mouse.X, mouse.Y);
        spriteBatch.Draw(pixel, changeAircraft, changeHover ? FadeColor(42, 96, 122, 0.95f) : FadeColor(24, 58, 78, 0.92f));
        spriteBatch.Draw(pixel, new Rectangle(changeAircraft.X, changeAircraft.Y, changeAircraft.Width, 2),
            changeHover ? Rgb(150, 242, 255) : accent);
        DrawMenuText("CAMBIAR NAVE", changeAircraft.X + 18, changeAircraft.Y + 13,
            changeHover ? Rgb(245, 252, 255) : Rgb(168, 235, 251), 1);

        // Right-side Pilot Status & Launch Card
        int cardX = Math.Max(24, width - 322);
        int cardY = height / 2 - 48;
        DrawPanel(new Rectangle(cardX, cardY, 298, 256), FadeColor(6, 16, 28, 0.88f));
        spriteBatch.Draw(pixel, new Rectangle(cardX, cardY, 298, 2), FadeColor(accent.R, accent.G, accent.B, 0.65f));
        DrawMenuText("ESTADO DEL PILOTO", cardX + 22, cardY + 20, Rgb(132, 225, 247), 1);
        DrawMenuText("PORTANAVES 01  //  LISTO", cardX + 22, cardY + 50, Rgb(221, 238, 245), 1);
        DrawMenuText("MODO DE JUEGO  (CLIC CAMBIAR)", cardX + 22, cardY + 84, Rgb(134, 160, 176), 1);
        Rectangle modeBtn = GetLobbyModeButton();
        bool modeHover = modeBtn.Contains(mouse.X, mouse.Y);
        spriteBatch.Draw(pixel, modeBtn, modeHover ? FadeColor(36, 78, 102, 0.92f) : FadeColor(18, 42, 60, 0.88f));
        spriteBatch.Draw(pixel, new Rectangle(modeBtn.X, modeBtn.Y, 3, modeBtn.Height),
            currentGameMode == GameMode.Campaign ? Rgb(255, 196, 86) : Rgb(92, 224, 255));
        DrawMenuText(currentGameMode == GameMode.Campaign ? "CAMPAÑA  (3 JEFES)" : "ARENA SOLO  (3 MIN)",
            modeBtn.X + 12, modeBtn.Y + 13, Rgb(244, 248, 252), 1);
        DrawMenuText($"MEJOR PUNTAJE  {bestScore:00000}", cardX + 22, cardY + 160, Rgb(255, 196, 96), 1);

        // Animated glowing START FLIGHT button with hover lift + sheen sweep
        Rectangle startButton = GetLobbyStartButton();
        bool startHover = startButton.Contains(mouse.X, mouse.Y);
        float btnPulse = 0.5f + 0.5f * MathF.Sin(elapsed * 3.8f);
        Color buttonColor = startHover
            ? Rgb(255, 228, 96)
            : (menuSelection == 0 ? Rgb(255, 213, 59) : Rgb(239, 191, 44));

        spriteBatch.Draw(pixel, new Rectangle(startButton.X - 6, startButton.Y - 6,
            startButton.Width + 12, startButton.Height + 12),
            FadeColor(255, 213, 59, (startHover ? 0.34f : 0.16f) + btnPulse * 0.10f));
        spriteBatch.Draw(pixel, new Rectangle(startButton.X + 4, startButton.Y + 5,
            startButton.Width, startButton.Height), FadeColor(0, 0, 0, 0.45f));
        spriteBatch.Draw(pixel, startButton, buttonColor);

        // Animated bright light-sheen sweeping across START FLIGHT button
        float sheenT = (elapsed * 0.72f) % 1.6f;
        if (sheenT < 1f)
        {
            int sx = startButton.X + (int)(sheenT * (startButton.Width - 36));
            spriteBatch.Draw(pixel, new Rectangle(sx, startButton.Y, 36, startButton.Height),
                FadeColor(255, 255, 235, MathF.Sin(sheenT * MathF.PI) * 0.36f));
        }

        spriteBatch.Draw(pixel, new Rectangle(startButton.X, startButton.Y,
            startButton.Width, 3), Rgb(255, 245, 175));
        spriteBatch.Draw(pixel, new Rectangle(startButton.X, startButton.Bottom - 2,
            startButton.Width, 2), FadeColor(173, 124, 12, 0.85f));
        DrawMenuText("INICIAR VUELO", startButton.X + 48, startButton.Y + 18, Rgb(18, 24, 28), 2);
        DrawMenuText("CLIC + ARRASTRAR PARA VER LA NAVE", width / 2 - 96, height - 31,
            Rgb(156, 198, 214), 1);
    }

    private void DrawLobbyStatBar(int x, int y, string name, string value, float progress, Color barColor)
    {
        DrawMenuText(name, x, y, Rgb(146, 174, 190), 1);
        DrawMenuText(value, x + 158, y, Rgb(234, 244, 248), 1);
        var rect = new Rectangle(x, y + 18, 232, 6);
        spriteBatch.Draw(pixel, rect, FadeColor(28, 46, 62, 0.88f));
        int fillW = (int)(rect.Width * MathHelper.Clamp(progress, 0.05f, 1f));
        spriteBatch.Draw(pixel, new Rectangle(rect.X, rect.Y, fillW, rect.Height), barColor);
        spriteBatch.Draw(pixel, new Rectangle(rect.X, rect.Y, fillW, 2), Color.Lerp(barColor, Color.White, 0.42f));
    }

    private void DrawLobbyTab(Rectangle bounds, string label, bool active)
    {
        if (active)
        {
            spriteBatch.Draw(pixel, new Rectangle(bounds.X + 8, bounds.Bottom - 12,
                bounds.Width - 16, 9), Rgba(99, 222, 250, 22));
            spriteBatch.Draw(pixel, new Rectangle(bounds.X + 4, bounds.Bottom - 3,
                bounds.Width - 8, 3), Rgba(99, 222, 250, 235));
            spriteBatch.Draw(pixel, new Rectangle(bounds.X + 4, bounds.Bottom - 3,
                bounds.Width - 8, 1), Rgba(196, 246, 255, 220));
        }
        DrawMenuText(label, bounds.X + 12, bounds.Y + 15,
            active ? Rgb(224, 245, 251) : Rgb(148, 173, 187), 1);
    }

    private void DrawRoundOverButton(Rectangle bounds, string label, bool selected)
    {
        spriteBatch.Draw(pixel, bounds,
            selected ? Rgba(39, 78, 99, 235) : Rgba(20, 44, 59, 220));
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, 2),
            selected ? Rgb(99, 222, 250) : Rgb(58, 96, 114));
        DrawMenuText(label, bounds.X + (bounds.Width - label.Length * 12) / 2,
            bounds.Y + 16, selected ? Rgb(224, 245, 251) : Rgb(160, 185, 199), 2);
    }

    private void DrawLobbyStat(int x, int y, string name, string value)
    {
        DrawMenuText(name, x, y, Rgb(137, 163, 178), 1);
        DrawMenuText(value, x + 136, y, Rgb(226, 236, 238), 1);
        spriteBatch.Draw(pixel, new Rectangle(x, y + 23, 214, 1), Rgba(93, 124, 140, 115));
    }

    private void DrawAircraftSwatches(int x, int y)
    {
        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        spriteBatch.Draw(pixel, new Rectangle(x, y, 56, 16), design.Armor);
        spriteBatch.Draw(pixel, new Rectangle(x + 64, y, 56, 16), design.DarkArmor);
        spriteBatch.Draw(pixel, new Rectangle(x + 128, y, 56, 16), design.Accent);
        spriteBatch.Draw(pixel, new Rectangle(x + 192, y, 56, 16), design.Canopy);
    }

    private void DrawMenuOptions(int panelX, int firstY, string[] options, int selected)
    {
        for (int index = 0; index < options.Length; index++)
            DrawMenuOption(panelX, firstY + index * 52, options[index], index == selected);
    }

    private void DrawMenuOption(int panelX, int y, string text, bool selected)
    {
        Rectangle row = new(panelX + 40, y - 9, 560, 38);
        if (selected)
            spriteBatch.Draw(pixel, row, Rgba(39, 78, 99, 210));
        DrawMenuText(selected ? $" {text}" : text, panelX + 56, y, 
            selected ? Rgb(146, 234, 255) : Rgb(194, 211, 222), 2);
    }

    private void DrawAircraftPreview(int centerX, int centerY)
    {
        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        spriteBatch.Draw(pixel, new Rectangle(centerX - 56, centerY - 5, 112, 10), design.Armor);
        spriteBatch.Draw(pixel, new Rectangle(centerX - 24, centerY - 31, 48, 62), design.Accent);
        spriteBatch.Draw(pixel, new Rectangle(centerX - 9, centerY - 42, 18, 82), design.DarkArmor);
        spriteBatch.Draw(pixel, new Rectangle(centerX - 8, centerY - 26, 16, 20), design.Canopy);
        spriteBatch.Draw(pixel, new Rectangle(centerX - 34, centerY + 24, 68, 7), design.Accent);
        int swatchX = centerX - 56;
        int swatchY = centerY + 64;
        spriteBatch.Draw(pixel, new Rectangle(swatchX, swatchY, 34, 8), design.Armor);
        spriteBatch.Draw(pixel, new Rectangle(swatchX + 39, swatchY, 34, 8), design.Accent);
        spriteBatch.Draw(pixel, new Rectangle(swatchX + 78, swatchY, 34, 8), design.Canopy);
    }

    private Rectangle GetOnlineLobbyOptionBounds(int index) => new(
        (GraphicsDevice.Viewport.Width - 640) / 2 + 44,
        (GraphicsDevice.Viewport.Height - 500) / 2 + 114 + index * 54, 552, 46);

    private void UpdateOnlineLobbyInput(KeyboardState keyboard, MouseState mouse, bool clickPressed)
    {
        if (keyboard.IsKeyDown(Keys.Escape) && previousKeyboard.IsKeyUp(Keys.Escape))
        {
            if (onlineEditingIp)
            {
                onlineEditingIp = false;
                return;
            }
            DisconnectOnline();
            menuScreen = MenuScreen.Main;
            menuSelection = 0;
            audio?.PlayUi();
            return;
        }

        if (onlineEditingIp)
        {
            if (keyboard.IsKeyDown(Keys.Enter) && previousKeyboard.IsKeyUp(Keys.Enter))
            {
                onlineEditingIp = false;
                audio?.PlayUi();
                return;
            }
            if (keyboard.IsKeyDown(Keys.Back) && previousKeyboard.IsKeyUp(Keys.Back) && onlineIpInput.Length > 0)
            {
                onlineIpInput = onlineIpInput[..^1];
                return;
            }
            foreach (Keys key in keyboard.GetPressedKeys())
            {
                if (previousKeyboard.IsKeyDown(key)) continue;
                char? ch = key switch
                {
                    >= Keys.A and <= Keys.Z => (char)('a' + (key - Keys.A)),
                    >= Keys.D0 and <= Keys.D9 => (char)('0' + (key - Keys.D0)),
                    >= Keys.NumPad0 and <= Keys.NumPad9 => (char)('0' + (key - Keys.NumPad0)),
                    Keys.OemPeriod or Keys.Decimal => '.',
                    Keys.OemMinus or Keys.Subtract => '-',
                    _ => null
                };
                if (ch.HasValue && onlineIpInput.Length < 253)
                    onlineIpInput += ch.Value;
            }
            return;
        }

        const int optionCount = 5;
        if ((keyboard.IsKeyDown(Keys.Down) && previousKeyboard.IsKeyUp(Keys.Down))
            || (keyboard.IsKeyDown(Keys.S) && previousKeyboard.IsKeyUp(Keys.S)))
        {
            onlineMenuSelection = (onlineMenuSelection + 1) % optionCount;
            audio?.PlayUi();
        }
        else if ((keyboard.IsKeyDown(Keys.Up) && previousKeyboard.IsKeyUp(Keys.Up))
            || (keyboard.IsKeyDown(Keys.W) && previousKeyboard.IsKeyUp(Keys.W)))
        {
            onlineMenuSelection = (onlineMenuSelection + optionCount - 1) % optionCount;
            audio?.PlayUi();
        }

        // Support mouse hover & click on the 5 menu rows
        bool activate = keyboard.IsKeyDown(Keys.Enter) && previousKeyboard.IsKeyUp(Keys.Enter);
        for (int i = 0; i < optionCount; i++)
        {
            Rectangle row = GetOnlineLobbyOptionBounds(i);
            if (row.Contains(mouse.X, mouse.Y))
            {
                onlineMenuSelection = i;
                if (clickPressed) activate = true;
            }
        }

        if (!activate)
            return;

        audio?.PlayUi();
        switch (onlineMenuSelection)
        {
            case 0:
                StartOnlineHost(OnlineGameType.CoopBosses);
                break;
            case 1:
                StartOnlineHost(OnlineGameType.PvpOpenMap);
                break;
            case 2:
                if (IsOnlineClient && !netSession.Connected) DisconnectOnline();
                onlineEditingIp = true;
                break;
            case 3:
                StartOnlineJoin(onlineIpInput);
                break;
            case 4:
                DisconnectOnline();
                menuScreen = MenuScreen.Main;
                menuSelection = 0;
                break;
        }
    }
}
