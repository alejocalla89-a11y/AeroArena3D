using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private void DrawHud()
    {
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        if (IsCampaignCinematic)
        {
            DrawCampaignHudAndCinematics();
            spriteBatch.End();
            return;
        }
        DrawCombatScreenEffects();
        DrawRoundStatus();
        DrawCampaignHudAndCinematics();
        DrawOnlineHudMarkers();
        DrawPanel(new Rectangle(24, 22, 300, 136), Rgba(8, 18, 30, 220));
        DrawText($"BAJAS {kills:00}  NVL {PlayerLevel:00}", 40, 35, Rgb(255, 176, 97));
        DrawText(player.Alive ? $"VIDA {player.Hull:000}" : "REAPARECIENDO", 40, 52, Rgb(194, 214, 230));
        DrawBar(new Rectangle(120, 55, 175, 7), player.Hull / (float)MaxHull, Rgb(60, 207, 243));
        DrawText($"XP {experience}/{ExperienceRequiredForLevel(PlayerLevel + 1)}", 40, 68, Rgb(194, 214, 230));
        int currentXp = ExperienceRequiredForLevel(PlayerLevel);
        int nextXp = ExperienceRequiredForLevel(PlayerLevel + 1);
        float xpProgress = nextXp <= currentXp
            ? 1f
            : MathHelper.Clamp((experience - currentXp) / (float)(nextXp - currentXp), 0, 1);
        DrawBar(new Rectangle(120, 71, 175, 6), xpProgress, Rgb(255, 167, 65));
        DrawText(reloadRemaining > 0
            ? $"RECARGA {reloadRemaining.ToString("0.0", CultureInfo.InvariantCulture)}S"
            : $"MUN {ammunition:00}/{PlayerMagazineSize:00}", 40, 84,
            reloadRemaining > 0 ? Rgb(255, 187, 83) : Rgb(194, 214, 230));
        DrawBar(new Rectangle(120, 87, 175, 6), reloadRemaining > 0
            ? 1 - reloadRemaining / PlayerReloadDuration
            : ammunition / (float)PlayerMagazineSize, Rgb(104, 221, 255));
        DrawText($"VEL {player.Airspeed.ToString("000", CultureInfo.InvariantCulture)}",
            40, 101, Rgb(124, 224, 255));
        DrawBar(new Rectangle(120, 104, 175, 7),
            player.Airspeed / SpeedDisplayMaximum,
            player.Airspeed >= PlayerSpeedLimit ? Rgb(255, 177, 82) : Rgb(93, 197, 235));
        // Keep flight HUD clean; controls reference lives in the Pause menu (ESC).

        float boostProgress = turboRemaining / Math.Max(0.1f, PlayerTurboDuration);
        DrawText(turboActive
            ? "TURBO ACTIVO"
            : turboRemaining <= 0
                ? "SUELTA Q PARA RECARGAR"
                : turboRemaining < PlayerTurboDuration
                    ? "TURBO RECARGANDO"
                    : "TURBO LISTO", GraphicsDevice.Viewport.Width - 190, 38,
            turboActive || turboRemaining >= PlayerTurboDuration
                ? Rgb(111, 221, 255)
                : Rgb(185, 198, 208));
        DrawBar(new Rectangle(GraphicsDevice.Viewport.Width - 164, 56, 140, 6),
            boostProgress, turboActive ? Rgb(255, 183, 86) : Rgb(111, 221, 255));
        DrawText(missileRecharge > 0
            ? $"MISIL {missileRecharge.ToString("0", CultureInfo.InvariantCulture)}S"
            : lockedTarget is { Alive: true } ? "MISIL LISTO" : "MISIL LISTO / SIN BLANCO",
            GraphicsDevice.Viewport.Width - 210, 74,
            missileRecharge > 0 ? Rgb(185, 198, 208) : Rgb(255, 176, 97));
        DrawBar(new Rectangle(GraphicsDevice.Viewport.Width - 214, 92, 190, 6),
            1f - missileRecharge / Math.Max(0.1f, PlayerMissileCooldown),
            missileRecharge > 0 ? Rgb(255, 151, 70) : Rgb(255, 196, 104));
        DrawText(flareRecharge > 0
            ? $"BENGALAS {flareRecharge.ToString("0.0", CultureInfo.InvariantCulture)}S"
            : "BENGALAS LISTAS", GraphicsDevice.Viewport.Width - 190, 110,
            flareRecharge > 0 ? Rgb(185, 198, 208) : Rgb(255, 151, 81));
        Color fpsColor = fpsSmoothed >= 57f
            ? Rgb(128, 220, 160)
            : fpsSmoothed >= 45f ? Rgb(255, 196, 104) : Rgb(255, 104, 84);
        DrawText($"FPS {fpsSmoothed:000}", GraphicsDevice.Viewport.Width - 96, 130, fpsColor);
        DrawMissileRadar();
        DrawFlightInstrument();
        if (levelNoticeFrames > 0)
            DrawText($"NIVEL {PlayerLevel}", GraphicsDevice.Viewport.Width / 2 - 46, 82, Rgb(255, 189, 79));
        DrawReticle();
        DrawEnemyCursors();
        spriteBatch.End();
    }

    private void DrawCombatScreenEffects()
    {
        int width = GraphicsDevice.Viewport.Width;
        int height = GraphicsDevice.Viewport.Height;
        Vector2 center = new(width * 0.5f, height * 0.5f);

        // Supersonic radial speed streaks around viewport edges during turbo boost
        if (turboFovBlend > 0.06f && player.Alive)
        {
            const int streakCount = 26;
            float minR = MathF.Min(width, height) * 0.36f;
            float maxR = MathF.Sqrt(width * width + height * height) * 0.56f;
            for (int i = 0; i < streakCount; i++)
            {
                float angle = MathHelper.TwoPi * i / streakCount
                    + MathF.Sin(i * 17.3f) * 0.08f;
                float phase = (elapsed * (2.6f + (i % 4) * 0.45f) + i * 0.37f) % 1f;
                float inner = MathHelper.Lerp(minR, maxR * 0.82f, phase);
                float outer = MathF.Min(maxR, inner + 34f + phase * 82f);
                Vector2 dir = new(MathF.Cos(angle), MathF.Sin(angle));
                float alpha = MathF.Sin(phase * MathF.PI) * 0.34f * turboFovBlend;
                DrawRadarLine(center + dir * inner, center + dir * outer,
                    FadeColor(196, 242, 255, alpha));
            }
        }

        // Crisp tactical crosshair hit-marker flash (cyan-white on hit, amber-red on kill)
        if (hitMarkerRemaining > 0f && player.Alive)
        {
            float hmAlpha = MathHelper.Clamp(hitMarkerRemaining / (hitMarkerKill ? 0.28f : 0.14f), 0f, 1f);
            Color hmColor = hitMarkerKill
                ? FadeColor(255, 118, 68, hmAlpha)
                : FadeColor(186, 246, 255, hmAlpha);
            float gap = hitMarkerKill ? 10f : 8f;
            float len = hitMarkerKill ? 15f : 11f;
            DrawRadarLine(center + new Vector2(-gap - len, -gap - len), center + new Vector2(-gap, -gap), hmColor);
            DrawRadarLine(center + new Vector2(gap + len, -gap - len), center + new Vector2(gap, -gap), hmColor);
            DrawRadarLine(center + new Vector2(-gap - len, gap + len), center + new Vector2(-gap, gap), hmColor);
            DrawRadarLine(center + new Vector2(gap + len, gap + len), center + new Vector2(gap, gap), hmColor);
        }

        // Cinematic death overlay: letterbox bars, crimson vignette, AIRCRAFT DESTROYED banner & fade
        if (!player.Alive)
        {
            float deathFadeIn = SmoothStep01(playerDeathAge / 0.45f);
            float respawnFadeOut = SmoothStep01((playerDeathAge - (PlayerDeathDuration - 0.55f)) / 0.55f);

            // Crimson damage vignette border
            int edge = Math.Max(34, height / 13);
            Color vig = FadeColor(180, 22, 20, 0.34f * deathFadeIn);
            spriteBatch.Draw(pixel, new Rectangle(0, 0, width, edge), vig);
            spriteBatch.Draw(pixel, new Rectangle(0, height - edge, width, edge), vig);
            spriteBatch.Draw(pixel, new Rectangle(0, edge, edge, height - edge * 2), vig);
            spriteBatch.Draw(pixel, new Rectangle(width - edge, edge, edge, height - edge * 2), vig);

            // Cinema letterbox bars
            int barH = (int)(Math.Max(40, height * 0.09f) * deathFadeIn);
            if (barH > 0)
            {
                spriteBatch.Draw(pixel, new Rectangle(0, 0, width, barH), FadeColor(4, 10, 18, 0.92f));
                spriteBatch.Draw(pixel, new Rectangle(0, height - barH, width, barH), FadeColor(4, 10, 18, 0.92f));
            }

            // Center tactical alert banner
            float bannerAlpha = SmoothStep01((playerDeathAge - 0.25f) / 0.40f) * (1f - respawnFadeOut);
            if (bannerAlpha > 0.02f)
            {
                int boxW = 460;
                int boxH = 104;
                int bx = width / 2 - boxW / 2;
                int by = height / 2 - boxH / 2 - 12;
                spriteBatch.Draw(pixel, new Rectangle(bx, by, boxW, boxH), FadeColor(8, 14, 22, 0.84f * bannerAlpha));
                spriteBatch.Draw(pixel, new Rectangle(bx, by, boxW, 2), FadeColor(255, 86, 68, bannerAlpha));
                spriteBatch.Draw(pixel, new Rectangle(bx, by + boxH - 2, boxW, 2), FadeColor(255, 86, 68, 0.7f * bannerAlpha));

                const string destroyedText = "NAVE DESTRUIDA";
                int dtW = destroyedText.Length * 18;
                DrawMenuText(destroyedText, width / 2 - dtW / 2, by + 20,
                    FadeColor(255, 112, 86, bannerAlpha), 3);

                string redeployText = $"REDESPLEGANDO EN PORTANAVES 01  {Math.Max(0f, player.RespawnRemaining).ToString("0.0", CultureInfo.InvariantCulture)}S";
                int rtW = redeployText.Length * 6;
                DrawMenuText(redeployText, width / 2 - rtW / 2, by + 60,
                    FadeColor(196, 224, 238, bannerAlpha), 1);

                float prog = 1f - MathHelper.Clamp(player.RespawnRemaining / PlayerDeathDuration, 0f, 1f);
                int progW = 320;
                int progX = width / 2 - progW / 2;
                spriteBatch.Draw(pixel, new Rectangle(progX, by + 78, progW, 6), FadeColor(34, 52, 66, bannerAlpha));
                spriteBatch.Draw(pixel, new Rectangle(progX, by + 78, (int)(progW * prog), 6), FadeColor(92, 222, 250, bannerAlpha));
            }

            if (respawnFadeOut > 0.01f)
            {
                spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                    FadeColor(4, 11, 20, respawnFadeOut));
            }
        }
        else if (respawnRevealRemaining > 0f)
        {
            float veil = SmoothStep01(respawnRevealRemaining / 0.48f);
            spriteBatch.Draw(pixel, new Rectangle(0, 0, width, height),
                FadeColor(4, 11, 20, veil));
        }

        // Subtle crimson cockpit impact perimeter flash when player takes damage
        if (damageFlashRemaining > 0f)
        {
            float dmgAlpha = MathHelper.Clamp(damageFlashRemaining / 0.40f, 0f, 1f) * 0.42f;
            int border = Math.Max(22, height / 18);
            Color edgeCol = FadeColor(255, 42, 34, dmgAlpha);
            spriteBatch.Draw(pixel, new Rectangle(0, 0, width, border), edgeCol);
            spriteBatch.Draw(pixel, new Rectangle(0, height - border, width, border), edgeCol);
            spriteBatch.Draw(pixel, new Rectangle(0, border, border, height - border * 2), edgeCol);
            spriteBatch.Draw(pixel, new Rectangle(width - border, border, border, height - border * 2), edgeCol);
        }
    }

    private void DrawRoundStatus()
    {
        const int panelWidth = 320;
        int panelX = (GraphicsDevice.Viewport.Width - panelWidth) / 2;
        DrawPanel(new Rectangle(panelX, 18, panelWidth, 52), Rgba(8, 18, 30, 224));
        DrawMenuText($"PTS {score:00000}", panelX + 16, 28, Rgb(236, 244, 248), 2);

        int seconds = (int)MathF.Ceiling(roundTimeRemaining);
        Color timeColor = roundTimeRemaining <= 15f
            ? Rgb(255, 104, 84)
            : roundTimeRemaining <= 30f
                ? Rgb(255, 190, 96)
                : Rgb(160, 235, 251);
        DrawMenuText($"{seconds / 60}:{seconds % 60:00}",
            panelX + panelWidth - 76, 28, timeColor, 2);
        DrawText("PUNTOS", panelX + 16, 54, Rgb(133, 170, 190));
        DrawText("TIEMPO", panelX + panelWidth - 70, 54, Rgb(133, 170, 190));
    }

    private void DrawFlightInstrument()
    {
        int panelX = 24;
        int panelY = 168;
        DrawPanel(new Rectangle(panelX, panelY, 300, 146), Rgba(8, 18, 30, 218));
        DrawText("ACTITUD", panelX + 12, panelY + 9, Rgb(124, 224, 255));

        int centerX = panelX + 76;
        int centerY = panelY + 80;
        const float radius = 46f;
        DrawRadarRing(centerX, centerY, radius, 40, Rgba(69, 118, 138, 170));

        float bank = -player.Roll;
        Vector2 horizonDirection = new(MathF.Cos(bank), MathF.Sin(bank));
        Vector2 ladderDirection = new(-horizonDirection.Y, horizonDirection.X);
        float pitchOffset = MathHelper.Clamp(player.Pitch * 70f, -32f, 32f);
        float horizonLength = MathF.Sqrt(
            Math.Max(0f, radius * radius - pitchOffset * pitchOffset)) - 3f;
        Vector2 horizonCenter = new(centerX, centerY + pitchOffset);

        DrawRadarLine(horizonCenter - horizonDirection * horizonLength,
            horizonCenter + horizonDirection * horizonLength, Rgb(156, 236, 255), 2f);

        Color rungColor = Rgba(112, 190, 210, 210);
        for (int step = -2; step <= 2; step++)
        {
            if (step == 0)
                continue;

            float stepOffset = step * 15f;
            float rungDistance = pitchOffset + stepOffset;
            float available = radius * radius - rungDistance * rungDistance;
            if (available <= 16f)
                continue;

            float halfWidth = MathF.Min(step % 2 == 0 ? 13f : 8f,
                MathF.Sqrt(available) - 2f);
            Vector2 rungCenter = horizonCenter + ladderDirection * stepOffset;
            DrawRadarLine(rungCenter - horizonDirection * halfWidth,
                rungCenter + horizonDirection * halfWidth, rungColor);
        }

        DrawRadarLine(new Vector2(centerX - 11f, centerY),
            new Vector2(centerX - 4f, centerY), Rgb(255, 190, 96), 2f);
        DrawRadarLine(new Vector2(centerX + 4f, centerY),
            new Vector2(centerX + 11f, centerY), Rgb(255, 190, 96), 2f);
        spriteBatch.Draw(pixel, new Rectangle(centerX - 1, centerY - 1, 3, 3),
            Rgb(255, 221, 150));

        Vector2 bankTick = new(
            centerX + MathF.Sin(player.Roll) * radius,
            centerY - MathF.Cos(player.Roll) * radius);
        spriteBatch.Draw(pixel,
            new Rectangle((int)bankTick.X - 2, (int)bankTick.Y - 2, 5, 5),
            Rgb(255, 190, 96));

        int heading = (int)((MathHelper.ToDegrees(player.Yaw) % 360f + 360f) % 360f);
        int bankDegrees = (int)MathF.Round(MathHelper.ToDegrees(-player.Roll));
        int verticalSpeed = (int)MathF.Round(player.Velocity.Y * 3.6f);
        DrawText($"ALT {player.Position.Y:0000}M", panelX + 144, panelY + 32,
            Rgb(188, 231, 244));
        DrawText($"HDG {heading:000}", panelX + 144, panelY + 50, Rgb(188, 231, 244));
        DrawText($"BANK {bankDegrees:+00;-00;00}", panelX + 144, panelY + 68,
            Math.Abs(bankDegrees) > 60 ? Rgb(255, 178, 92) : Rgb(146, 208, 226));
        DrawText($"V/S {verticalSpeed:+000;-000;000}", panelX + 144, panelY + 86,
            Math.Abs(verticalSpeed) > 30 ? Rgb(255, 178, 92) : Rgb(146, 208, 226));
        DrawText("HORIZONTE", panelX + 144, panelY + 108, Rgb(107, 150, 168));
        DrawText(player.Alive ? "DATOS DE VUELO" : "SIN SEÑAL", panelX + 144, panelY + 122,
            player.Alive ? Rgb(107, 150, 168) : Rgb(255, 104, 84));
    }

    private void DrawMissileRadar()
    {
        const float range = 900f;
        const float radius = 65f;
        int panelX = Math.Max(8, GraphicsDevice.Viewport.Width - 190);
        int panelY = Math.Max(8, GraphicsDevice.Viewport.Height - 214);
        int centerX = panelX + 88;
        int centerY = panelY + 112;
        int inboundCount = missiles.Count(missile =>
            !missile.Owner.IsPlayer && missile.Target == player && missile.DecoyTarget is not { IsActive: true });

        DrawPanel(new Rectangle(panelX, panelY, 176, 190), Rgba(8, 18, 30, 218));
        Color alert = inboundCount > 0
            ? Rgb(255, 105, 83)
            : Rgb(124, 224, 255);
        DrawText($"AMENAZA {inboundCount:00}", panelX + 12, panelY + 10, alert);
        DrawRadarLine(new Vector2(panelX + 10, panelY + 23),
            new Vector2(panelX + 166, panelY + 23), Rgba(74, 112, 132, 190));

        Color grid = Rgba(75, 141, 156, 205);
        Color dimGrid = Rgba(53, 91, 107, 145);
        DrawRadarRing(centerX, centerY, radius, 48, grid);
        DrawRadarRing(centerX, centerY, radius * 0.66f, 36, dimGrid);
        DrawRadarRing(centerX, centerY, radius * 0.33f, 28, dimGrid);
        DrawRadarLine(new Vector2(centerX - radius, centerY),
            new Vector2(centerX + radius, centerY), dimGrid);
        DrawRadarLine(new Vector2(centerX, centerY - radius),
            new Vector2(centerX, centerY + radius), dimGrid);
        DrawText("PROA", centerX - 8, centerY - (int)radius - 9, Rgb(142, 218, 228));
        for (int tick = 0; tick < 8; tick++)
        {
            float angle = MathHelper.TwoPi * tick / 8f;
            Vector2 outward = new(MathF.Cos(angle), MathF.Sin(angle));
            Vector2 edge = new(centerX + outward.X * radius, centerY + outward.Y * radius);
            DrawRadarLine(edge - outward * 4f, edge, Rgb(108, 168, 180));
        }

        float sweepAngle = elapsed * 1.8f;
        Vector2 sweepEnd = new(
            centerX + MathF.Cos(sweepAngle) * radius,
            centerY + MathF.Sin(sweepAngle) * radius);
        DrawRadarLine(new Vector2(centerX, centerY), sweepEnd, Rgba(98, 255, 207, 220), 2f);

        Vector3 forward = Forward(player.Yaw, 0f);
        Vector3 right = new(MathF.Cos(player.Yaw), 0f, MathF.Sin(player.Yaw));
        foreach (GuidedMissile missile in missiles)
        {
            if (missile.Owner.IsPlayer || missile.Target != player || missile.DecoyTarget is { IsActive: true })
                continue;

            Vector3 offset = missile.Position - player.Position;
            float radarX = Vector3.Dot(offset, right);
            float radarY = Vector3.Dot(offset, forward);
            Vector2 blip = new(
                radarX / range * radius,
                -radarY / range * radius);
            float distance = blip.Length();
            if (distance > radius - 5f)
                blip *= (radius - 5f) / distance;

            Vector2 point = new(centerX + blip.X, centerY + blip.Y);
            Vector2 directionToCenter = new(centerX - point.X, centerY - point.Y);
            bool closeThreat = offset.LengthSquared() < 250f * 250f;
            float pulse = 0.5f + 0.5f * MathF.Sin(elapsed * 8f + missile.Age * 3f);
            Color blipColor = closeThreat
                ? Rgb(255, (byte)(70 + pulse * 80), 53)
                : Rgb(255, 112, 80);
            if (directionToCenter.LengthSquared() > 0.01f)
            {
                directionToCenter.Normalize();
                DrawRadarLine(point + directionToCenter * 4f,
                    point + directionToCenter * 11f, blipColor, 2f);
            }

            spriteBatch.Draw(pixel,
                new Rectangle((int)point.X - 5, (int)point.Y - 5, 10, 10),
                Rgba(255, 67, 52, (byte)(closeThreat ? 90 + pulse * 100 : 100)));
            spriteBatch.Draw(pixel,
                new Rectangle((int)point.X - 3, (int)point.Y - 3, 6, 6),
                blipColor);
            spriteBatch.Draw(pixel,
                new Rectangle((int)point.X - 1, (int)point.Y - 1, 2, 2),
                Rgb(255, 239, 191));
        }

        DrawRadarLine(new Vector2(centerX, centerY - 7),
            new Vector2(centerX - 5, centerY + 5), Rgb(151, 238, 255), 2f);
        DrawRadarLine(new Vector2(centerX - 5, centerY + 5),
            new Vector2(centerX + 5, centerY + 5), Rgb(151, 238, 255), 2f);
        DrawRadarLine(new Vector2(centerX + 5, centerY + 5),
            new Vector2(centerX, centerY - 7), Rgb(151, 238, 255), 2f);
        DrawText("RANGO 900", panelX + 48, panelY + 180, Rgb(156, 179, 194));
    }

    private void DrawRadarRing(int centerX, int centerY, float radius, int segments, Color color)
    {
        Vector2 previous = new(centerX + radius, centerY);
        for (int segment = 1; segment <= segments; segment++)
        {
            float angle = MathHelper.TwoPi * segment / segments;
            Vector2 next = new(centerX + MathF.Cos(angle) * radius,
                centerY + MathF.Sin(angle) * radius);
            DrawRadarLine(previous, next, color);
            previous = next;
        }
    }

    private void DrawRadarLine(Vector2 start, Vector2 end, Color color, float thickness = 1f)
    {
        Vector2 delta = end - start;
        float length = delta.Length();
        if (length <= 0.01f)
            return;

        spriteBatch.Draw(pixel, start, null, color, MathF.Atan2(delta.Y, delta.X),
            Vector2.Zero, new Vector2(length, thickness), SpriteEffects.None, 0f);
    }

    private void DrawEnemyCursors()
    {
        Viewport viewport = GraphicsDevice.Viewport;
        foreach (Aircraft enemy in aircraft)
        {
            if (enemy.IsPlayer || !enemy.Alive)
                continue;

            Vector3 screen = viewport.Project(
                enemy.Position + Vector3.Up * 5f, projection, view, Matrix.Identity);
            if (screen.Z < 0f || screen.Z > 1f
                || screen.X < 0 || screen.X >= viewport.Width
                || screen.Y < 0 || screen.Y >= viewport.Height)
                continue;

            int x = (int)screen.X;
            int y = (int)screen.Y;
            EnemyProfile profile = GetEnemyProfile(enemy.Role);
            bool isLocked = enemy == lockedTarget;
            Color color = isLocked ? Rgb(255, 190, 74) : profile.Color;
            DrawTargetCursor(x, y, isLocked ? 13 : 9, color);
            if (isLocked)
                DrawText($"LOCK {profile.Name}", x + 15, y - 3, color);
        }
    }

    private void DrawTargetCursor(int x, int y, int radius, Color color)
    {
        const int length = 6;
        spriteBatch.Draw(pixel, new Rectangle(x - radius, y - radius, length, 1), color);
        spriteBatch.Draw(pixel, new Rectangle(x - radius, y - radius, 1, length), color);
        spriteBatch.Draw(pixel, new Rectangle(x + radius - length, y - radius, length, 1), color);
        spriteBatch.Draw(pixel, new Rectangle(x + radius - 1, y - radius, 1, length), color);
        spriteBatch.Draw(pixel, new Rectangle(x - radius, y + radius - 1, length, 1), color);
        spriteBatch.Draw(pixel, new Rectangle(x - radius, y + radius - length, 1, length), color);
        spriteBatch.Draw(pixel, new Rectangle(x + radius - length, y + radius - 1, length, 1), color);
        spriteBatch.Draw(pixel, new Rectangle(x + radius - 1, y + radius - length, 1, length), color);
    }

    private void DrawReticle()
    {
        int x = GraphicsDevice.Viewport.Width / 2;
        int y = GraphicsDevice.Viewport.Height / 2;
        Color color = Rgb(170, 230, 245);
        spriteBatch.Draw(pixel, new Rectangle(x - 9, y, 6, 1), color);
        spriteBatch.Draw(pixel, new Rectangle(x + 4, y, 6, 1), color);
        spriteBatch.Draw(pixel, new Rectangle(x, y - 9, 1, 6), color);
        spriteBatch.Draw(pixel, new Rectangle(x, y + 4, 1, 6), color);
    }

    private void DrawPanel(Rectangle bounds, Color color)
    {
        spriteBatch.Draw(pixel, bounds, color);
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, bounds.Width, 1),
            Rgba(77, 116, 139, 230));
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - 1, bounds.Width, 1),
            Rgba(24, 50, 66, 210));
        Color accent = Rgba(96, 205, 233, 120);
        const int arm = 14;
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, arm, 1), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, 1, arm), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.Right - arm, bounds.Y, arm, 1), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.Right - 1, bounds.Y, 1, arm), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - 1, arm, 1), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom - arm, 1, arm), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.Right - arm, bounds.Bottom - 1, arm, 1), accent);
        spriteBatch.Draw(pixel, new Rectangle(bounds.Right - 1, bounds.Bottom - arm, 1, arm),
            accent);
    }

    private void DrawBar(Rectangle bounds, float amount, Color color)
    {
        spriteBatch.Draw(pixel, bounds, Rgb(31, 43, 55));
        int fill = (int)(bounds.Width * MathHelper.Clamp(amount, 0, 1));
        if (fill > 0)
        {
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, fill, bounds.Height), color);
            spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Y, fill, 1),
                Color.Lerp(color, Color.White, 0.42f));
            if (fill < bounds.Width)
                spriteBatch.Draw(pixel, new Rectangle(bounds.X + fill, bounds.Y - 1, 1,
                    bounds.Height + 2), Rgba(214, 240, 248, 170));
        }
        spriteBatch.Draw(pixel, new Rectangle(bounds.X, bounds.Bottom, bounds.Width, 1),
            Rgba(12, 20, 28, 180));
    }

    private void DrawText(string text, int x, int y, Color color)
    {
        DrawMenuText(text, x, y, color, 1);
    }

    private void DrawMenuText(string text, int x, int y, Color color, int scale)
    {
        foreach (char character in text)
        {
            string[] glyph = Glyph(character);
            for (int row = 0; row < glyph.Length; row++)
            for (int column = 0; column < glyph[row].Length; column++)
                if (glyph[row][column] == '1')
                    spriteBatch.Draw(pixel, new Rectangle(x + column * scale, y + row * scale,
                        scale, scale), color);
            x += 6 * scale;
        }
    }

    private static readonly string[] EmptyGlyph = { "00000", "00000", "00000", "00000", "00000", "00000", "00000" };
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['A'] = new[] { "01110", "10001", "10001", "11111", "10001", "10001", "10001" },
        ['B'] = new[] { "11110", "10001", "10001", "11110", "10001", "10001", "11110" },
        ['C'] = new[] { "01111", "10000", "10000", "10000", "10000", "10000", "01111" },
        ['D'] = new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" },
        ['E'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" },
        ['F'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "10000" },
        ['G'] = new[] { "01111", "10000", "10000", "10111", "10001", "10001", "01111" },
        ['H'] = new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" },
        ['I'] = new[] { "11111", "00100", "00100", "00100", "00100", "00100", "11111" },
        ['J'] = new[] { "00111", "00010", "00010", "00010", "10010", "10010", "01100" },
        ['K'] = new[] { "10001", "10010", "10100", "11000", "10100", "10010", "10001" },
        ['L'] = new[] { "10000", "10000", "10000", "10000", "10000", "10000", "11111" },
        ['M'] = new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" },
        ['N'] = new[] { "10001", "11001", "10101", "10011", "10001", "10001", "10001" },
        ['Ñ'] = new[] { "01110", "00000", "10001", "11001", "10101", "10011", "10001" },
        ['Á'] = new[] { "00110", "01110", "10001", "11111", "10001", "10001", "10001" },
        ['É'] = new[] { "00110", "11111", "10000", "11110", "10000", "10000", "11111" },
        ['Í'] = new[] { "00110", "01110", "00100", "00100", "00100", "00100", "01110" },
        ['Ó'] = new[] { "00110", "01110", "10001", "10001", "10001", "10001", "01110" },
        ['Ú'] = new[] { "00110", "10001", "10001", "10001", "10001", "10001", "01110" },
        ['¡'] = new[] { "00100", "00000", "00100", "00100", "00100", "00100", "00100" },
        ['¿'] = new[] { "00100", "00000", "00100", "01000", "10000", "10001", "01110" },
        ['O'] = new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" },
        ['P'] = new[] { "11110", "10001", "10001", "11110", "10000", "10000", "10000" },
        ['Q'] = new[] { "01110", "10001", "10001", "10001", "10101", "10010", "01101" },
        ['R'] = new[] { "11110", "10001", "10001", "11110", "10100", "10010", "10001" },
        ['S'] = new[] { "01111", "10000", "10000", "01110", "00001", "00001", "11110" },
        ['T'] = new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" },
        ['U'] = new[] { "10001", "10001", "10001", "10001", "10001", "10001", "01110" },
        ['V'] = new[] { "10001", "10001", "10001", "10001", "10001", "01010", "00100" },
        ['W'] = new[] { "10001", "10001", "10001", "10101", "10101", "10101", "01010" },
        ['X'] = new[] { "10001", "10001", "01010", "00100", "01010", "10001", "10001" },
        ['Y'] = new[] { "10001", "10001", "01010", "00100", "00100", "00100", "00100" },
        ['Z'] = new[] { "11111", "00001", "00010", "00100", "01000", "10000", "11111" },
        ['0'] = new[] { "01110", "10001", "10011", "10101", "11001", "10001", "01110" },
        ['1'] = new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },
        ['2'] = new[] { "01110", "10001", "00001", "00010", "00100", "01000", "11111" },
        ['3'] = new[] { "11110", "00001", "00001", "01110", "00001", "00001", "11110" },
        ['4'] = new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },
        ['5'] = new[] { "11111", "10000", "10000", "11110", "00001", "00001", "11110" },
        ['6'] = new[] { "01110", "10000", "10000", "11110", "10001", "10001", "01110" },
        ['7'] = new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },
        ['8'] = new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },
        ['9'] = new[] { "01110", "10001", "10001", "01111", "00001", "00001", "01110" },
        ['.'] = new[] { "00000", "00000", "00000", "00000", "00000", "01100", "01100" },
        [','] = new[] { "00000", "00000", "00000", "00000", "00110", "00110", "01000" },
        [':'] = new[] { "00000", "00110", "00110", "00000", "00110", "00110", "00000" },
        [';'] = new[] { "00000", "00110", "00110", "00000", "00110", "00110", "01000" },
        ['/'] = new[] { "00001", "00010", "00010", "00100", "01000", "01000", "10000" },
        ['\\'] = new[] { "10000", "01000", "01000", "00100", "00010", "00010", "00001" },
        ['-'] = new[] { "00000", "00000", "00000", "11111", "00000", "00000", "00000" },
        ['+'] = new[] { "00000", "00100", "00100", "11111", "00100", "00100", "00000" },
        ['%'] = new[] { "11001", "11010", "00100", "00100", "01000", "01011", "10011" },
        ['('] = new[] { "00010", "00100", "01000", "01000", "01000", "00100", "00010" },
        [')'] = new[] { "01000", "00100", "00010", "00010", "00010", "00100", "01000" },
        ['['] = new[] { "01110", "01000", "01000", "01000", "01000", "01000", "01110" },
        [']'] = new[] { "01110", "00010", "00010", "00010", "00010", "00010", "01110" },
        ['!'] = new[] { "00100", "00100", "00100", "00100", "00100", "00000", "00100" },
        ['?'] = new[] { "01110", "10001", "00001", "00010", "00100", "00000", "00100" },
        ['='] = new[] { "00000", "00000", "11111", "00000", "11111", "00000", "00000" },
        ['<'] = new[] { "00010", "00100", "01000", "10000", "01000", "00100", "00010" },
        ['>'] = new[] { "01000", "00100", "00010", "00001", "00010", "00100", "01000" },
        ['*'] = new[] { "00000", "10101", "01110", "11111", "01110", "10101", "00000" },
        ['#'] = new[] { "01010", "01010", "11111", "01010", "11111", "01010", "01010" },
        ['\''] = new[] { "00100", "00100", "00000", "00000", "00000", "00000", "00000" },
        ['"'] = new[] { "01010", "01010", "00000", "00000", "00000", "00000", "00000" },
    };

    private static string[] Glyph(char character) =>
        Glyphs.TryGetValue(character, out string[]? glyph) ? glyph : EmptyGlyph;

    private void DrawTriangles(List<VertexPositionColor> vertices)
    {
        if (vertices.Count == 0)
            return;
        VertexPositionColor[] data = CopyToScratch(vertices);
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(PrimitiveType.TriangleList, data, 0, vertices.Count / 3);
        }
    }

    private static void AddBeam(List<VertexPositionColor> vertices, Vector3 tail, Vector3 head, Vector3 side, float width, Color color)
    {
        AddQuad(vertices, tail - side * width, head - side * width * 0.4f,
            head + side * width * 0.4f, tail + side * width, color);
    }

    /// <summary>
    /// Streak that fades to fully transparent at the tail, so tracers and sparks
    /// read as a soft glow instead of a rectangle with hard ends.
    /// </summary>
    private static void AddSoftBeam(
        List<VertexPositionColor> vertices,
        Vector3 tail,
        Vector3 head,
        Vector3 side,
        float tailWidth,
        float headWidth,
        Color headColor,
        Color tailColor)
    {
        AddColoredQuad(vertices,
            tail - side * tailWidth,
            head - side * headWidth,
            head + side * headWidth,
            tail + side * tailWidth,
            tailColor, headColor, headColor, tailColor);
    }

    /// <summary>
    /// Round radial glow built from two concentric rings: bright core fading to
    /// zero at the rim. Used for flares and hot projectile heads.
    /// </summary>
    private static void AddGlowDisc(
        List<VertexPositionColor> vertices,
        Vector3 center,
        Vector3 right,
        Vector3 up,
        float width,
        float height,
        Color core,
        Color edge,
        int segments = 18)
    {
        Color mid = new(core.R, core.G, core.B, (byte)(core.A * 0.55f));
        float midWidth = width * 0.5f;
        float midHeight = height * 0.5f;
        for (int segment = 0; segment < segments; segment++)
        {
            float angle0 = MathHelper.TwoPi * segment / segments;
            float angle1 = MathHelper.TwoPi * (segment + 1f) / segments;
            float cos0 = MathF.Cos(angle0);
            float sin0 = MathF.Sin(angle0);
            float cos1 = MathF.Cos(angle1);
            float sin1 = MathF.Sin(angle1);
            Vector3 inner0 = center + right * (cos0 * midWidth) + up * (sin0 * midHeight);
            Vector3 inner1 = center + right * (cos1 * midWidth) + up * (sin1 * midHeight);
            Vector3 outer0 = center + right * (cos0 * width) + up * (sin0 * height);
            Vector3 outer1 = center + right * (cos1 * width) + up * (sin1 * height);

            vertices.Add(new VertexPositionColor(center, core));
            vertices.Add(new VertexPositionColor(inner1, mid));
            vertices.Add(new VertexPositionColor(inner0, mid));

            AddColoredQuad(vertices, inner0, inner1, outer1, outer0,
                mid, mid, edge, edge);
        }
    }

    private static void AddQuad(List<VertexPositionColor> vertices, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
    {
        vertices.Add(new VertexPositionColor(a, color));
        vertices.Add(new VertexPositionColor(b, color));
        vertices.Add(new VertexPositionColor(c, color));
        vertices.Add(new VertexPositionColor(a, color));
        vertices.Add(new VertexPositionColor(c, color));
        vertices.Add(new VertexPositionColor(d, color));
    }

    private static void AddTriangle(
        List<VertexPositionColor> vertices, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        vertices.Add(new VertexPositionColor(a, color));
        vertices.Add(new VertexPositionColor(b, color));
        vertices.Add(new VertexPositionColor(c, color));
    }

    private static void AddColoredQuad(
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

    private static void AddLine(List<VertexPositionColor> vertices, Vector3 a, Vector3 b, Color color)
    {
        AddQuad(vertices, a, b, b + Vector3.Up * 0.05f, a + Vector3.Up * 0.05f, color);
    }

    private static Vector3 Forward(float yaw, float pitch) => new(
        MathF.Sin(yaw) * MathF.Cos(pitch),
        MathF.Sin(pitch),
        -MathF.Cos(yaw) * MathF.Cos(pitch));

    private static Vector3 ShipUp(float yaw, float pitch, float roll)
    {
        Vector3 forward = Forward(yaw, pitch);
        Vector3 right = new(MathF.Cos(yaw), 0f, MathF.Sin(yaw));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
        return up * MathF.Cos(roll) - right * MathF.Sin(roll);
    }

    private bool TryGetAircraftHitFraction(Vector3 start, Vector3 end, Aircraft ship, out float fraction)
    {
        Vector3 forward = Forward(ship.Yaw, ship.Pitch);
        Vector3 up = ShipUp(ship.Yaw, ship.Pitch, ship.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        Vector3 localStart = ToShipLocal(start - ship.Position, right, up, forward);
        Vector3 localEnd = ToShipLocal(end - ship.Position, right, up, forward);
        Vector3 direction = localEnd - localStart;

        float minX, maxX, minY, maxY, minZ, maxZ;
        if (ship.IsBoss)
        {
            float scale = CurrentMission.BossScale;
            float pad = 3.2f;
            if (CurrentMission.Number == 1)
            {
                minX = -6.8f * scale - pad; maxX = 6.8f * scale + pad;
                minY = -2.2f * scale - pad; maxY = 2.6f * scale + pad;
                minZ = -7.2f * scale - pad; maxZ = 7.6f * scale + pad;
            }
            else if (CurrentMission.Number == 2)
            {
                minX = -7.4f * scale - pad; maxX = 7.4f * scale + pad;
                minY = -2.8f * scale - pad; maxY = 3.4f * scale + pad;
                minZ = -7.4f * scale - pad; maxZ = 7.8f * scale + pad;
            }
            else
            {
                minX = -8.0f * scale - pad; maxX = 8.0f * scale + pad;
                minY = -4.2f * scale - pad; maxY = 4.2f * scale + pad;
                minZ = -8.0f * scale - pad; maxZ = 8.0f * scale + pad;
            }
        }
        else
        {
            float scale = ship.IsPlayer ? 1f : GetEnemyProfile(ship.Role).Scale;
            float padding = 0.85f;
            minX = -5.15f * scale - padding;
            maxX = 5.15f * scale + padding;
            minY = -0.75f * scale - padding;
            maxY = 1.55f * scale + padding;
            minZ = -5.45f * scale - padding;
            maxZ = 4.2f * scale + padding;
        }
        float near = 0;
        float far = 1;

        bool intersects = ClipAxis(localStart.X, direction.X, minX, maxX, ref near, ref far)
            && ClipAxis(localStart.Y, direction.Y, minY, maxY, ref near, ref far)
            && ClipAxis(localStart.Z, direction.Z, minZ, maxZ, ref near, ref far);
        fraction = intersects ? near : float.MaxValue;
        return intersects;
    }

    private static Vector3 ToShipLocal(Vector3 point, Vector3 right, Vector3 up, Vector3 forward) =>
        new(Vector3.Dot(point, right), Vector3.Dot(point, up), -Vector3.Dot(point, forward));

    private static bool ClipAxis(
        float origin,
        float direction,
        float minimum,
        float maximum,
        ref float near,
        ref float far)
    {
        if (Math.Abs(direction) < 0.0001f)
            return origin >= minimum && origin <= maximum;

        float first = (minimum - origin) / direction;
        float second = (maximum - origin) / direction;
        if (first > second)
            (first, second) = (second, first);
        near = Math.Max(near, first);
        far = Math.Min(far, second);
        return near <= far;
    }

    private static float LerpAngle(float current, float target, float amount) =>
        current + MathHelper.WrapAngle(target - current) * amount;

    private int PlayerLevel
    {
        get
        {
            int level = 1;
            while (level < int.MaxValue)
            {
                int currentRequirement = ExperienceRequiredForLevel(level);
                int nextRequirement = ExperienceRequiredForLevel(level + 1);
                if (nextRequirement <= currentRequirement || experience < nextRequirement)
                    break;
                level++;
            }
            return level;
        }
    }

    private static int ExperienceRequiredForLevel(int level)
    {
        if (level <= 1)
            return 0;
        if (level <= LevelThresholds.Length)
            return LevelThresholds[level - 1];

        long requirement = LevelThresholds[^1];
        long increment = 750;
        for (int currentLevel = LevelThresholds.Length; currentLevel < level; currentLevel++)
        {
            requirement += increment;
            increment += 175;
            if (requirement >= int.MaxValue)
                return int.MaxValue;
        }
        return (int)requirement;
    }
}
