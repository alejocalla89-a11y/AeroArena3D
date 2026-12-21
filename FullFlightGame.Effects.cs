using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private void DrawAircraft()
    {
        RasterizerState prevRasterizer = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        ConfigureAircraftEffect();
        foreach (Aircraft ship in aircraft)
        {
            if (!ship.Alive)
                continue;
            if (IsOnline && !ship.IsPlayer && !ship.IsBoss && IsRemoteProxy(ship))
                continue;
            float scale = ship.IsPlayer
                ? 1f
                : ship.IsBoss
                    ? CurrentMission.BossScale
                    : GetEnemyProfile(ship.Role).Scale;
            float visibilityRadius = ship.IsPlayer ? 11f : (ship.IsBoss ? 15f * scale : 8f * scale + 2f);
            if (cameraFrustum.Contains(new BoundingSphere(ship.Position, visibilityRadius))
                == ContainmentType.Disjoint)
                continue;

            GetAircraftVisualOrientation(ship, out Vector3 forward, out Vector3 up);
            bool isSmallBot = !ship.IsPlayer && !ship.IsBoss;
            Matrix world = Matrix.CreateScale(scale)
                * (isSmallBot ? Matrix.Identity : Matrix.CreateRotationY(MathHelper.Pi))
                * Matrix.CreateWorld(Vector3.Zero, forward, up);
            world.Translation = ship.Position;
            aircraftEffect.Parameters["World"].SetValue(world);
            aircraftEffect.Parameters["WorldInverseTranspose"].SetValue(
                Matrix.Transpose(Matrix.Invert(world)));
            ShipMesh model = ship.IsPlayer
                ? playerModel
                : ship.IsBoss
                    ? (bossModels[Math.Clamp(campaignMissionIndex, 0, bossModels.Length - 1)] ?? enemyModel)
                    : enemyModel;
            GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;
            foreach (EffectPass pass in aircraftEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                model.Draw(GraphicsDevice);
            }
        }
        GraphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
        GraphicsDevice.RasterizerState = prevRasterizer;
    }

    private void DrawSkyCarrierAnimations()
    {
        var carriers = CityBattlefield.GetCarrierVisuals();
        List<VertexPositionColor> solidVertices = dynamicVertices;
        List<VertexPositionColor> glowVertices = dynamicVerticesB;
        solidVertices.Clear();
        glowVertices.Clear();

        Color bladeLight = Rgb(186, 198, 210);
        Color bladeDark = Rgb(108, 122, 136);
        Color radarArm = Rgb(176, 190, 204);

        for (int ci = 0; ci < carriers.Count; ci++)
        {
            CityBattlefield.CarrierVisual carrier = carriers[ci];
            if (cameraFrustum.Contains(new BoundingSphere(carrier.Center, 165f))
                == ContainmentType.Disjoint)
                continue;

            Vector3 c = carrier.Center;
            Vector3 f = carrier.Forward;
            Vector3 r = carrier.Right;
            Vector3 u = Vector3.Up;
            Color accent = carrier.Accent;
            Color coreWhite = Color.Lerp(accent, Color.White, 0.65f);

            Vector3 Local(float lx, float ly, float lz) => c + r * lx + u * ly + f * lz;

            // Camera-facing basis for glowing strobe/runway discs
            Vector3 toCam = cameraPosition - c;
            if (toCam.LengthSquared() < 0.001f) toCam = Vector3.UnitZ;
            else toCam.Normalize();
            Vector3 camR = Vector3.Cross(u, toCam);
            if (camR.LengthSquared() < 0.001f) camR = r;
            else camR.Normalize();
            Vector3 camU = Vector3.Normalize(Vector3.Cross(toCam, camR));

            // 1. Rotating Radar Dish atop the Command Island Mast
            float radarAngle = elapsed * 2.3f + ci * 1.1f;
            Vector3 mastTop = Local(36.8f, 40.8f, -29f);
            Vector3 radAxis = r * MathF.Cos(radarAngle) + f * MathF.Sin(radarAngle);
            Vector3 radSide = r * -MathF.Sin(radarAngle) + f * MathF.Cos(radarAngle);
            AddBeam(solidVertices, mastTop - radAxis * 8.2f, mastTop + radAxis * 8.2f, u, 1.05f, radarArm);
            AddBeam(solidVertices, mastTop - radAxis * 7.8f + radSide * 0.45f,
                mastTop + radAxis * 7.8f + radSide * 0.45f, u, 0.55f, accent);

            // Blinking red/white aviation mast strobe
            float mastBlink = MathF.Pow(0.5f + 0.5f * MathF.Sin(elapsed * 5.8f + ci * 1.4f), 4f);
            if (mastBlink > 0.12f)
            {
                AddGlowDisc(glowVertices, mastTop + u * 2.2f, camR, camU,
                    1.6f + mastBlink * 2.4f, 1.6f + mastBlink * 2.4f,
                    Rgba(255, 78, 62, (byte)(240f * mastBlink)), new Color(255, 60, 40, 0), 8);
            }

            // 2. Spinning VTOL Turbine Fan Blades + Pulsing Downward Plasma Antigrav Plumes
            float pulse = 0.85f + 0.15f * MathF.Sin(elapsed * 18f + ci * 1.7f);
            foreach (float sideSign in new[] { -1f, 1f })
            foreach (float zOff in new[] { -54f, 46f })
            {
                Vector3 podCenter = Local(sideSign * 49f, -6.0f, zOff);
                float spinDir = sideSign * (zOff > 0f ? 1f : -1f);
                float baseSpin = elapsed * 11.5f * spinDir + ci * 0.9f;

                // 8 wide pitched titanium turbine fan blades spinning above the solid intake floor
                const int bladeCount = 8;
                for (int b = 0; b < bladeCount; b++)
                {
                    float a = baseSpin + MathHelper.TwoPi * b / bladeCount;
                    Vector3 bDir = r * MathF.Cos(a) + f * MathF.Sin(a);
                    Vector3 bChord = r * -MathF.Sin(a) + f * MathF.Cos(a);
                    Vector3 root = podCenter + bDir * 3.8f + u * 2.1f;
                    Vector3 tip = podCenter + bDir * 12.1f + u * 2.1f;
                    Vector3 twist = bChord * 2.15f + u * 0.65f * spinDir;
                    AddColoredQuad(solidVertices,
                        root - twist * 0.65f, root + twist * 0.65f,
                        tip + twist, tip - twist,
                        bladeDark, bladeLight, bladeLight, bladeDark);
                }

                // Glowing additive downward VTOL plasma exhaust plume + pulsing shock ring
                Vector3 nozzlePos = podCenter - u * 5.2f;
                float plumeLen = 19f + 4.5f * pulse;
                ShipMesh.AddFlameShell(glowVertices, nozzlePos, -u, r, f,
                    plumeLen, 8.8f * pulse,
                    new Color(accent.R, accent.G, accent.B, (byte)115),
                    elapsed * 1.4f + ci + zOff * 0.01f, 10, 4);
                ShipMesh.AddFlameShell(glowVertices, nozzlePos, -u, r, f,
                    plumeLen * 0.62f, 4.6f * pulse,
                    new Color(coreWhite.R, coreWhite.G, coreWhite.B, (byte)195),
                    elapsed * 1.9f + ci, 14, 5);

                // Animated downward plasma pulse ring descending smoothly
                float ringPhase = (elapsed * 1.6f + ci * 0.25f + (zOff > 0 ? 0.5f : 0f)) % 1f;
                Vector3 ringPos = nozzlePos - u * (2.5f + ringPhase * 15f);
                byte ringAlpha = (byte)(145f * (1f - ringPhase));
                AddCrashRing(glowVertices, ringPos, r, f,
                    MathHelper.Lerp(9.5f, 5.2f, ringPhase), 1.4f,
                    Rgba(coreWhite.R, coreWhite.G, coreWhite.B, ringAlpha));
            }

            // 3. Dual Rear Main Cruise Thruster Glow Plumes
            foreach (float s in new[] { -1f, 1f })
            {
                Vector3 rearNozzle = Local(s * 16f, -10.5f, -114.5f);
                ShipMesh.AddFlameShell(glowVertices, rearNozzle, -f, r, u,
                    16f + 4f * pulse, 4.8f * pulse,
                    new Color(accent.R, accent.G, accent.B, (byte)145),
                    elapsed * 1.5f + s, 14, 5);
                ShipMesh.AddFlameShell(glowVertices, rearNozzle, -f, r, u,
                    9.5f + 2f * pulse, 2.4f * pulse,
                    new Color(coreWhite.R, coreWhite.G, coreWhite.B, (byte)220),
                    elapsed * 2.0f + s, 14, 5);
            }

            // 4. Sequential Animated Launch-Deck Chase Lights (racing stern -> bow!)
            const int lightPairs = 10;
            float chaseWave = (elapsed * 2.2f + ci * 0.35f) % 1f;
            for (int lp = 0; lp < lightPairs; lp++)
            {
                float norm = lp / (float)(lightPairs - 1);
                float distToWave = MathF.Abs(((norm - chaseWave + 1.5f) % 1f) - 0.5f);
                float bright = MathHelper.Clamp(1f - distToWave * 6.5f, 0.14f, 1f);
                float lz = MathHelper.Lerp(-46f, 92f, norm);
                byte a = (byte)(235f * bright);
                float sz = 1.25f + bright * 1.35f;
                foreach (float sx in new[] { -16.2f, 16.2f })
                {
                    Vector3 lightPos = Local(sx, 0.55f, lz);
                    AddGlowDisc(glowVertices, lightPos, camR, camU, sz, sz,
                        Rgba(coreWhite.R, coreWhite.G, coreWhite.B, a),
                        Rgba(accent.R, accent.G, accent.B, 0), 8);
                }
            }

            // Bow corner navigation beacons (red port, green starboard)
            AddGlowDisc(glowVertices, Local(-20f, 0.4f, 114f), camR, camU, 2.1f, 2.1f,
                Rgba(255, 66, 52, 220), new Color(255, 50, 40, 0), 8);
            AddGlowDisc(glowVertices, Local(20f, 0.4f, 114f), camR, camU, 2.1f, 2.1f,
                Rgba(74, 255, 138, 220), new Color(50, 235, 110, 0), 8);
        }

        RasterizerState prevRast = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        DrawTriangles(solidVertices);
        GraphicsDevice.RasterizerState = prevRast;
        DrawAdditiveTriangles(glowVertices);
    }

    private static readonly Vector3[] DroneRotorOffsets =
    {
        new(-0.94f, 0, -0.94f),
        new(0.94f, 0, -0.94f),
        new(-0.94f, 0, 0.94f),
        new(0.94f, 0, 0.94f)
    };

    private void EnsureDroneBodyBuffer()
    {
        if (droneBodyBuffer is not null && droneBufferDesign == aircraftDesignSelection)
            return;

        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        var vertices = new List<VertexPositionColor>(512);
        AddEscortDroneBody(vertices, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            0.72f, design.Armor, design.Accent);
        droneBodyBuffer?.Dispose();
        droneBodyVertexCount = vertices.Count;
        droneBodyBuffer = CreateVertexBuffer(vertices.ToArray());
        droneBufferDesign = aircraftDesignSelection;
    }

    private void DrawEscortDrones(Vector3 origin, Vector3 right, Vector3 up, Vector3 forward)
    {
        EnsureDroneBodyBuffer();
        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        Color light = Color.Lerp(design.Armor, Color.White, 0.35f);
        Matrix basis = new(
            right.X, right.Y, right.Z, 0f,
            up.X, up.Y, up.Z, 0f,
            forward.X, forward.Y, forward.Z, 0f,
            0f, 0f, 0f, 1f);

        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(droneBodyBuffer);
        foreach (EscortDrone drone in escortDrones)
        {
            basis.Translation = origin
                + right * drone.Position.X
                + up * drone.Position.Y
                + forward * drone.Position.Z;
            effect.World = basis;
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, droneBodyVertexCount / 3);
            }
        }
        GraphicsDevice.SetVertexBuffer(null);

        List<VertexPositionColor> blades = dynamicVertices;
        blades.Clear();
        const float scale = 0.72f;
        foreach (EscortDrone drone in escortDrones)
        {
            Vector3 center = origin
                + right * drone.Position.X
                + up * drone.Position.Y
                + forward * drone.Position.Z;
            foreach (Vector3 offset in DroneRotorOffsets)
            {
                Vector3 rotorCenter = center + (right * offset.X + up * 0.02f + forward * offset.Z) * scale;
                float spin = drone.RotorAngle + MathF.Atan2(offset.Z, offset.X);
                Vector3 bladeAxis = right * MathF.Cos(spin) + forward * MathF.Sin(spin);
                Vector3 bladeSide = right * -MathF.Sin(spin) + forward * MathF.Cos(spin);
                Vector3 bladeCenter = rotorCenter + up * (0.17f * scale);
                AddBeam(blades, bladeCenter - bladeAxis * (0.43f * scale),
                    bladeCenter + bladeAxis * (0.43f * scale),
                    bladeSide, 0.055f * scale, light);
                AddBeam(blades, bladeCenter - bladeSide * (0.34f * scale),
                    bladeCenter + bladeSide * (0.34f * scale),
                    bladeAxis, 0.045f * scale, design.Accent);
            }
        }
        DrawTriangles(blades);
    }

    private void DrawLobbyEscortDrones(Matrix previewWorld)
    {
        Vector3 right = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, previewWorld));
        Vector3 up = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, previewWorld));
        Vector3 forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, previewWorld));
        DrawEscortDrones(Vector3.Zero, right, up, forward);
    }

    private void DrawFlightEscortDrones()
    {
        if (!player.Alive)
            return;

        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        DrawEscortDrones(player.Position, right, up, forward);
    }

    private void UpdateEscortDrones(float delta)
    {
        float interpolation = 1f - MathF.Exp(-1.8f * delta);
        foreach (EscortDrone drone in escortDrones)
        {
            drone.TimeToRetarget -= delta;
            if (drone.TimeToRetarget <= 0f)
            {
                drone.Target = GetRandomEscortOffset();
                drone.TimeToRetarget = 1.2f + (float)random.NextDouble() * 2.4f;
            }

            drone.Position = Vector3.Lerp(drone.Position, drone.Target, interpolation);
            drone.RotorAngle = (drone.RotorAngle + drone.RotorSpeed * delta)
                % MathHelper.TwoPi;
        }
    }

    private Vector3 GetRandomEscortOffset()
    {
        float x;
        float z;
        do
        {
            x = (float)random.NextDouble() * 28f - 14f;
            z = (float)random.NextDouble() * 28f - 14f;
        }
        while (x * x + z * z < 100f);

        float y = 1.5f + (float)random.NextDouble() * 4f;
        return new Vector3(x, y, z);
    }

    private static void AddEscortDroneBody(
        List<VertexPositionColor> vertices,
        Vector3 center,
        Vector3 right,
        Vector3 up,
        Vector3 forward,
        float scale,
        Color armor,
        Color accent)
    {
        Vector3 Point(float x, float y, float z) =>
            center + (right * x + up * y + forward * z) * scale;

        Color dark = Color.Lerp(armor, Color.Black, 0.58f);
        Color light = Color.Lerp(armor, Color.White, 0.35f);
        Color lens = Color.Lerp(accent, Rgb(143, 239, 255), 0.35f);
        const int bodySegments = 10;
        const int bodyRings = 5;

        for (int ring = 0; ring < bodyRings; ring++)
        {
            float latitude0 = -MathHelper.PiOver2 + MathHelper.Pi * ring / bodyRings;
            float latitude1 = -MathHelper.PiOver2 + MathHelper.Pi * (ring + 1f) / bodyRings;
            for (int segment = 0; segment < bodySegments; segment++)
            {
                float longitude0 = MathHelper.TwoPi * segment / bodySegments;
                float longitude1 = MathHelper.TwoPi * (segment + 1f) / bodySegments;
                Vector3 SpherePoint(float latitude, float longitude) => Point(
                    MathF.Cos(latitude) * MathF.Cos(longitude) * 0.56f,
                    MathF.Sin(latitude) * 0.39f,
                    MathF.Cos(latitude) * MathF.Sin(longitude) * 0.56f);

                Vector3 a = SpherePoint(latitude0, longitude0);
                Vector3 b = SpherePoint(latitude0, longitude1);
                Vector3 c = SpherePoint(latitude1, longitude1);
                Vector3 d = SpherePoint(latitude1, longitude0);
                Color baseTone = ring == bodyRings - 1 ? light : armor;
                Vector3 droneSun = Vector3.Normalize(new Vector3(-0.45f, 0.72f, -0.52f));
                Color ShadeDrone(Vector3 p)
                {
                    Vector3 n = p - center;
                    if (n.LengthSquared() > 0.0001f) n.Normalize();
                    else n = up;
                    float diff = MathF.Max(0f, Vector3.Dot(n, droneSun));
                    float sky = n.Y * 0.5f + 0.5f;
                    float lit = (0.42f + sky * 0.28f) + diff * 0.58f;
                    return new Color(
                        (byte)Math.Clamp((int)(baseTone.R * lit), 0, 255),
                        (byte)Math.Clamp((int)(baseTone.G * lit), 0, 255),
                        (byte)Math.Clamp((int)(baseTone.B * lit), 0, 255));
                }
                AddColoredQuad(vertices, a, b, c, d,
                    ShadeDrone(a), ShadeDrone(b), ShadeDrone(c), ShadeDrone(d));
            }
        }

        AddBeam(vertices, Point(0, -0.02f, -0.28f), Point(0, -0.02f, 0.38f),
            up, 0.065f * scale, dark);
        AddBeam(vertices, Point(0, 0.22f, 0.12f), Point(0, 0.22f, 0.43f),
            right, 0.028f * scale, lens);
        AddBeam(vertices, Point(-0.15f, -0.12f, -0.38f),
            Point(0.15f, -0.12f, -0.38f), right, 0.045f * scale, accent);

        foreach (Vector3 offset in DroneRotorOffsets)
        {
            Vector3 rotorCenter = Point(offset.X, 0.02f, offset.Z);
            Vector3 armStart = Point(offset.X * 0.2f, 0, offset.Z * 0.2f);
            Vector3 armEnd = Point(offset.X * 0.88f, 0.02f, offset.Z * 0.88f);
            AddBeam(vertices, armStart, armEnd, up, 0.085f * scale, dark);
            AddBeam(vertices,
                rotorCenter - up * (0.13f * scale),
                rotorCenter + up * (0.13f * scale),
                right, 0.12f * scale, armor);
        }
    }

    private void DrawAircraftNavigationLights()
    {
        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();
        foreach (Aircraft ship in aircraft)
        {
            if (!ship.Alive)
                continue;
            float visibilityRadius = ship.IsPlayer ? 11f : 8f;
            if (cameraFrustum.Contains(new BoundingSphere(ship.Position, visibilityRadius))
                == ContainmentType.Disjoint)
                continue;

            GetAircraftVisualOrientation(ship, out Vector3 forward, out Vector3 up);
            Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
            Vector3 viewDirection = Vector3.Normalize(cameraPosition - ship.Position);
            Vector3 billboardRight = Vector3.Cross(up, viewDirection);
            if (billboardRight.LengthSquared() < 0.001f)
                billboardRight = right;
            else
                billboardRight.Normalize();
            Vector3 billboardUp = Vector3.Normalize(Vector3.Cross(viewDirection, billboardRight));
            float scale = ship.IsPlayer ? 1f : 0.72f;

            AddAircraftNavigationLight(vertices, ship.Position - right * (6.9f * scale)
                + up * (0.37f * scale), billboardRight, billboardUp,
                Rgb(255, 54, 46), 0.26f * scale);
            AddAircraftNavigationLight(vertices, ship.Position + right * (6.9f * scale)
                + up * (0.37f * scale), billboardRight, billboardUp,
                Rgb(74, 255, 131), 0.26f * scale);

            float beaconPulse = 0.45f + 0.55f * MathF.Abs(MathF.Sin(elapsed * 5.2f
                + ship.Position.X * 0.013f));
            Color beacon = new(255, 62, 42, (int)(100 + beaconPulse * 155));
            AddAircraftNavigationLight(vertices, ship.Position + up * (0.92f * scale)
                - forward * (2.65f * scale), billboardRight, billboardUp,
                beacon, 0.24f * scale);
        }

        DrawAdditiveTriangles(vertices);
    }

    private void GetAircraftVisualOrientation(
        Aircraft ship, out Vector3 forward, out Vector3 up)
    {
        forward = Forward(ship.Yaw, ship.Pitch);
        up = ShipUp(ship.Yaw, ship.Pitch, ship.Roll);
    }

    private static void AddAircraftNavigationLight(
        List<VertexPositionColor> vertices,
        Vector3 position,
        Vector3 right,
        Vector3 up,
        Color color,
        float size)
    {
        const int segments = 12;
        Color coreColor = new(color.R, color.G, color.B, color.A);
        Color coreEdge = new(color.R, color.G, color.B, (byte)(color.A * 0.18f));
        Color transparent = new(color.R, color.G, color.B, (byte)0);

        for (int segment = 0; segment < segments; segment++)
        {
            float startAngle = MathHelper.TwoPi * segment / segments;
            float endAngle = MathHelper.TwoPi * (segment + 1f) / segments;
            Vector3 startDir = right * MathF.Cos(startAngle) + up * MathF.Sin(startAngle);
            Vector3 endDir = right * MathF.Cos(endAngle) + up * MathF.Sin(endAngle);
            Vector3 start = position + startDir * (size * 0.32f);
            Vector3 end = position + endDir * (size * 0.32f);
            AddColoredTriangle(vertices, position, start, end, coreColor, coreEdge, coreEdge);

            Vector3 outerStart = position + startDir * size;
            Vector3 outerEnd = position + endDir * size;
            AddColoredTriangle(vertices, start, outerStart, outerEnd,
                coreEdge, transparent, transparent);
            AddColoredTriangle(vertices, start, outerEnd, end,
                coreEdge, transparent, coreEdge);
        }
    }

    private static void AddColoredTriangle(
        List<VertexPositionColor> vertices,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Color colorA,
        Color colorB,
        Color colorC)
    {
        vertices.Add(new VertexPositionColor(a, colorA));
        vertices.Add(new VertexPositionColor(b, colorB));
        vertices.Add(new VertexPositionColor(c, colorC));
    }

    private void DrawCrashEffects()
    {
        if (crashEffects.Count == 0)
            return;

        List<VertexPositionColor> smokeVertices = dynamicVertices;
        List<VertexPositionColor> flameVertices = dynamicVerticesB;
        List<VertexPositionColor> sparkVertices = dynamicVerticesC;
        smokeVertices.Clear();
        flameVertices.Clear();
        sparkVertices.Clear();
        Vector3 towardCamera = Vector3.Normalize(cameraPosition - player.Position);
        Vector3 right = Vector3.Cross(Vector3.Up, towardCamera);
        if (right.LengthSquared() < 0.001f)
            right = Vector3.UnitX;
        else
            right.Normalize();
        Vector3 up = Vector3.Normalize(Vector3.Cross(towardCamera, right));

        foreach (CrashEffect crash in crashEffects)
        {
            float age = crash.Age;
            Vector3 center = crash.IsPlayer
                ? crash.Position + crash.Velocity * (age * 0.24f) + Vector3.Down * (age * age * 10.5f)
                : crash.Position + crash.Velocity * (age * 0.16f) + Vector3.Down * (age * age * 3f);

            if (age < (crash.IsPlayer ? 3.25f : 0.55f))
                DrawBurningAircraft(crash, center, age);

            // Continuous trailing smoke & fire stream behind spiraling player wreck
            if (crash.IsPlayer && age < 3.25f)
            {
                for (int tr = 0; tr < 12; tr++)
                {
                    float sampleAge = age - tr * 0.11f;
                    if (sampleAge < 0f) continue;
                    Vector3 trailPos = crash.Position + crash.Velocity * (sampleAge * 0.24f)
                        + Vector3.Down * (sampleAge * sampleAge * 10.5f);
                    float tFrac = tr / 12f;
                    float puffSize = 3.5f + tFrac * 15f;
                    byte smokeA = (byte)(150f * (1f - tFrac));
                    AddCrashBillboard(smokeVertices, trailPos, right, up,
                        puffSize, puffSize * 0.88f, Rgba(34, 32, 30, smokeA));
                    if (tr < 5)
                    {
                        float fSize = 4.2f + (5 - tr) * 1.1f;
                        byte flameA = (byte)(215f * (1f - tr / 5f));
                        AddCrashBillboard(flameVertices, trailPos, right, up,
                            fSize, fSize, Rgba(255, (byte)(110 + (5 - tr) * 24), 32, flameA));
                    }
                }
            }

            if (age < 0.42f)
            {
                float progress = age / 0.42f;
                float radius = 5f + progress * 54f;
                byte ringAlpha = (byte)(210f * (1f - progress));
                AddCrashRing(flameVertices, center, right, up, radius,
                    2.8f * (1f - progress * 0.72f), Rgba(255, 123, 44, ringAlpha));
                AddCrashRing(flameVertices, center + towardCamera * 0.04f, right, up,
                    radius * 0.76f, 1.35f * (1f - progress), Rgba(255, 226, 145, ringAlpha));
                if (age < 0.28f)
                {
                    float shockP = age / 0.28f;
                    byte shockAlpha = (byte)(180f * (1f - shockP) * (1f - shockP));
                    AddCrashRing(flameVertices, center + towardCamera * 0.08f, right, up,
                        8f + shockP * 76f, 3.2f * (1f - shockP * 0.6f),
                        Rgba(210, 240, 255, shockAlpha));
                }

                float coreRadius = 13f * (1f - progress) + 1f;
                byte coreAlpha = (byte)(245f * (1f - progress));
                AddCrashBillboard(flameVertices, center, right, up,
                    coreRadius * 0.78f, coreRadius, Rgba(255, 245, 204, coreAlpha));
                AddCrashBillboard(flameVertices, center, right, up,
                    coreRadius * 1.35f, coreRadius * 0.62f, Rgba(255, 141, 48, coreAlpha));
            }

            for (int spark = 0; spark < 18; spark++)
            {
                float seed = crash.Seed + spark * 23.71f;
                float start = 0.025f + CrashHash(seed + 2f) * 0.18f;
                float sparkAge = age - start;
                if (sparkAge < 0f || sparkAge > 0.82f)
                    continue;

                float progress = sparkAge / 0.82f;
                float azimuth = CrashHash(seed + 5f) * MathHelper.TwoPi;
                float vertical = CrashHash(seed + 8f) * 1.5f - 0.45f;
                Vector3 direction = new(
                    MathF.Cos(azimuth), vertical, MathF.Sin(azimuth));
                direction.Normalize();
                float travel = progress * (15f + CrashHash(seed + 11f) * 24f);
                Vector3 sparkPosition = center + direction * travel;
                Vector3 sparkSide = Vector3.Cross(direction, towardCamera);
                if (sparkSide.LengthSquared() < 0.001f)
                    sparkSide = right;
                else
                    sparkSide.Normalize();
                float length = 1.2f + (1f - progress) * 3f;
                byte sparkAlpha = (byte)(255f * (1f - progress));
                Color sparkColor = progress < 0.35f
                    ? Rgba(255, 237, 177, sparkAlpha)
                    : Rgba(255, (byte)(115 + CrashHash(seed + 14f) * 75f), 38, sparkAlpha);
                AddBeam(sparkVertices, sparkPosition - direction * length,
                    sparkPosition, sparkSide, 0.42f * (1f - progress * 0.45f), sparkColor);
            }

            for (int puff = 0; puff < 7; puff++)
            {
                float seed = crash.Seed + puff * 17.13f;
                float phase = CrashHash(seed) * 0.7f;
                float smokeAge = Math.Max(0f, age - 0.16f - puff * 0.035f);
                if (smokeAge <= 0f)
                    continue;

                float angle = puff * 2.39996323f + seed;
                float drift = 5f + smokeAge * (12f + CrashHash(seed + 4f) * 8f);
                Vector3 smokeCenter = center
                    + new Vector3(MathF.Cos(angle) * drift, smokeAge * 16f + phase * 7f,
                        MathF.Sin(angle) * drift);
                float size = 5f + smokeAge * (9f + CrashHash(seed + 9f) * 5f);
                float opacity = MathHelper.Clamp(0.52f - smokeAge * 0.28f, 0f, 0.52f);
                if (opacity <= 0f)
                    continue;
                AddCrashBillboard(smokeVertices, smokeCenter, right, up, size, size * 0.82f,
                    Rgba(43, 42, 39, (byte)(opacity * 255f)));
            }

            if (age < 1.45f)
            {
                float fade = 1f - age / 1.45f;
                for (int tongue = 0; tongue < 9; tongue++)
                {
                    float seed = crash.Seed + tongue * 31.7f;
                    float angle = tongue * 2.39996323f + seed;
                    float spread = 4f + age * (8f + CrashHash(seed + 5f) * 5f);
                    Vector3 flameCenter = center
                        + new Vector3(MathF.Cos(angle) * spread,
                            age * 9f + tongue % 3 * 2f, MathF.Sin(angle) * spread);
                    float width = 3.5f + CrashHash(seed + 12f) * 4f;
                    float height = 8f + CrashHash(seed + 19f) * 9f;
                    byte alpha = (byte)(fade * (150f + CrashHash(seed + 25f) * 90f));
                    AddCrashBillboard(flameVertices, flameCenter, right, up,
                        width, height, Rgba(255, (byte)(75 + CrashHash(seed + 3f) * 105), 24, alpha));
                }
            }
        }

        DrawTranslucentTriangles(smokeVertices);
        DrawAdditiveTriangles(flameVertices);
        DrawAdditiveTriangles(sparkVertices);
    }

    private void DrawMissileImpactEffects()
    {
        if (missileImpactEffects.Count == 0)
            return;

        List<VertexPositionColor> glowVertices = dynamicVertices;
        List<VertexPositionColor> smokeVertices = dynamicVerticesB;
        List<VertexPositionColor> sparkVertices = dynamicVerticesC;
        glowVertices.Clear();
        smokeVertices.Clear();
        sparkVertices.Clear();
        Vector3 towardCamera = cameraPosition - player.Position;
        if (towardCamera.LengthSquared() < 0.001f)
            towardCamera = Vector3.UnitZ;
        else
            towardCamera.Normalize();
        Vector3 cameraRight = Vector3.Cross(Vector3.Up, towardCamera);
        if (cameraRight.LengthSquared() < 0.001f)
            cameraRight = Vector3.UnitX;
        else
            cameraRight.Normalize();
        Vector3 cameraUp = Vector3.Normalize(Vector3.Cross(towardCamera, cameraRight));

        foreach (MissileImpactEffect impact in missileImpactEffects)
        {
            float age = impact.Age;
            float progress = MathHelper.Clamp(age / MissileImpactEffect.Lifetime, 0f, 1f);
            float flash = MathHelper.Clamp(1f - age / 0.18f, 0f, 1f);
            float expansion = 1f - (1f - progress) * (1f - progress);
            Vector3 center = impact.Position + impact.Direction * (age * 5f)
                + Vector3.Up * (age * age * 5f);

            AddCrashBillboard(glowVertices, center, cameraRight, cameraUp,
                7f + flash * 19f, 7f + flash * 19f,
                Rgba(255, 242, 205, (byte)(230f * flash)));
            AddCrashBillboard(glowVertices, center, cameraRight, cameraUp,
                15f + flash * 32f, 10f + flash * 23f,
                Rgba(255, 117, 39, (byte)(190f * flash)));

            Vector3 ringRight = Vector3.Cross(impact.Direction, Vector3.Up);
            if (ringRight.LengthSquared() < 0.001f)
                ringRight = cameraRight;
            else
                ringRight.Normalize();
            Vector3 ringUp = Vector3.Normalize(Vector3.Cross(impact.Direction, ringRight));
            float ringRadius = 6f + expansion * 44f;
            float ringAlpha = 205f * (1f - progress);
            AddCrashRing(glowVertices, center, ringRight, ringUp,
                ringRadius, 4f * (1f - progress * 0.65f),
                Rgba(255, 167, 73, (byte)ringAlpha));
            AddCrashRing(glowVertices, center + impact.Direction * 0.05f,
                ringRight, ringUp, ringRadius * 0.7f,
                1.8f * (1f - progress), Rgba(255, 232, 173, (byte)(ringAlpha * 0.8f)));

            for (int spark = 0; spark < 14; spark++)
            {
                float randomSeed = impact.Seed + spark * 19.73f;
                float delay = CrashHash(randomSeed + 3f) * 0.08f;
                float sparkAge = age - delay;
                if (sparkAge < 0f || sparkAge > 0.72f)
                    continue;

                float sparkProgress = sparkAge / 0.72f;
                float angle = CrashHash(randomSeed + 7f) * MathHelper.TwoPi;
                float vertical = CrashHash(randomSeed + 11f) * 1.7f - 0.55f;
                Vector3 direction = new(
                    MathF.Cos(angle), vertical, MathF.Sin(angle));
                direction = Vector3.Normalize(direction + impact.Direction * 0.35f);
                float travel = sparkProgress * (18f + CrashHash(randomSeed + 13f) * 30f);
                Vector3 sparkPosition = center + direction * travel;
                Vector3 sparkSide = Vector3.Cross(direction, towardCamera);
                if (sparkSide.LengthSquared() < 0.001f)
                    sparkSide = cameraRight;
                else
                    sparkSide.Normalize();
                float length = 1.5f + (1f - sparkProgress) * 3.5f;
                byte alpha = (byte)(255f * (1f - sparkProgress));
                AddBeam(sparkVertices, sparkPosition - direction * length, sparkPosition,
                    sparkSide, 0.5f * (1f - sparkProgress * 0.45f),
                    Rgba(255, (byte)(158 + CrashHash(randomSeed + 17f) * 90f), 63, alpha));
            }

            if (age > 0.1f && age < MissileImpactEffect.Lifetime)
            {
                float smokeAge = age - 0.1f;
                float smokeFade = 1f - smokeAge / (MissileImpactEffect.Lifetime - 0.1f);
                for (int puff = 0; puff < 3; puff++)
                {
                    float seed = impact.Seed + puff * 29.1f;
                    float offset = (CrashHash(seed + 5f) - 0.5f) * 12f;
                    Vector3 smokeCenter = center + cameraRight * offset
                        + Vector3.Up * (smokeAge * (12f + puff * 3f));
                    float size = 4f + smokeAge * (8f + CrashHash(seed + 9f) * 8f);
                    byte alpha = (byte)(105f * smokeFade);
                    AddCrashBillboard(smokeVertices, smokeCenter,
                        cameraRight, cameraUp, size, size * 0.78f,
                        Rgba(57, 55, 52, alpha));
                }
            }
        }

        DrawTranslucentTriangles(smokeVertices);
        DrawAdditiveTriangles(glowVertices);
        DrawAdditiveTriangles(sparkVertices);
    }

    private void DrawBurningAircraft(CrashEffect crash, Vector3 position, float age)
    {
        Vector3 forward = Forward(crash.Yaw + age * 1.6f, crash.Pitch - age * 0.7f);
        Vector3 up = ShipUp(crash.Yaw + age * 1.6f, crash.Pitch - age * 0.7f,
            crash.Roll + age * 5.5f);
        Matrix world = Matrix.CreateScale(crash.IsPlayer ? 1f : 0.72f)
            * Matrix.CreateRotationY(MathHelper.Pi)
            * Matrix.CreateWorld(Vector3.Zero, forward, up);
        world.Translation = position;
        RasterizerState prevRasterizer = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        ConfigureAircraftEffect();
        aircraftEffect.Parameters["World"].SetValue(world);
        aircraftEffect.Parameters["WorldInverseTranspose"].SetValue(
            Matrix.Transpose(Matrix.Invert(world)));
        ShipMesh model = crash.IsPlayer ? playerModel : enemyModel;
        GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;
        foreach (EffectPass pass in aircraftEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            model.Draw(GraphicsDevice);
        }
        GraphicsDevice.SamplerStates[0] = SamplerState.LinearWrap;
        GraphicsDevice.RasterizerState = prevRasterizer;
    }

    private static void AddCrashBillboard(
        List<VertexPositionColor> vertices,
        Vector3 center,
        Vector3 right,
        Vector3 up,
        float width,
        float height,
        Color color)
    {
        // Soft radial volumetric disc instead of flat hard-edged square billboards.
        Color edge = new(color.R, color.G, color.B, (byte)0);
        AddGlowDisc(vertices, center, right, up, width * 1.18f, height * 1.18f, color, edge, 20);
    }

    private static void AddCrashRing(
        List<VertexPositionColor> vertices,
        Vector3 center,
        Vector3 right,
        Vector3 up,
        float radius,
        float thickness,
        Color color)
    {
        // Feathered shockwave ring: glowing center ridge fading smoothly to transparent edges.
        const int segments = 44;
        float half = Math.Max(0.15f, thickness * 0.90f);
        float innerRadius = Math.Max(0.1f, radius - half);
        float outerRadius = radius + half;
        Color clear = new(color.R, color.G, color.B, (byte)0);
        for (int segment = 0; segment < segments; segment++)
        {
            float startAngle = MathHelper.TwoPi * segment / segments;
            float endAngle = MathHelper.TwoPi * (segment + 1) / segments;
            Vector3 sDir = right * MathF.Cos(startAngle) + up * MathF.Sin(startAngle);
            Vector3 eDir = right * MathF.Cos(endAngle) + up * MathF.Sin(endAngle);
            Vector3 sIn = center + sDir * innerRadius;
            Vector3 eIn = center + eDir * innerRadius;
            Vector3 sMid = center + sDir * radius;
            Vector3 eMid = center + eDir * radius;
            Vector3 sOut = center + sDir * outerRadius;
            Vector3 eOut = center + eDir * outerRadius;
            AddColoredQuad(vertices, sIn, sMid, eMid, eIn, clear, color, color, clear);
            AddColoredQuad(vertices, sMid, sOut, eOut, eMid, color, clear, clear, color);
        }
    }

    private static float CrashHash(float value)
    {
        float sample = MathF.Sin(value * 127.1f + 311.7f) * 43758.5453f;
        return sample - MathF.Floor(sample);
    }

    private void DrawWingContrails()
    {
        if (wingTrailCount < 2)
            return;

        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();

        void AddTrailRibbon(Vector3[] points)
        {
            for (int i = 0; i < wingTrailCount - 1; i++)
            {
                float t0 = 1f - i / (float)(wingTrailCount - 1);
                float t1 = 1f - (i + 1) / (float)(wingTrailCount - 1);
                float i0 = wingTrailIntensity[i] * t0 * t0;
                float i1 = wingTrailIntensity[i + 1] * t1 * t1;
                if (i0 < 0.02f && i1 < 0.02f)
                    continue;

                Vector3 p0 = points[i];
                Vector3 p1 = points[i + 1];
                Vector3 seg = p0 - p1;
                if (seg.LengthSquared() < 0.001f || seg.LengthSquared() > 22000f)
                    continue;

                Vector3 toCam = cameraPosition - p0;
                Vector3 side = Vector3.Cross(seg, toCam);
                if (side.LengthSquared() < 0.0001f)
                    continue;
                side.Normalize();

                float w0 = 0.09f + (1f - t0) * 0.34f + (turboActive ? 0.08f : 0f);
                float w1 = 0.09f + (1f - t1) * 0.34f + (turboActive ? 0.08f : 0f);
                Color c0 = Rgba(218, 242, 255, (byte)Math.Clamp((int)(145f * i0), 0, 255));
                Color c1 = Rgba(195, 230, 252, (byte)Math.Clamp((int)(145f * i1), 0, 255));
                AddColoredQuad(vertices,
                    p0 - side * w0, p0 + side * w0,
                    p1 + side * w1, p1 - side * w1,
                    c0, c0, c1, c1);
            }
        }

        AddTrailRibbon(leftWingTrail);
        AddTrailRibbon(rightWingTrail);
        DrawTranslucentTriangles(vertices);
    }

    private void DrawBulletImpactEffects()
    {
        if (bulletImpactEffects.Count == 0)
            return;

        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();

        foreach (BulletImpactEffect hit in bulletImpactEffects)
        {
            float progress = MathHelper.Clamp(hit.Age / BulletImpactEffect.Lifetime, 0f, 1f);
            float inv = 1f - progress;
            Vector3 toCam = cameraPosition - hit.Position;
            if (toCam.LengthSquared() < 0.001f)
                toCam = Vector3.UnitZ;
            else
                toCam.Normalize();
            Vector3 right = Vector3.Cross(Vector3.Up, toCam);
            if (right.LengthSquared() < 0.001f)
                right = Vector3.UnitX;
            else
                right.Normalize();
            Vector3 up = Vector3.Normalize(Vector3.Cross(toCam, right));

            if (progress < 0.45f)
            {
                float f = 1f - progress / 0.45f;
                AddGlowDisc(vertices, hit.Position, right, up,
                    2.6f * f + 0.5f, 2.6f * f + 0.5f,
                    Rgba(255, 252, 232, (byte)(240f * f)),
                    new Color(hit.Color.R, hit.Color.G, hit.Color.B, (byte)0), 10);
                AddGlowDisc(vertices, hit.Position, right, up,
                    5.2f * f + 0.8f, 5.2f * f + 0.8f,
                    Rgba(hit.Color.R, hit.Color.G, hit.Color.B, (byte)(165f * f)),
                    new Color(hit.Color.R, hit.Color.G, hit.Color.B, (byte)0), 10);
            }

            for (int s = 0; s < 8; s++)
            {
                float seed = hit.Seed + s * 17.31f;
                float az = CrashHash(seed + 1f) * MathHelper.TwoPi;
                float el = CrashHash(seed + 4f) * 1.4f - 0.5f;
                Vector3 dir = new(MathF.Cos(az), el, MathF.Sin(az));
                dir = Vector3.Normalize(dir + hit.Normal * 0.65f);
                float dist = (1f - inv * inv) * (4.5f + CrashHash(seed + 7f) * 9.5f);
                Vector3 pos = hit.Position + dir * dist + Vector3.Down * (progress * progress * 3.5f);
                Vector3 sparkSide = Vector3.Cross(dir, toCam);
                if (sparkSide.LengthSquared() < 0.001f)
                    sparkSide = right;
                else
                    sparkSide.Normalize();
                float len = 0.65f + inv * 1.9f;
                byte a = (byte)(240f * inv);
                AddSoftBeam(vertices, pos - dir * len, pos, sparkSide,
                    0.04f, 0.14f * inv + 0.03f,
                    Rgba(255, 232, 165, a),
                    new Color(255, 130, 48, 0));
            }
        }

        DrawAdditiveTriangles(vertices);
    }

    private void DrawMuzzleFlash()
    {
        if (muzzleFlashRemaining <= 0f || !player.Alive)
            return;

        float strength = MathHelper.Clamp(muzzleFlashRemaining / 0.068f, 0f, 1f);
        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        Vector3 muzzle = player.Position + forward * (PlayerDesign.MuzzleZ + 0.35f);

        Vector3 toCam = cameraPosition - muzzle;
        if (toCam.LengthSquared() < 0.001f)
            toCam = -forward;
        else
            toCam.Normalize();
        Vector3 camRight = Vector3.Cross(up, toCam);
        if (camRight.LengthSquared() < 0.001f)
            camRight = right;
        else
            camRight.Normalize();
        Vector3 camUp = Vector3.Normalize(Vector3.Cross(toCam, camRight));

        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();

        float flashSize = (1.15f + 0.45f * MathF.Sin(elapsed * 95f)) * strength;
        AddGlowDisc(vertices, muzzle, camRight, camUp, flashSize * 1.9f, flashSize * 1.9f,
            Rgba(120, 230, 255, (byte)(185f * strength)), new Color(100, 220, 255, 0), 10);
        AddGlowDisc(vertices, muzzle, camRight, camUp, flashSize * 0.85f, flashSize * 0.85f,
            Rgba(255, 255, 245, (byte)(250f * strength)), new Color(195, 244, 255, 0), 10);

        // 4-point crisp starburst flare petals + forward blast spike
        float rot = elapsed * 29f;
        for (int p = 0; p < 4; p++)
        {
            float ang = rot + p * MathHelper.PiOver2;
            Vector3 dir = camRight * MathF.Cos(ang) + camUp * MathF.Sin(ang);
            Vector3 side = camRight * -MathF.Sin(ang) + camUp * MathF.Cos(ang);
            AddSoftBeam(vertices, muzzle + dir * (flashSize * 2.15f), muzzle, side,
                0.02f, 0.24f * strength,
                Rgba(235, 252, 255, (byte)(220f * strength)),
                new Color(90, 215, 255, 0));
        }
        AddSoftBeam(vertices, muzzle + forward * (flashSize * 3.4f), muzzle, camRight,
            0.03f, 0.28f * strength,
            Rgba(240, 252, 255, (byte)(210f * strength)),
            new Color(100, 225, 255, 0));

        DrawAdditiveTriangles(vertices);
    }

    private void DrawTurboEffects()
    {
        if (!player.Alive)
            return;

        float speedRatio = MathHelper.Clamp(player.Airspeed / Math.Max(1f, PlayerTurboSpeed), 0.15f, 1f);
        float boost = turboActive ? 1f : 0f;
        float pulse = 0.5f + 0.5f * MathF.Sin(elapsed * (turboActive ? 34f : 16f));
        float length = turboActive
            ? 14.5f + pulse * 5.8f
            : 2.4f + speedRatio * 3.2f + pulse * 0.55f;

        Vector3 forward = Forward(player.Yaw, player.Pitch);
        Vector3 up = ShipUp(player.Yaw, player.Pitch, player.Roll);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));
        Vector3 backward = -forward;
        AircraftDesign design = AircraftDesigns[aircraftDesignSelection];
        float[] engineOffsets = design.EngineOffsets;
        Color exhaustColor = design.ExhaustColor;

        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();
        Vector3 viewDirection = Vector3.Normalize(player.Position - cameraPosition);
        Vector3 viewRight = Vector3.Cross(viewDirection, up);
        if (viewRight.LengthSquared() < 0.001f)
            viewRight = right;
        else
            viewRight.Normalize();
        Vector3 viewUp = Vector3.Normalize(Vector3.Cross(viewRight, viewDirection));

        foreach (float engineOffset in engineOffsets)
        {
            Vector3 nozzle = player.Position + backward * -design.ExhaustZ
                + right * engineOffset + up * design.ExhaustY;
            float outerRadius = turboActive ? (0.86f + pulse * 0.14f) : (0.34f + speedRatio * 0.18f);
            byte outerAlpha = (byte)(turboActive ? 132 : (int)(56 + speedRatio * 52));
            byte midAlpha = (byte)(turboActive ? 226 : (int)(110 + speedRatio * 75));

            ShipMesh.AddFlameShell(vertices, nozzle, backward, viewRight, viewUp, length,
                outerRadius,
                new Color(exhaustColor.R, exhaustColor.G, exhaustColor.B, outerAlpha),
                elapsed + engineOffset, 12, 6);
            ShipMesh.AddFlameShell(vertices, nozzle + up * 0.02f, backward, viewRight, viewUp, length * 0.86f,
                outerRadius * 0.56f,
                new Color(exhaustColor.R, exhaustColor.G, exhaustColor.B, midAlpha),
                elapsed * 1.15f + engineOffset, 10, 5);
            ShipMesh.AddFlameShell(vertices, nozzle + up * 0.04f, backward, viewRight, viewUp, length * 0.62f,
                outerRadius * 0.30f, new Color(214, 244, 255, turboActive ? 250 : 185),
                elapsed * 1.38f + engineOffset, 10, 5);
            ShipMesh.AddFlameShell(vertices, nozzle + up * 0.05f, backward, viewRight, viewUp, length * 0.35f,
                outerRadius * 0.14f, new Color(255, 255, 245, 255),
                elapsed * 1.8f + engineOffset, 14, 5);

            // Radiant nozzle glow halo
            float bloomR = turboActive ? (1.55f + pulse * 0.35f) : (0.62f + speedRatio * 0.28f);
            AddGlowDisc(vertices, nozzle + backward * 0.35f, viewRight, viewUp, bloomR, bloomR,
                Rgba(exhaustColor.R, exhaustColor.G, exhaustColor.B, (byte)(turboActive ? 168 : 95)),
                new Color(exhaustColor.R, exhaustColor.G, exhaustColor.B, (byte)0), 10);

            // Incandescent Mach shock diamonds pulsing down the afterburner jet
            if (turboActive)
            {
                for (int d = 1; d <= 4; d++)
                {
                    float frac = d * 0.19f + 0.03f * MathF.Sin(elapsed * 42f + d * 1.7f);
                    Vector3 diamondPos = nozzle + backward * (length * frac);
                    float dRadius = (0.44f - d * 0.075f) * (0.9f + 0.15f * pulse);
                    byte dAlpha = (byte)Math.Clamp((int)(235f * (1f - d * 0.17f)), 40, 255);
                    AddGlowDisc(vertices, diamondPos, viewRight, viewUp,
                        dRadius * 1.35f, dRadius * 0.95f,
                        Rgba(245, 252, 255, dAlpha),
                        new Color(exhaustColor.R, exhaustColor.G, exhaustColor.B, (byte)0), 8);
                }
            }
        }

        // Supersonic Prandtl-Glauert condensation vapor cone during Turbo boost
        if (turboFovBlend > 0.15f)
        {
            float coneAlpha = turboFovBlend * (0.34f + 0.08f * pulse);
            Vector3 coneApex = player.Position + forward * 1.2f;
            Vector3 coneBase = player.Position - forward * 4.6f;
            const int coneSegs = 20;
            float baseRadius = 4.9f + pulse * 0.35f;
            Color apexCol = Rgba(230, 248, 255, (byte)(coneAlpha * 255f));
            Color rimCol = Rgba(175, 232, 255, 0);
            for (int seg = 0; seg < coneSegs; seg++)
            {
                float a0 = MathHelper.TwoPi * seg / coneSegs;
                float a1 = MathHelper.TwoPi * (seg + 1) / coneSegs;
                Vector3 r0 = right * MathF.Cos(a0) + up * MathF.Sin(a0);
                Vector3 r1 = right * MathF.Cos(a1) + up * MathF.Sin(a1);
                Vector3 mid0 = Vector3.Lerp(coneApex, coneBase, 0.38f) + r0 * (baseRadius * 0.38f);
                Vector3 mid1 = Vector3.Lerp(coneApex, coneBase, 0.38f) + r1 * (baseRadius * 0.38f);
                Vector3 out0 = coneBase + r0 * baseRadius;
                Vector3 out1 = coneBase + r1 * baseRadius;
                AddColoredQuad(vertices, mid0, mid1, out1, out0, apexCol, apexCol, rimCol, rimCol);
            }
        }

        _ = boost;
        DrawAdditiveTriangles(vertices);
    }

    private void DrawShots()
    {
        if (shots.Count == 0)
            return;

        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();
        foreach (FlightShot shot in shots)
        {
            Vector3 side = Vector3.Cross(shot.Direction, cameraPosition - shot.Position);
            if (side.LengthSquared() < 0.001f)
                side = Vector3.Up;
            else
                side.Normalize();
            Vector3 up = Vector3.Normalize(Vector3.Cross(side, shot.Direction));
            // Trails may only reach as far back as the round has actually flown,
            // otherwise a just-fired shot draws a beam through its own aircraft.
            float travelled = MathF.Max(shot.Travelled, 0f);
            float pulse = 0.88f + MathF.Sin(elapsed * 38f + shot.Position.X) * 0.12f;
            bool isBossShot = shot.Owner.IsBoss;
            float wMul = isBossShot ? 5.2f : 1f;
            float longTrail = MathF.Min(travelled, isBossShot ? 74f : 32f);
            float midTrail = MathF.Min(travelled, isBossShot ? 42f : 18f);
            float coreTrail = MathF.Min(travelled, isBossShot ? 18f : 7f);
            Vector3 trailDirection = -shot.Direction;
            float wakeLength = MathF.Min(travelled, isBossShot ? 14f : 6f);
            float wakeMid = MathF.Min(wakeLength, isBossShot ? 11f : 4.8f);
            float wakeCore = MathF.Min(wakeLength, isBossShot ? 7.5f : 3.6f);
            Color tracerColor = shot.Color;
            Color clearTracer = Rgba(tracerColor.R, tracerColor.G, tracerColor.B, 0);
            if (longTrail > 0.05f)
            {
                Vector3 trailTail = shot.Position - shot.Direction * longTrail;
                Color glow = Rgba(tracerColor.R, tracerColor.G, tracerColor.B, isBossShot ? (byte)135 : (byte)34);
                AddSoftBeam(vertices, trailTail, shot.Position, side,
                    0.30f * wMul, 0.44f * wMul, glow, clearTracer);
                AddSoftBeam(vertices, trailTail, shot.Position, up,
                    0.30f * wMul, 0.44f * wMul, glow, clearTracer);
            }
            if (midTrail > 0.05f)
            {
                Vector3 trailTail = shot.Position - shot.Direction * midTrail;
                Color body = Rgba(tracerColor.R, tracerColor.G, tracerColor.B, isBossShot ? (byte)225 : (byte)150);
                AddSoftBeam(vertices, trailTail, shot.Position, side,
                    0.07f * wMul, 0.21f * wMul, body, clearTracer);
                AddSoftBeam(vertices, trailTail, shot.Position, up,
                    0.07f * wMul, 0.21f * wMul, body, clearTracer);
            }
            if (coreTrail > 0.05f)
            {
                Vector3 trailTail = shot.Position - shot.Direction * coreTrail;
                Color coreColor = new(248, 252, 255, 255);
                Color coreFade = new(200, 232, 255, 0);
                AddSoftBeam(vertices, trailTail, shot.Position, side,
                    0.025f * wMul, 0.08f * wMul, coreColor, coreFade);
                AddSoftBeam(vertices, trailTail, shot.Position, up,
                    0.025f * wMul, 0.08f * wMul, coreColor, coreFade);
            }
            if (isBossShot)
            {
                // Blazing luminous plasma comet head so boss volleys look gorgeous & unmistakable!
                AddGlowDisc(vertices, shot.Position, side, up, 4.4f * pulse, 4.4f * pulse,
                    Rgba(tracerColor.R, tracerColor.G, tracerColor.B, 215), clearTracer, 10);
                AddGlowDisc(vertices, shot.Position, side, up, 1.85f * pulse, 1.85f * pulse,
                    new Color(255, 252, 236, 255), clearTracer, 8);
            }
            else
            {
                AddGlowDisc(vertices, shot.Position, side, up, 0.30f, 0.30f,
                    new Color(244, 252, 255, 225), new Color(170, 230, 255, 0), 12);
            }
            ShipMesh.AddFlameShell(vertices, shot.Position, trailDirection, side, up,
                wakeMid, 0.24f * pulse,
                new Color((int)shot.Color.R, (int)shot.Color.G, (int)shot.Color.B, 175),
                elapsed * 1.2f + shot.Position.Z, 12, 4);
            ShipMesh.AddFlameShell(vertices, shot.Position + up * 0.02f,
                trailDirection, side, up,
                wakeCore, 0.09f * pulse, new Color(235, 250, 255, 255),
                elapsed * 1.4f + shot.Position.Z, 12, 4);
        }
        DrawAdditiveTriangles(vertices);
    }

    private static VertexPositionColor[] BuildMissileBodyGeometry()
    {
        var vertices = new List<VertexPositionColor>(1800);
        AddMissileBody(vertices, Vector3.Zero, Vector3.Forward, Vector3.Right, Vector3.Up);
        return vertices.ToArray();
    }

    private void DrawMissiles()
    {
        if (missiles.Count == 0)
            return;

        List<VertexPositionColor> exhaustVertices = dynamicVertices;
        List<VertexPositionColor> smokeVertices = dynamicVerticesB;
        exhaustVertices.Clear();
        smokeVertices.Clear();

        // Both winding directions are valid for the hand-built hull, so the
        // rounded shell never shows holes from either side.
        RasterizerState previousRasterizer = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(missileBodyBuffer);

        foreach (GuidedMissile missile in missiles)
        {
            Vector3 side = Vector3.Cross(missile.Direction, cameraPosition - missile.Position);
            if (side.LengthSquared() < 0.001f)
                side = Vector3.Up;
            else
                side.Normalize();
            Vector3 up = Vector3.Normalize(Vector3.Cross(side, missile.Direction));
            effect.World = Matrix.CreateWorld(missile.Position, missile.Direction, up);
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, missileBodyVertexCount / 3);
            }

            Vector3 tail = missile.Position - missile.Direction * 1.82f;
            float pulse = 0.85f + 0.15f * MathF.Sin(elapsed * 28f + missile.Age);
            ShipMesh.AddFlameShell(exhaustVertices, tail, -missile.Direction, side, up,
                8.2f, 0.52f * pulse, new Color(255, 89, 25, 170), elapsed + missile.Age, 14, 5);
            ShipMesh.AddFlameShell(exhaustVertices, tail - up * 0.02f, -missile.Direction, side, up,
                5.6f, 0.23f * pulse, new Color(255, 199, 83, 242), elapsed * 1.4f + missile.Age, 14, 5);

            // Round nozzle bloom: hides the hard rim of the exhaust shell.
            Vector3 viewDirection = cameraPosition - tail;
            Vector3 viewRight = Vector3.Cross(Vector3.Up, viewDirection);
            if (viewRight.LengthSquared() < 0.001f)
                viewRight = side;
            else
                viewRight.Normalize();
            Vector3 viewUp = Vector3.Normalize(Vector3.Cross(viewDirection, viewRight));
            AddGlowDisc(exhaustVertices, tail + missile.Direction * 0.12f,
                viewRight, viewUp, 1.35f * pulse, 1.35f * pulse,
                new Color(255, 224, 152, 210), new Color(255, 110, 32, 0), 10);

            // Billowing curved white-gray rocket smoke ribbon + soft smoke puffs
            if (missile.TrailCount >= 2)
            {
                for (int i = 0; i < missile.TrailCount - 1; i++)
                {
                    float t0 = 1f - i / (float)(missile.TrailCount - 1);
                    float t1 = 1f - (i + 1) / (float)(missile.TrailCount - 1);
                    Vector3 p0 = i == 0 ? tail : missile.Trail[i];
                    Vector3 p1 = missile.Trail[i + 1];
                    Vector3 seg = p0 - p1;
                    if (seg.LengthSquared() < 0.001f || seg.LengthSquared() > 25000f)
                        continue;

                    Vector3 toCam = cameraPosition - p0;
                    Vector3 smokeSide = Vector3.Cross(seg, toCam);
                    if (smokeSide.LengthSquared() < 0.0001f)
                        continue;
                    smokeSide.Normalize();

                    float w0 = 0.42f + (1f - t0) * 2.15f;
                    float w1 = 0.42f + (1f - t1) * 2.15f;
                    Color c0 = Rgba(236, 238, 240, (byte)(145f * t0 * t0));
                    Color c1 = Rgba(218, 224, 230, (byte)(145f * t1 * t1));
                    AddColoredQuad(smokeVertices,
                        p0 - smokeSide * w0, p0 + smokeSide * w0,
                        p1 + smokeSide * w1, p1 - smokeSide * w1,
                        c0, c0, c1, c1);
                }
            }
        }

        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.RasterizerState = previousRasterizer;
        DrawTranslucentTriangles(smokeVertices);
        DrawAdditiveTriangles(exhaustVertices);
    }

    private void DrawFlares()
    {
        if (flares.Count == 0)
            return;

        List<VertexPositionColor> vertices = dynamicVertices;
        List<VertexPositionColor> smokeVertices = dynamicVerticesB;
        vertices.Clear();
        smokeVertices.Clear();

        static byte Atom(float value) => (byte)MathF.Min(255f, MathF.Max(0f, value));

        foreach (Flare flare in flares)
        {
            float fade = MathHelper.Clamp((FlareLifetime - flare.Age) * 2.2f, 0f, 1f);
            float flicker = 0.78f + 0.22f * MathF.Sin(elapsed * 29f + flare.Age * 13f);
            float heat = 1f - flare.Age / FlareLifetime;
            float size = (1.75f + flicker * 0.75f) * (0.78f + heat * 0.25f) * fade;
            if (size < 0.05f)
                continue;

            Vector3 viewDirection = Vector3.Normalize(cameraPosition - flare.Position);
            Vector3 right = Vector3.Cross(Vector3.Up, viewDirection);
            if (right.LengthSquared() < 0.001f)
                right = Vector3.UnitX;
            else
                right.Normalize();
            Vector3 up = Vector3.Normalize(Vector3.Cross(viewDirection, right));
            Vector3 trailDirection = flare.Velocity.LengthSquared() > 0.01f
                ? Vector3.Normalize(-flare.Velocity)
                : Vector3.Down;

            // Curved billowing white-gray countermeasure smoke streamer
            if (flare.TrailCount >= 2)
            {
                for (int i = 0; i < flare.TrailCount - 1; i++)
                {
                    float t0 = 1f - i / (float)(flare.TrailCount - 1);
                    float t1 = 1f - (i + 1) / (float)(flare.TrailCount - 1);
                    Vector3 p0 = i == 0 ? flare.Position : flare.Trail[i];
                    Vector3 p1 = flare.Trail[i + 1];
                    Vector3 seg = p0 - p1;
                    if (seg.LengthSquared() < 0.001f || seg.LengthSquared() > 16000f)
                        continue;

                    Vector3 smokeSide = Vector3.Cross(seg, cameraPosition - p0);
                    if (smokeSide.LengthSquared() < 0.0001f)
                        continue;
                    smokeSide.Normalize();

                    float w0 = 0.35f + (1f - t0) * 1.95f;
                    float w1 = 0.35f + (1f - t1) * 1.95f;
                    Color c0 = Rgba(242, 240, 234, Atom(138f * fade * t0 * t0));
                    Color c1 = Rgba(214, 218, 222, Atom(138f * fade * t1 * t1));
                    AddColoredQuad(smokeVertices,
                        p0 - smokeSide * w0, p0 + smokeSide * w0,
                        p1 + smokeSide * w1, p1 - smokeSide * w1,
                        c0, c0, c1, c1);
                }
            }

            // Intense layered magnesium burn halo
            AddGlowDisc(vertices,
                flare.Position + trailDirection * (1.2f + flicker * 0.45f),
                right, up, size * 1.85f, size * 2.25f,
                Rgba(255, 96, 28, Atom(74f * fade)),
                new Color(255, 96, 28, 0), 12);
            AddGlowDisc(vertices, flare.Position, right, up,
                size * 1.32f, size * 1.48f,
                Rgba(255, 156, 54, Atom(178f * fade)),
                new Color(255, 156, 54, 0), 12);
            AddGlowDisc(vertices, flare.Position, right, up,
                size * 0.68f, size * 0.78f,
                Rgba(255, 228, 162, Atom(235f * fade)),
                new Color(255, 228, 162, 0), 10);
            AddGlowDisc(vertices, flare.Position, right, up,
                size * 0.28f, size * 0.28f,
                Rgba(255, 255, 248, Atom(255f * fade)),
                new Color(255, 255, 248, 0), 10);

            // 4-point optical lens-flare starburst rays (classic blinding magnesium flare look)
            float rayLen = size * (2.6f + 0.6f * flicker);
            AddSoftBeam(vertices, flare.Position - right * rayLen, flare.Position, up,
                0.02f, size * 0.14f, Rgba(255, 248, 220, Atom(175f * fade)), new Color(255, 180, 80, 0));
            AddSoftBeam(vertices, flare.Position + right * rayLen, flare.Position, up,
                0.02f, size * 0.14f, Rgba(255, 248, 220, Atom(175f * fade)), new Color(255, 180, 80, 0));
            AddSoftBeam(vertices, flare.Position - up * (rayLen * 0.72f), flare.Position, right,
                0.02f, size * 0.11f, Rgba(255, 242, 200, Atom(145f * fade)), new Color(255, 160, 70, 0));
            AddSoftBeam(vertices, flare.Position + up * (rayLen * 0.72f), flare.Position, right,
                0.02f, size * 0.11f, Rgba(255, 242, 200, Atom(145f * fade)), new Color(255, 160, 70, 0));

            // 4 dynamic sputtering ember sparks radiating off the burning flare
            for (int s = 0; s < 4; s++)
            {
                float sparkAngle = flare.Position.X * 0.43f + flare.Position.Z * 0.91f
                    + flare.Age * (6.5f + s * 1.9f) + s * 1.57f;
                Vector3 sparkDir = right * MathF.Cos(sparkAngle) + up * MathF.Sin(sparkAngle);
                Vector3 sparkAxis = Vector3.Cross(sparkDir, viewDirection);
                if (sparkAxis.LengthSquared() < 0.001f)
                    sparkAxis = right;
                else
                    sparkAxis.Normalize();
                Vector3 sparkOrigin = flare.Position + trailDirection * (1.2f + s * 0.75f);
                float sparkLen = (1.6f + flicker * 1.4f) * (0.7f + 0.3f * heat);
                AddSoftBeam(vertices, sparkOrigin + sparkDir * sparkLen, sparkOrigin, sparkAxis,
                    0.025f, 0.11f,
                    Rgba(255, 222, 138, Atom(170f * fade * heat)),
                    new Color(255, 118, 38, 0));
            }
        }

        DrawTranslucentTriangles(smokeVertices);
        DrawAdditiveTriangles(vertices);
    }

    private static void AddMissileBody(
        List<VertexPositionColor> vertices,
        Vector3 position,
        Vector3 forward,
        Vector3 side,
        Vector3 up)
    {
        const int radialSegments = 18;
        Vector3 rear = position - forward * 1.8f;

        Color hull = Rgb(108, 122, 132);
        Color hullLight = Rgb(150, 162, 170);
        Color hullDark = Rgb(54, 66, 76);
        Color band = Rgb(222, 173, 78);
        Color radome = Rgb(42, 49, 57);
        Color nozzle = Rgb(68, 61, 56);

        Vector3 light = Vector3.Normalize(new Vector3(-0.42f, 0.78f, 0.46f));

        Color Shade(Color paint, Vector3 radial)
        {
            float lambert = 0.52f + 0.48f * MathF.Max(0f, Vector3.Dot(radial, light));
            float sheen = 0.16f * MathF.Pow(MathF.Max(0f, Vector3.Dot(radial, light)), 9f);
            float factor = MathF.Min(1.5f, lambert + sheen);
            return new Color(
                (int)MathF.Min(255f, paint.R * factor),
                (int)MathF.Min(255f, paint.G * factor),
                (int)MathF.Min(255f, paint.B * factor));
        }

        // Tail-to-tip stations: offset from the tail, radius and paint.
        (float Offset, float Radius, Color Paint)[] stations =
        {
            (0.00f, 0.300f, nozzle),
            (0.12f, 0.395f, nozzle),
            (0.55f, 0.420f, hull),
            (1.28f, 0.425f, hull),
            (1.60f, 0.430f, band),
            (1.90f, 0.425f, band),
            (2.45f, 0.415f, hull),
            (3.08f, 0.372f, hullLight),
            (3.44f, 0.300f, radome),
            (3.78f, 0.222f, radome),
            (4.05f, 0.142f, radome),
            (4.26f, 0.074f, radome),
            (4.42f, 0.020f, radome)
        };

        Vector3 RadialAt(float angle) => side * MathF.Cos(angle) + up * MathF.Sin(angle);
        Vector3 RingPoint(int station, float angle) =>
            rear + forward * stations[station].Offset
            + RadialAt(angle) * stations[station].Radius;

        for (int station = 0; station < stations.Length - 1; station++)
        {
            for (int segment = 0; segment < radialSegments; segment++)
            {
                float angle0 = MathHelper.TwoPi * segment / radialSegments;
                float angle1 = MathHelper.TwoPi * (segment + 1f) / radialSegments;
                Vector3 radial0 = RadialAt(angle0);
                Vector3 radial1 = RadialAt(angle1);
                AddColoredQuad(vertices,
                    RingPoint(station, angle0), RingPoint(station, angle1),
                    RingPoint(station + 1, angle1), RingPoint(station + 1, angle0),
                    Shade(stations[station].Paint, radial0),
                    Shade(stations[station].Paint, radial1),
                    Shade(stations[station + 1].Paint, radial1),
                    Shade(stations[station + 1].Paint, radial0));
            }
        }

        // Recessed nozzle cone and rounded tip cap.
        Vector3 nozzleCenter = rear + forward * 0.18f;
        Vector3 tipCenter = rear + forward * 4.45f;
        for (int segment = 0; segment < radialSegments; segment++)
        {
            float angle0 = MathHelper.TwoPi * segment / radialSegments;
            float angle1 = MathHelper.TwoPi * (segment + 1f) / radialSegments;
            AddTriangle(vertices, nozzleCenter, RingPoint(0, angle1), RingPoint(0, angle0),
                Rgb(26, 24, 25));
            AddTriangle(vertices, tipCenter, RingPoint(stations.Length - 1, angle1),
                RingPoint(stations.Length - 1, angle0), radome);
        }

        // Four swept fins with real thickness instead of paper-thin triangles.
        for (int fin = 0; fin < 4; fin++)
        {
            float angle = MathHelper.TwoPi * fin / 4f + MathHelper.PiOver4;
            Vector3 radial = RadialAt(angle);
            Vector3 crosswise = side * -MathF.Sin(angle) + up * MathF.Cos(angle);
            Vector3 rootFront = rear + forward * 1.98f + radial * 0.37f;
            Vector3 rootBack = rear + forward * 0.38f + radial * 0.37f;
            Vector3 tipBack = rear + forward * 0.30f + radial * 1.30f;
            Vector3 tipFront = rear + forward * 1.06f + radial * 1.30f;
            Vector3 thickness = crosswise * 0.032f;
            Color faceLight = Shade(hull, crosswise);
            Color faceDark = Shade(hullDark, -crosswise);
            Color edge = Rgb(38, 47, 55);

            AddColoredQuad(vertices,
                rootFront + thickness, rootBack + thickness,
                tipBack + thickness, tipFront + thickness,
                faceLight, faceLight, faceLight, faceLight);
            AddColoredQuad(vertices,
                tipFront - thickness, tipBack - thickness,
                rootBack - thickness, rootFront - thickness,
                faceDark, faceDark, faceDark, faceDark);
            AddQuad(vertices, rootFront + thickness, rootBack + thickness,
                rootBack - thickness, rootFront - thickness, edge);
            AddQuad(vertices, rootBack + thickness, tipBack + thickness,
                tipBack - thickness, rootBack - thickness, edge);
            AddQuad(vertices, tipBack + thickness, tipFront + thickness,
                tipFront - thickness, tipBack - thickness, edge);
            AddQuad(vertices, tipFront + thickness, rootFront + thickness,
                rootFront - thickness, tipFront - thickness, edge);
        }
    }
}

