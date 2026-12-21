using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private const float IntroSegmentDuration = 6.0f;
    private const float IntroCycleDuration = IntroSegmentDuration * 3f;
    private const float IntroSkipFadeDuration = 0.40f;
    private const float LobbyRevealDuration = 0.55f;

    private Texture2D? introLogo;
    private float introTime;
    private float introTotalTime;
    private int introDimension;
    private bool introSkipping;
    private float introSkipFade;
    private float lobbyRevealRemaining;

    private static float SmoothStep01(float t)
    {
        t = MathHelper.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float EaseOutCubic(float t)
    {
        t = MathHelper.Clamp(t, 0f, 1f);
        float inv = 1f - t;
        return 1f - inv * inv * inv;
    }

    private static Color FadeColor(byte r, byte g, byte b, float alpha) =>
        Color.FromNonPremultiplied(r, g, b, (int)(255f * MathHelper.Clamp(alpha, 0f, 1f)));

    private Texture2D? LoadIntroLogo()
    {
        try
        {
            string logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "IntroLogo.png");
            if (!File.Exists(logoPath))
                return null;

            using FileStream stream = File.OpenRead(logoPath);
            Texture2D texture = Texture2D.FromStream(GraphicsDevice, stream);
            Color[] data = new Color[texture.Width * texture.Height];
            texture.GetData(data);
            for (int i = 0; i < data.Length; i++)
            {
                Color c = data[i];
                if (c.A == 255)
                    continue;
                if (c.A == 0)
                {
                    data[i] = Color.Transparent;
                    continue;
                }
                float a = c.A / 255f;
                data[i] = new Color(
                    (byte)(c.R * a),
                    (byte)(c.G * a),
                    (byte)(c.B * a),
                    c.A);
            }
            texture.SetData(data);
            return texture;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void StartIntroSequence()
    {
        menuScreen = MenuScreen.Intro;
        introTime = 0f;
        introTotalTime = 0f;
        introDimension = 0;
        introSkipping = false;
        introSkipFade = 0f;
        IsMouseVisible = false;
        turboActive = true;
        EnsureSnowWorldAssets();
        EnsureSpaceAssets();
        if (spaceMeteorites.Count == 0)
            ResetSpaceMeteoriteField();
        UpdateIntroActorsAndCamera(0f);
        audio?.PlayIntro();
    }

    private void FinishIntroToLobby()
    {
        audio?.StopIntro();
        turboActive = false;
        introDimension = 0;
        CityBattlefield.CarrierSpawn carrierSpawn = CityBattlefield.GetCarrierSpawn(0);
        player.Position = carrierSpawn.Position;
        player.Yaw = carrierSpawn.Yaw;
        player.Pitch = 0f;
        player.TargetPitch = 0f;
        player.Roll = 0f;
        player.Velocity = Vector3.Zero;
        player.Airspeed = PlayerCruiseSpeed;
        wingTrailCount = 0;
        bulletImpactEffects.Clear();
        muzzleFlashRemaining = 0f;
        hitMarkerRemaining = 0f;
        damageFlashRemaining = 0f;
        cameraShakeRemaining = 0f;
        turboFovBlend = 0f;

        menuScreen = MenuScreen.Main;
        menuSelection = 0;
        lobbyRevealRemaining = LobbyRevealDuration;
        IsMouseVisible = true;
        CenterMouse();
        UpdateCamera();
    }

    private void UpdateIntro(KeyboardState keyboard, MouseState mouse, float delta)
    {
        introTotalTime += delta;
        introTime = (introTime + delta) % IntroCycleDuration;
        introDimension = Math.Clamp((int)(introTime / IntroSegmentDuration), 0, 2);

        UpdateIntroPatrolAircraft(delta);
        if (introDimension == 2)
            UpdateSpaceMeteorites(delta);
        UpdateIntroActorsAndCamera(delta);
        UpdateWingContrails(delta);

        // Press ANY keyboard key or mouse button to enter the game!
        bool anyKeyPressed = keyboard.GetPressedKeys().Length > 0
            && previousKeyboard.GetPressedKeys().Length == 0;
        bool mouseClicked =
            (mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released)
            || (mouse.RightButton == ButtonState.Pressed && previousMouse.RightButton == ButtonState.Released);

        if ((anyKeyPressed || mouseClicked) && !introSkipping && introTotalTime > 0.45f)
        {
            introSkipping = true;
            introSkipFade = 0f;
            audio?.PlayUi();
        }

        if (introSkipping)
        {
            introSkipFade += delta / IntroSkipFadeDuration;
            if (introSkipFade >= 1f)
                FinishIntroToLobby();
        }
    }

    private void UpdateIntroPatrolAircraft(float delta)
    {
        int index = 0;
        foreach (Aircraft plane in aircraft)
        {
            if (plane.IsPlayer)
                continue;
            float orbitRadius = 480f + (index % 4) * 155f;
            float angularSpeed = 0.14f + (index % 3) * 0.035f;
            float angle = introTotalTime * angularSpeed + index * (MathHelper.TwoPi / Math.Max(1, aircraft.Count - 1));
            float altitude = 340f + (index % 5) * 52f + MathF.Sin(introTotalTime * 0.7f + index) * 24f;
            Vector3 nextPos = new(
                MathF.Cos(angle) * orbitRadius,
                altitude,
                MathF.Sin(angle) * orbitRadius);
            Vector3 tangent = Vector3.Normalize(new Vector3(-MathF.Sin(angle), 0f, MathF.Cos(angle)));
            plane.Position = nextPos;
            plane.Yaw = MathF.Atan2(tangent.X, -tangent.Z);
            plane.Pitch = 0f;
            plane.Roll = 0.32f;
            plane.Velocity = tangent * 65f;
            plane.Airspeed = 65f;
            plane.Alive = true;
            index++;
        }
        _ = delta;
    }

    private void UpdateIntroActorsAndCamera(float delta)
    {
        float localT = introTime - introDimension * IntroSegmentDuration;
        float s = SmoothStep01(localT / IntroSegmentDuration);
        float aspect = GraphicsDevice.Viewport.AspectRatio;

        if (introDimension == 0)
        {
            // DIMENSION 01: Ancient Emerald Valley, Flying Sky Carrier & Giant World Tree
            cameraPosition = Vector3.Lerp(
                new Vector3(240f, 475f, -1580f),
                new Vector3(-180f, 445f, -860f),
                s);
            Vector3 lookTarget = Vector3.Lerp(
                new Vector3(0f, 430f, -1120f),
                new Vector3(0f, 455f, 0f),
                s);
            Vector3 camUp = Vector3.Normalize(new Vector3(MathF.Sin(s * MathF.PI) * 0.045f, 1f, 0f));
            view = Matrix.CreateLookAt(cameraPosition, lookTarget, camUp);
            projection = Matrix.CreatePerspectiveFieldOfView(
                MathHelper.ToRadians(MathHelper.Lerp(54f, 49f, s)),
                aspect, 1.5f, 16000f);

            Vector3 jetPos = new(
                MathHelper.Lerp(0f, -90f, s) + MathF.Sin(s * MathF.PI) * 50f,
                MathHelper.Lerp(430f, 478f, s) + MathF.Sin(s * MathF.PI) * 18f,
                MathHelper.Lerp(-1440f, -520f, s));
            Vector3 nextPos = new(
                MathHelper.Lerp(0f, -90f, Math.Min(1f, s + 0.02f)) + MathF.Sin(Math.Min(1f, s + 0.02f) * MathF.PI) * 50f,
                MathHelper.Lerp(430f, 478f, Math.Min(1f, s + 0.02f)) + MathF.Sin(Math.Min(1f, s + 0.02f) * MathF.PI) * 18f,
                MathHelper.Lerp(-1440f, -520f, Math.Min(1f, s + 0.02f)));
            OrientIntroJet(jetPos, nextPos, MathHelper.Lerp(-0.28f, 0.24f, s));
        }
        else if (introDimension == 1)
        {
            // DIMENSION 02: Frozen Peaks — Massive Snowy Alpine Mountains, Glacier Spires & Falling Snow
            cameraPosition = Vector3.Lerp(
                new Vector3(-760f, 520f, -980f),
                new Vector3(360f, 460f, -440f),
                s);
            Vector3 lookTarget = Vector3.Lerp(
                new Vector3(-120f, 380f, -260f),
                new Vector3(160f, 340f, 320f),
                s);
            Vector3 camUp = Vector3.Normalize(new Vector3(-MathF.Sin(s * MathF.PI) * 0.05f, 1f, 0f));
            view = Matrix.CreateLookAt(cameraPosition, lookTarget, camUp);
            projection = Matrix.CreatePerspectiveFieldOfView(
                MathHelper.ToRadians(MathHelper.Lerp(56f, 51f, s)),
                aspect, 1.5f, 16000f);

            Vector3 jetPos = new(
                MathHelper.Lerp(-520f, 240f, s),
                MathHelper.Lerp(465f, 420f, s) + MathF.Sin(s * MathF.PI) * 32f,
                MathHelper.Lerp(-760f, 140f, s));
            Vector3 nextPos = new(
                MathHelper.Lerp(-520f, 240f, Math.Min(1f, s + 0.02f)),
                MathHelper.Lerp(465f, 420f, Math.Min(1f, s + 0.02f)) + MathF.Sin(Math.Min(1f, s + 0.02f) * MathF.PI) * 32f,
                MathHelper.Lerp(-760f, 140f, Math.Min(1f, s + 0.02f)));
            OrientIntroJet(jetPos, nextPos, MathHelper.Lerp(0.30f, -0.26f, s));
        }
        else
        {
            // DIMENSION 03: Deep Space Singularity — Ringed Planet, Smooth Nebulae & Tumbling Meteorites
            cameraPosition = Vector3.Lerp(
                new Vector3(480f, 520f, 640f),
                new Vector3(-260f, 470f, -180f),
                s);
            Vector3 lookTarget = Vector3.Lerp(
                new Vector3(-420f, 560f, -720f),
                new Vector3(-1100f, 680f, -1500f),
                s);
            Vector3 camUp = Vector3.Normalize(new Vector3(MathF.Sin(s * MathF.PI) * 0.055f, 1f, 0f));
            view = Matrix.CreateLookAt(cameraPosition, lookTarget, camUp);
            projection = Matrix.CreatePerspectiveFieldOfView(
                MathHelper.ToRadians(MathHelper.Lerp(58f, 52f, s)),
                aspect, 1.5f, 16000f);

            Vector3 jetPos = new(
                MathHelper.Lerp(260f, -380f, s),
                MathHelper.Lerp(485f, 515f, s) + MathF.Sin(s * MathF.PI) * 28f,
                MathHelper.Lerp(320f, -580f, s));
            Vector3 nextPos = new(
                MathHelper.Lerp(260f, -380f, Math.Min(1f, s + 0.02f)),
                MathHelper.Lerp(485f, 515f, Math.Min(1f, s + 0.02f)) + MathF.Sin(Math.Min(1f, s + 0.02f) * MathF.PI) * 28f,
                MathHelper.Lerp(320f, -580f, Math.Min(1f, s + 0.02f)));
            OrientIntroJet(jetPos, nextPos, MathHelper.Lerp(-0.34f, 0.22f, s));
        }

        cameraFrustum.Matrix = view * projection;
        if (audio is not null)
        {
            Vector3 camRight = new(view.M11, view.M21, view.M31);
            audio.UpdateListener(cameraPosition, camRight);
        }
        _ = delta;
    }

    private void OrientIntroJet(Vector3 jetPos, Vector3 nextPos, float roll)
    {
        Vector3 jetDir = nextPos - jetPos;
        if (jetDir.LengthSquared() > 0.0001f)
        {
            jetDir.Normalize();
            player.Yaw = MathF.Atan2(jetDir.X, -jetDir.Z);
            player.Pitch = MathF.Asin(MathHelper.Clamp(jetDir.Y, -0.8f, 0.8f));
        }
        player.Position = jetPos;
        player.Roll = roll;
        player.Airspeed = PlayerTurboSpeed;
        player.Velocity = Forward(player.Yaw, player.Pitch) * player.Airspeed;
    }

    private void DrawIntroOverlay()
    {
        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        int centerX = width / 2;
        int centerY = height / 2;

        float localT = introTime - introDimension * IntroSegmentDuration;
        int barHeight = Math.Max(48, (int)(height * 0.105f));

        float logoAppear = EaseOutCubic((introTotalTime - 0.35f) / 0.85f);
        float skipFade = introSkipping ? SmoothStep01(introSkipFade) : 0f;
        float startFade = 1f - SmoothStep01(introTotalTime / 0.70f);
        float logoAlpha = logoAppear * (1f - skipFade);
        float veilAlpha = MathF.Max(startFade, skipFade);

        // Smooth cut-flash at each dimension switch (0s, 6s, 12s)
        float cutFlash = 0f;
        if (introTotalTime > 1.0f && localT < 0.30f)
        {
            float cf = 1f - localT / 0.30f;
            cutFlash = cf * cf * 0.42f;
        }

        Color dimAccent = introDimension switch
        {
            0 => Rgb(96, 224, 252),
            1 => Rgb(178, 232, 255),
            _ => Rgb(198, 118, 255)
        };

        spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);

        if (logoAlpha > 0.01f && lobbyGlow is not null)
        {
            int glowSize = (int)(Math.Min(width, height) * 0.72f);
            spriteBatch.Draw(lobbyGlow,
                new Rectangle(centerX - glowSize / 2, centerY - glowSize / 2 - 28, glowSize, glowSize),
                Color.FromNonPremultiplied(4, 10, 18, (int)(155 * logoAlpha)));
        }

        if (logoAlpha > 0.01f && introLogo is not null)
        {
            float scale = MathHelper.Lerp(1.12f, 1.00f, logoAppear)
                + 0.014f * MathF.Sin(introTotalTime * 2.1f);
            int baseSize = Math.Clamp((int)(height * 0.31f), 150, 270);
            int size = (int)(baseSize * scale);
            int logoY = centerY - size / 2 - 58;
            spriteBatch.Draw(introLogo,
                new Rectangle(centerX - size / 2, logoY, size, size),
                Color.White * logoAlpha);
        }

        spriteBatch.End();

        spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.PointClamp);

        if (logoAlpha > 0.01f)
        {
            int titleY = centerY + Math.Clamp((int)(height * 0.11f), 54, 98);
            const string title = "AERO ARENA 3D";
            int titleScale = height >= 700 ? 4 : 3;
            int titleWidth = title.Length * 6 * titleScale;
            DrawMenuText(title, centerX - titleWidth / 2 + 2, titleY + 2,
                FadeColor(4, 10, 18, 0.85f * logoAlpha), titleScale);
            DrawMenuText(title, centerX - titleWidth / 2, titleY,
                FadeColor(240, 248, 255, logoAlpha), titleScale);

            int accentWidth = (int)(Math.Min(420, titleWidth + 36) * EaseOutCubic((introTotalTime - 0.55f) / 0.65f));
            if (accentWidth > 2)
            {
                spriteBatch.Draw(pixel,
                    new Rectangle(centerX - accentWidth / 2, titleY + titleScale * 8 + 8, accentWidth, 2),
                    FadeColor(dimAccent.R, dimAccent.G, dimAccent.B, 0.88f * logoAlpha));
            }

            // Pulsing "PRESIONA CUALQUIER TECLA PARA EMPEZAR" prompt
            float promptAppear = SmoothStep01((introTotalTime - 0.90f) / 0.65f) * (1f - skipFade);
            if (promptAppear > 0.02f)
            {
                float pulse = 0.58f + 0.42f * MathF.Sin(introTotalTime * 3.8f);
                const string prompt = "PRESIONA CUALQUIER TECLA PARA EMPEZAR";
                int pScale = 2;
                int pWidth = prompt.Length * 6 * pScale;
                int pY = titleY + titleScale * 8 + 30;
                DrawMenuText(prompt, centerX - pWidth / 2 + 2, pY + 2,
                    FadeColor(4, 10, 18, 0.85f * promptAppear * pulse), pScale);
                DrawMenuText(prompt, centerX - pWidth / 2, pY,
                    FadeColor(238, 248, 255, promptAppear * pulse), pScale);
            }
        }

        // Current Dimension Caption in lower-left above letterbox
        float capIn = SmoothStep01((localT - 0.35f) / 0.45f);
        float capOut = 1f - SmoothStep01((localT - (IntroSegmentDuration - 0.65f)) / 0.50f);
        float capAlpha = capIn * capOut * (1f - skipFade);
        if (capAlpha > 0.02f)
        {
            string dimTitle = introDimension switch
            {
                0 => "DIMENSION 01  //  VALLE ANTIGUO",
                1 => "DIMENSION 02  //  CUMBRES HELADAS",
                _ => "DIMENSION 03  //  SINGULARIDAD ESPACIAL"
            };
            string dimSub = introDimension switch
            {
                0 => "VALLES ESMERALDA Y PORTANAVES VOLADORES",
                1 => "MONTAÑAS NEVADAS Y VENTISCA ARTICA",
                _ => "NEBULOSAS COSMICAS Y CAMPO DE METEORITOS"
            };
            int capY = height - barHeight - 54;
            spriteBatch.Draw(pixel, new Rectangle(38, capY, 3, 34),
                FadeColor(dimAccent.R, dimAccent.G, dimAccent.B, 0.90f * capAlpha));
            DrawMenuText(dimTitle, 50, capY + 2,
                FadeColor(236, 246, 255, 0.94f * capAlpha), 2);
            DrawMenuText(dimSub, 50, capY + 22,
                FadeColor(168, 212, 232, 0.86f * capAlpha), 1);
        }

        // Clean cinema letterbox bars (zero REC text!)
        spriteBatch.Draw(pixel, new Rectangle(0, 0, width, barHeight), Rgb(4, 10, 18));
        spriteBatch.Draw(pixel, new Rectangle(0, barHeight - 2, width, 2),
            FadeColor(dimAccent.R, dimAccent.G, dimAccent.B, 0.52f));
        spriteBatch.Draw(pixel, new Rectangle(0, height - barHeight, width, barHeight), Rgb(4, 10, 18));
        spriteBatch.Draw(pixel, new Rectangle(0, height - barHeight, width, 2),
            FadeColor(dimAccent.R, dimAccent.G, dimAccent.B, 0.52f));

        if (cutFlash > 0.005f)
        {
            spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                FadeColor(210, 244, 255, cutFlash));
        }

        if (veilAlpha > 0.005f)
        {
            spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                FadeColor(4, 11, 20, veilAlpha));
        }

        spriteBatch.End();
    }
}
