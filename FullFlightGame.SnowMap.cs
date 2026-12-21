using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private struct SnowFlake
    {
        public Vector3 Offset;
        public float FallSpeed;
        public float Size;
        public float Phase;
    }

    private readonly record struct IceSpire(Vector3 BasePos, float BaseRadius, float Height);

    private bool IsSnowMap =>
        (menuScreen == MenuScreen.Intro && introDimension == 1)
        || (menuScreen != MenuScreen.Intro && currentGameMode == GameMode.Campaign && campaignMissionIndex == 1);

    private SnowFlake[] snowFlakes = Array.Empty<SnowFlake>();
    private VertexBuffer? snowTerrainBuffer;
    private TerrainChunkRange[] snowTerrainChunks = Array.Empty<TerrainChunkRange>();
    private VertexBuffer? snowObstaclesBuffer;
    private TerrainChunkRange[] snowObstacleChunks = Array.Empty<TerrainChunkRange>();
    private readonly List<IceSpire> snowIceSpires = new(24);

    // Smooth value noise + multi-octave domain-warped FBM for 100% organic alpine mountains!
    private static float SnowHash2(int ix, int iz)
    {
        uint n = (uint)(ix * 374761393 + iz * 668265263);
        n = (n ^ (n >> 13)) * 1274126177u;
        return ((n ^ (n >> 16)) & 0x00FFFFFFu) / 16777215f;
    }

    private static float SnowValueNoise(float x, float z)
    {
        int ix = (int)MathF.Floor(x);
        int iz = (int)MathF.Floor(z);
        float fx = x - ix;
        float fz = z - iz;
        float ux = fx * fx * (3f - 2f * fx);
        float uz = fz * fz * (3f - 2f * fz);

        float a = SnowHash2(ix, iz);
        float b = SnowHash2(ix + 1, iz);
        float c = SnowHash2(ix, iz + 1);
        float d = SnowHash2(ix + 1, iz + 1);
        return MathHelper.Lerp(MathHelper.Lerp(a, b, ux), MathHelper.Lerp(c, d, ux), uz);
    }

    private static float SnowRidgedFbm(float x, float z)
    {
        float sum = 0f;
        float amp = 0.56f;
        float freq = 1f;
        float weight = 1f;
        for (int o = 0; o < 4; o++)
        {
            float n = SnowValueNoise(x * freq, z * freq);
            float ridge = 1f - MathF.Abs(n * 2f - 1f);
            ridge = ridge * ridge * weight;
            weight = MathHelper.Clamp(ridge * 1.45f, 0.25f, 1.0f);
            sum += ridge * amp;
            // Rotate each octave to completely eliminate grid/axis repetition!
            float nx = x * 0.80f - z * 0.60f + 13.7f;
            float nz = x * 0.60f + z * 0.80f + 7.3f;
            x = nx;
            z = nz;
            freq *= 2.08f;
            amp *= 0.48f;
        }
        return sum;
    }

    private static float GetSnowMountainHeight(float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z))
            return 22f;

        float dist = MathF.Sqrt(x * x + z * z);

        // Domain-warped organic alpine peaks & glacial bowls (zero sine-wave repetition!)
        float wx = x * 0.00072f + (SnowValueNoise(x * 0.00055f + 4.2f, z * 0.00055f) - 0.5f) * 1.35f;
        float wz = z * 0.00072f + (SnowValueNoise(x * 0.00055f, z * 0.00055f + 9.1f) - 0.5f) * 1.35f;

        float ridged = SnowRidgedFbm(wx, wz);
        float rolling = SnowValueNoise(wx * 1.6f + 19.3f, wz * 1.6f - 11.4f);

        // Central glacial lake basin smoothly opens into sweeping mountain cirques & towering outer summits!
        float basinMask = SmoothStep01((dist - 180f) / 680f);
        float outerMassif = SmoothStep01((dist - 720f) / 1450f);

        float peaks = (ridged * 460f + rolling * 115f) * basinMask
            + outerMassif * outerMassif * (310f + ridged * 380f);

        // Winding glacial valleys carving organically through the peaks
        float valleyNoise = SnowValueNoise(wx * 0.95f - 5.1f, wz * 0.95f + 3.4f);
        float valleyCarve = 0.70f + 0.30f * SmoothStep01((valleyNoise - 0.25f) / 0.55f);

        float h = 18f + peaks * valleyCarve;

        // Keep outer Sky Carrier launch rim comfortably clear below carrier deck altitude (415m)
        if (dist > 1240f && dist < 1720f)
            h = MathF.Min(h, 295f);

        return MathHelper.Clamp(h, 16f, 890f);
    }

    private bool HitsSnowWorld(Vector3 start, Vector3 end, float radius)
    {
        if (!IsSnowMap)
            return false;

        const int steps = 4;
        for (int i = 0; i <= steps; i++)
        {
            Vector3 p = Vector3.Lerp(start, end, i / (float)steps);
            float ground = GetSnowMountainHeight(p.X, p.Z);
            if (p.Y - radius <= ground)
                return true;
        }

        for (int s = 0; s < snowIceSpires.Count; s++)
        {
            IceSpire spire = snowIceSpires[s];
            if (end.Y - radius > spire.BasePos.Y + spire.Height)
                continue;
            float t = MathHelper.Clamp((end.Y - spire.BasePos.Y) / MathF.Max(1f, spire.Height), 0f, 1f);
            float spireR = MathHelper.Lerp(spire.BaseRadius, 4f, t) + radius;
            float dx = end.X - spire.BasePos.X;
            float dz = end.Z - spire.BasePos.Z;
            if (dx * dx + dz * dz < spireR * spireR)
                return true;
        }

        return false;
    }

    private void EnsureSnowWorldAssets()
    {
        EnsureSnowFlakes();
        if (snowTerrainBuffer is not null && snowObstaclesBuffer is not null)
            return;

        BuildSnowTerrainAndObstacles();
    }

    private void BuildSnowTerrainAndObstacles()
    {
        // 1. High-resolution 144x144 Organic Alpine Mountain Range rendered with Terrain.fx (SnowAmount = 1)!
        const int grid = 144;
        const float halfExtent = 2650f;
        float step = (halfExtent * 2f) / grid;
        var heights = new float[grid + 1, grid + 1];
        var normals = new Vector3[grid + 1, grid + 1];

        for (int gz = 0; gz <= grid; gz++)
        for (int gx = 0; gx <= grid; gx++)
        {
            float wx = -halfExtent + gx * step;
            float wz = -halfExtent + gz * step;
            heights[gx, gz] = GetSnowMountainHeight(wx, wz);
        }

        for (int gz = 0; gz <= grid; gz++)
        for (int gx = 0; gx <= grid; gx++)
        {
            float hL = heights[Math.Max(0, gx - 1), gz];
            float hR = heights[Math.Min(grid, gx + 1), gz];
            float hD = heights[gx, Math.Max(0, gz - 1)];
            float hU = heights[gx, Math.Min(grid, gz + 1)];
            normals[gx, gz] = Vector3.Normalize(new Vector3(hL - hR, step * 2.0f, hD - hU));
        }

        var terrainVerts = new List<TerrainVertex>(grid * grid * 6);
        const float uvScale = 1f / 72f;

        Color TerrainColor(int gx, int gz)
        {
            float h = heights[gx, gz];
            // Alpha = 255 marks terrain so Terrain.fx applies realistic granite cliff strata & alpine snow!
            if (h < 28f)
                return new Color(138, 198, 224, 255); // Frozen glacier lake ice
            return new Color(216, 228, 240, 255);     // Crisp snow & slate-granite slopes
        }

        for (int gz = 0; gz < grid; gz++)
        for (int gx = 0; gx < grid; gx++)
        {
            float x0 = -halfExtent + gx * step;
            float x1 = x0 + step;
            float z0 = -halfExtent + gz * step;
            float z1 = z0 + step;

            var v00 = new TerrainVertex(new Vector3(x0, heights[gx, gz], z0), TerrainColor(gx, gz), normals[gx, gz], new Vector2(x0 * uvScale, z0 * uvScale));
            var v10 = new TerrainVertex(new Vector3(x1, heights[gx + 1, gz], z0), TerrainColor(gx + 1, gz), normals[gx + 1, gz], new Vector2(x1 * uvScale, z0 * uvScale));
            var v11 = new TerrainVertex(new Vector3(x1, heights[gx + 1, gz + 1], z1), TerrainColor(gx + 1, gz + 1), normals[gx + 1, gz + 1], new Vector2(x1 * uvScale, z1 * uvScale));
            var v01 = new TerrainVertex(new Vector3(x0, heights[gx, gz + 1], z1), TerrainColor(gx, gz + 1), normals[gx, gz + 1], new Vector2(x0 * uvScale, z1 * uvScale));

            terrainVerts.Add(v00); terrainVerts.Add(v10); terrainVerts.Add(v11);
            terrainVerts.Add(v00); terrainVerts.Add(v11); terrainVerts.Add(v01);
        }

        snowTerrainBuffer?.Dispose();
        snowTerrainBuffer = CreateTerrainVertexBuffer(terrainVerts.ToArray(), out snowTerrainChunks);

        // 2. Sculpted Craggy Alpine Rock/Ice Pillars + Natural Snow-Dusted Pine Forests & Boulders (TerrainVertex!)
        snowIceSpires.Clear();
        var obsVerts = new List<TerrainVertex>(48000);
        var rng = new Random(77441);

        // 14 Organic Sculpted Alpine Rock & Glacier Crag Pillars (14-sided multi-tiered irregular FBM rock!)
        for (int i = 0; i < 14; i++)
        {
            float ang = MathHelper.TwoPi * i / 14f + (float)(rng.NextDouble() * 0.28 - 0.14);
            float dist = (i % 3 == 0) ? (290f + (float)rng.NextDouble() * 240f) : (640f + (float)rng.NextDouble() * 520f);
            float sx = MathF.Cos(ang) * dist;
            float sz = MathF.Sin(ang) * dist;
            float baseY = GetSnowMountainHeight(sx, sz) - 24f;
            float baseR = 38f + (float)rng.NextDouble() * 34f;
            float height = 210f + (float)rng.NextDouble() * 240f;
            float leanX = (float)(rng.NextDouble() * 2.0 - 1.0) * 28f;
            float leanZ = (float)(rng.NextDouble() * 2.0 - 1.0) * 28f;
            snowIceSpires.Add(new IceSpire(new Vector3(sx, baseY, sz), baseR * 0.85f, height));

            const int sides = 14;
            const int tiers = 7;
            var ringPos = new Vector3[tiers + 1, sides];
            var ringNorm = new Vector3[tiers + 1, sides];

            for (int t = 0; t <= tiers; t++)
            {
                float f = t / (float)tiers;
                // Natural stepped alpine crag profile (wide rocky base, rugged ledges, sculpted ridge summit — zero pointy cones!)
                float ledge = 1f + 0.14f * MathF.Sin(f * MathF.PI * 3f);
                float taper = MathF.Pow(1f - f * 0.62f, 0.72f) * ledge;
                float cy = baseY + height * f;
                float cx = sx + leanX * MathF.Sin(f * MathHelper.PiOver2);
                float cz = sz + leanZ * MathF.Sin(f * MathHelper.PiOver2);

                for (int s = 0; s < sides; s++)
                {
                    float a = MathHelper.TwoPi * s / sides + f * 0.24f;
                    float asym = 0.72f
                        + 0.28f * MathF.Sin(a * 2f + i * 2.1f + f * 2.4f)
                        + 0.18f * MathF.Cos(a * 3f - f * 4.5f + i * 1.3f)
                        + 0.12f * MathF.Sin(a * 5f + f * 6.2f);
                    float r = MathF.Max(8f, baseR * 1.35f * taper * asym);
                    float yBump = (t == tiers) ? MathF.Sin(a * 2f + i) * 14f : MathF.Sin(a * 3f + f * 5f) * 6f;
                    ringPos[t, s] = new Vector3(cx + MathF.Cos(a) * r, cy + yBump, cz + MathF.Sin(a) * r);
                    ringNorm[t, s] = Vector3.Normalize(new Vector3(MathF.Cos(a), 0.36f + f * 0.48f, MathF.Sin(a)));
                }
            }

            Color rockBase = new(142, 168, 194, 255);
            Color snowCap = new(232, 242, 252, 255);
            for (int t = 0; t < tiers; t++)
            {
                float f0 = t / (float)tiers;
                float f1 = (t + 1) / (float)tiers;
                Color c0 = Color.Lerp(rockBase, snowCap, f0 * f0);
                Color c1 = Color.Lerp(rockBase, snowCap, f1 * f1);
                for (int s = 0; s < sides; s++)
                {
                    int sn = (s + 1) % sides;
                    Vector3 p00 = ringPos[t, s];
                    Vector3 p10 = ringPos[t, sn];
                    Vector3 p11 = ringPos[t + 1, sn];
                    Vector3 p01 = ringPos[t + 1, s];
                    var v00 = new TerrainVertex(p00, c0, ringNorm[t, s], new Vector2(p00.X * uvScale, p00.Y * uvScale));
                    var v10 = new TerrainVertex(p10, c0, ringNorm[t, sn], new Vector2(p10.X * uvScale, p10.Y * uvScale));
                    var v11 = new TerrainVertex(p11, c1, ringNorm[t + 1, sn], new Vector2(p11.X * uvScale, p11.Y * uvScale));
                    var v01 = new TerrainVertex(p01, c1, ringNorm[t + 1, s], new Vector2(p01.X * uvScale, p01.Y * uvScale));
                    obsVerts.Add(v00); obsVerts.Add(v10); obsVerts.Add(v11);
                    obsVerts.Add(v00); obsVerts.Add(v11); obsVerts.Add(v01);
                }
            }
            // Cap peak naturally
            Vector3 apex = new(sx + leanX, baseY + height + 2f, sz + leanZ);
            var vApex = new TerrainVertex(apex, snowCap, Vector3.Up, new Vector2(apex.X * uvScale, apex.Z * uvScale));
            for (int s = 0; s < sides; s++)
            {
                int sn = (s + 1) % sides;
                Vector3 p0 = ringPos[tiers, s];
                Vector3 p1 = ringPos[tiers, sn];
                obsVerts.Add(new TerrainVertex(p0, snowCap, ringNorm[tiers, s], new Vector2(p0.X * uvScale, p0.Z * uvScale)));
                obsVerts.Add(new TerrainVertex(p1, snowCap, ringNorm[tiers, sn], new Vector2(p1.X * uvScale, p1.Z * uvScale)));
                obsVerts.Add(vApex);
            }
        }

        // 320 Natural Snow-Frosted Alpine Pine Trees scattered organically along the lower mountain slopes!
        for (int p = 0; p < 320; p++)
        {
            float px = (float)(rng.NextDouble() * 3800.0 - 1900.0);
            float pz = (float)(rng.NextDouble() * 3800.0 - 1900.0);
            float py = GetSnowMountainHeight(px, pz);
            // Grow pines on gentle snow slopes above the frozen lake and below the jagged alpine treeline
            if (py < 34f || py > 340f)
                continue;
            float slope = MathF.Abs(GetSnowMountainHeight(px + 12f, pz) - py)
                + MathF.Abs(GetSnowMountainHeight(px, pz + 12f) - py);
            if (slope > 16f)
                continue;

            float scale = 1.15f + (float)rng.NextDouble() * 1.45f;
            float trunkH = 9f * scale;
            // Alpha = 0 marks foliage so Terrain.fx gives dark evergreen undersides + soft snow-dusted tops!
            Color pineDark = new(24, 58, 44, 0);
            Color pineSnow = new(220, 236, 248, 0);
            Color bark = new(66, 48, 38, 0);

            // Trunk (6-sided)
            const int tSides = 6;
            for (int s = 0; s < tSides; s++)
            {
                float a0 = MathHelper.TwoPi * s / tSides;
                float a1 = MathHelper.TwoPi * (s + 1) / tSides;
                float tr = 1.6f * scale;
                Vector3 n0 = new(MathF.Cos(a0), 0f, MathF.Sin(a0));
                Vector3 n1 = new(MathF.Cos(a1), 0f, MathF.Sin(a1));
                Vector3 b0 = new(px + n0.X * tr, py - 2f, pz + n0.Z * tr);
                Vector3 b1 = new(px + n1.X * tr, py - 2f, pz + n1.Z * tr);
                Vector3 u0 = new(px + n0.X * (tr * 0.6f), py + trunkH, pz + n0.Z * (tr * 0.6f));
                Vector3 u1 = new(px + n1.X * (tr * 0.6f), py + trunkH, pz + n1.Z * (tr * 0.6f));
                obsVerts.Add(new TerrainVertex(b0, bark, n0, Vector2.Zero));
                obsVerts.Add(new TerrainVertex(b1, bark, n1, Vector2.Zero));
                obsVerts.Add(new TerrainVertex(u1, bark, n1, Vector2.Zero));
                obsVerts.Add(new TerrainVertex(b0, bark, n0, Vector2.Zero));
                obsVerts.Add(new TerrainVertex(u1, bark, n1, Vector2.Zero));
                obsVerts.Add(new TerrainVertex(u0, bark, n0, Vector2.Zero));
            }

            // 3 layered snow-frosted evergreen bough tiers (8-sided smooth normals!)
            for (int tier = 0; tier < 3; tier++)
            {
                float ty = py + (6.5f + tier * 7.5f) * scale;
                float th = (12.5f - tier * 1.8f) * scale;
                float tr = (9.8f - tier * 2.5f) * scale;
                Vector3 tip = new(px, ty + th, pz);
                const int bSides = 8;
                for (int s = 0; s < bSides; s++)
                {
                    float a0 = MathHelper.TwoPi * s / bSides + tier * 0.4f;
                    float a1 = MathHelper.TwoPi * (s + 1) / bSides + tier * 0.4f;
                    Vector3 n0 = Vector3.Normalize(new Vector3(MathF.Cos(a0), 0.58f, MathF.Sin(a0)));
                    Vector3 n1 = Vector3.Normalize(new Vector3(MathF.Cos(a1), 0.58f, MathF.Sin(a1)));
                    Vector3 p0 = new(px + MathF.Cos(a0) * tr, ty, pz + MathF.Sin(a0) * tr);
                    Vector3 p1 = new(px + MathF.Cos(a1) * tr, ty, pz + MathF.Sin(a1) * tr);
                    obsVerts.Add(new TerrainVertex(p0, pineDark, n0, Vector2.Zero));
                    obsVerts.Add(new TerrainVertex(p1, pineDark, n1, Vector2.Zero));
                    obsVerts.Add(new TerrainVertex(tip, pineSnow, Vector3.Up, Vector2.Zero));
                }
            }
        }

        snowObstaclesBuffer?.Dispose();
        snowObstaclesBuffer = CreateTerrainVertexBuffer(obsVerts.ToArray(), out snowObstacleChunks);
    }

    private void DrawSnowWorld()
    {
        EnsureSnowWorldAssets();

        Vector3 prevFog = effect.FogColor;
        Vector3 envDiffuse = new(0.95f, 0.98f, 1.05f);
        Vector3 envFog = new(0.76f, 0.84f, 0.93f);
        if (bossWorldDarken > 0.01f)
        {
            Vector3 stormTint = new(
                bossWorldTint.R / 255f,
                bossWorldTint.G / 255f,
                bossWorldTint.B / 255f);
            envDiffuse = Vector3.Lerp(envDiffuse,
                stormTint * 1.55f + new Vector3(0.18f, 0.14f, 0.18f), bossWorldDarken * 0.78f);
            envFog = Vector3.Lerp(envFog, stormTint * 1.20f + new Vector3(0.12f, 0.08f, 0.10f), bossWorldDarken * 0.80f);
        }

        effect.DiffuseColor = envDiffuse;
        effect.FogColor = envFog;
        DrawSky();
        DrawClouds();

        // Render high-res organic Snowy Alpine Mountains & Pines using Terrain.fx (SnowAmount = 1.0f)!
        ConfigureTerrainEffect();
        terrainEffect.Parameters["World"].SetValue(Matrix.Identity);
        terrainEffect.Parameters["WorldInverseTranspose"].SetValue(Matrix.Identity);
        GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;
        RasterizerState prevRast = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;

        GraphicsDevice.SetVertexBuffer(snowTerrainBuffer);
        foreach (EffectPass pass in terrainEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            foreach (TerrainChunkRange chunk in snowTerrainChunks)
            {
                if (cameraFrustum.Contains(chunk.Bounds) == ContainmentType.Disjoint)
                    continue;
                GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, chunk.StartVertex, chunk.VertexCount / 3);
            }
        }

        if (snowObstaclesBuffer is not null && snowObstacleChunks.Length > 0)
        {
            GraphicsDevice.SetVertexBuffer(snowObstaclesBuffer);
            foreach (EffectPass pass in terrainEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                foreach (TerrainChunkRange chunk in snowObstacleChunks)
                {
                    if (cameraFrustum.Contains(chunk.Bounds) == ContainmentType.Disjoint)
                        continue;
                    GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, chunk.StartVertex, chunk.VertexCount / 3);
                }
            }
        }

        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.RasterizerState = prevRast;

        effect.DiffuseColor = Vector3.One;
        battlefield.DrawCarriersOnly(GraphicsDevice, effect, view, projection);
        DrawSkyCarrierAnimations();
        effect.FogColor = prevFog;
    }

    private void EnsureSnowFlakes()
    {
        if (snowFlakes.Length > 0)
            return;

        var rng = new Random(20202);
        snowFlakes = new SnowFlake[320];
        for (int i = 0; i < snowFlakes.Length; i++)
        {
            snowFlakes[i] = new SnowFlake
            {
                Offset = new Vector3(
                    (float)(rng.NextDouble() * 260.0 - 130.0),
                    (float)(rng.NextDouble() * 170.0 - 85.0),
                    (float)(rng.NextDouble() * 260.0 - 130.0)),
                FallSpeed = 18f + (float)rng.NextDouble() * 22f,
                Size = 0.42f + (float)rng.NextDouble() * 0.56f,
                Phase = (float)(rng.NextDouble() * MathHelper.TwoPi)
            };
        }
    }

    private void UpdateAndDrawFallingSnow(float delta)
    {
        if (!IsSnowMap)
            return;

        EnsureSnowFlakes();

        float blizzardMul = 1f + bossWorldDarken * 2.6f;
        float windX = (16f + MathF.Sin(elapsed * 0.55f) * 9f) * blizzardMul;
        float windZ = (10f + MathF.Cos(elapsed * 0.42f) * 7f) * blizzardMul;

        List<VertexPositionColor> verts = dynamicVertices;
        verts.Clear();

        Vector3 camFwd = Forward(player.Yaw, player.Pitch);
        Vector3 camRight = Vector3.Cross(camFwd, Vector3.Up);
        if (camRight.LengthSquared() < 0.001f) camRight = Vector3.UnitX;
        else camRight.Normalize();
        Vector3 camUp = Vector3.Normalize(Vector3.Cross(camRight, camFwd));

        const float halfX = 130f;
        const float halfY = 85f;
        const float halfZ = 130f;

        for (int i = 0; i < snowFlakes.Length; i++)
        {
            ref SnowFlake f = ref snowFlakes[i];
            float flutter = MathF.Sin(elapsed * 2.8f + f.Phase) * 6.5f;
            f.Offset.X += (windX + flutter) * delta;
            f.Offset.Y -= f.FallSpeed * (1f + bossWorldDarken * 0.65f) * delta;
            f.Offset.Z += (windZ + MathF.Cos(elapsed * 2.3f + f.Phase) * 5.0f) * delta;

            if (f.Offset.X > halfX) f.Offset.X -= halfX * 2f;
            else if (f.Offset.X < -halfX) f.Offset.X += halfX * 2f;
            if (f.Offset.Y < -halfY) f.Offset.Y += halfY * 2f;
            else if (f.Offset.Y > halfY) f.Offset.Y -= halfY * 2f;
            if (f.Offset.Z > halfZ) f.Offset.Z -= halfZ * 2f;
            else if (f.Offset.Z < -halfZ) f.Offset.Z += halfZ * 2f;

            Vector3 worldPos = cameraPosition + f.Offset;
            float distSq = f.Offset.LengthSquared();
            if (distSq < 9f * 9f)
                continue;

            float alpha = MathHelper.Clamp(1f - MathF.Sqrt(distSq) / 145f, 0.18f, 0.94f);
            byte a = (byte)(225f * alpha);
            AddGlowDisc(verts, worldPos, camRight, camUp, f.Size, f.Size,
                Rgba(240, 248, 255, a), Rgba(210, 232, 252, 0), 8);
        }

        if (verts.Count > 0)
            DrawAdditiveTriangles(verts);
    }
}
