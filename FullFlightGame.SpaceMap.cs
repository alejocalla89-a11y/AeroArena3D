using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private sealed class SpaceMeteorite
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 SpinAxis;
        public float SpinAngle;
        public float SpinSpeed;
        public float Radius;
        public bool IsKiller;
        public int Hull;
        public float Age;
        public float MaxAge;
        public bool Alive = true;
    }

    private bool IsSpaceMap =>
        (menuScreen == MenuScreen.Intro && introDimension == 2)
        || (menuScreen != MenuScreen.Intro && currentGameMode == GameMode.Campaign && campaignMissionIndex == 2);

    private VertexBuffer? spaceStarBuffer;
    private int spaceStarVertexCount;
    private VertexBuffer? spaceNebulaBuffer;
    private int spaceNebulaVertexCount;
    private VertexBuffer? spacePlanetBuffer;
    private int spacePlanetVertexCount;
    private VertexBuffer? meteoriteMeshBuffer;
    private int meteoriteMeshVertexCount;
    private readonly List<SpaceMeteorite> spaceMeteorites = new(96);
    private float spaceKillerMeteorCooldown = 5.5f;

    private void EnsureSpaceAssets()
    {
        if (spaceStarBuffer is null)
            BuildSpaceStarfieldAndPlanet();
        if (meteoriteMeshBuffer is null)
            BuildMeteoriteMeshBuffer();
    }

    private void ResetSpaceMeteoriteField()
    {
        EnsureSpaceAssets();
        spaceMeteorites.Clear();
        spaceKillerMeteorCooldown = 4.8f;

        // Spawn 68 floating, slowly drifting & tumbling 3D rocky asteroids around the orbital arena
        for (int i = 0; i < 68; i++)
        {
            float ang = (float)(random.NextDouble() * MathHelper.TwoPi);
            float dist = 260f + (float)random.NextDouble() * 1850f;
            float y = 160f + (float)random.NextDouble() * 980f;
            Vector3 pos = new(MathF.Cos(ang) * dist, y, MathF.Sin(ang) * dist);
            if (Vector3.DistanceSquared(pos, player.Position) < 260f * 260f)
                pos.Y += 280f;

            Vector3 drift = new(
                (float)(random.NextDouble() * 2.0 - 1.0) * 62f,
                (float)(random.NextDouble() * 2.0 - 1.0) * 22f,
                (float)(random.NextDouble() * 2.0 - 1.0) * 62f);
            Vector3 axis = Vector3.Normalize(new Vector3(
                (float)(random.NextDouble() * 2.0 - 1.0) + 0.1f,
                (float)(random.NextDouble() * 2.0 - 1.0) + 0.2f,
                (float)(random.NextDouble() * 2.0 - 1.0) + 0.1f));
            float radius = 14f + (float)random.NextDouble() * 34f;
            spaceMeteorites.Add(new SpaceMeteorite
            {
                Position = pos,
                Velocity = drift,
                SpinAxis = axis,
                SpinAngle = (float)(random.NextDouble() * MathHelper.TwoPi),
                SpinSpeed = 0.25f + (float)random.NextDouble() * 0.9f,
                Radius = radius,
                IsKiller = false,
                Hull = (int)(radius * 2.5f),
                Alive = true
            });
        }
    }

    private void SpawnKillerMeteorite(Vector3? customOrigin = null, float speedMul = 1f)
    {
        if (!player.Alive)
            return;

        Vector3 pFwd = Forward(player.Yaw, player.Pitch);
        Vector3 pRight = Vector3.Normalize(Vector3.Cross(pFwd, Vector3.Up));
        Vector3 origin;
        if (customOrigin.HasValue)
        {
            origin = customOrigin.Value;
        }
        else
        {
            float side = (float)(random.NextDouble() * 2.0 - 1.0) * 420f;
            float height = (float)(random.NextDouble() * 2.0 - 1.0) * 220f + 80f;
            origin = player.Position + pFwd * 920f + pRight * side + Vector3.Up * height;
        }

        Vector3 intercept = player.Position + player.Velocity * 0.92f;
        Vector3 dir = intercept - origin;
        if (dir.LengthSquared() < 1f) dir = -pFwd;
        else dir.Normalize();

        float speed = (520f + (float)random.NextDouble() * 160f) * speedMul;
        Vector3 axis = Vector3.Normalize(new Vector3(
            (float)(random.NextDouble() * 2.0 - 1.0) + 0.2f,
            (float)(random.NextDouble() * 2.0 - 1.0) + 0.3f,
            (float)(random.NextDouble() * 2.0 - 1.0) + 0.2f));

        spaceMeteorites.Add(new SpaceMeteorite
        {
            Position = origin,
            Velocity = dir * speed,
            SpinAxis = axis,
            SpinAngle = 0f,
            SpinSpeed = 2.6f + (float)random.NextDouble() * 2.2f,
            Radius = 15f + (float)random.NextDouble() * 10f,
            IsKiller = true,
            Hull = 48,
            Age = 0f,
            MaxAge = 9.5f,
            Alive = true
        });
    }

    private void UpdateSpaceMeteorites(float delta)
    {
        if (!IsSpaceMap)
            return;

        if (spaceMeteorites.Count == 0)
            ResetSpaceMeteoriteField();

        if (!IsCampaignCinematic && player.Alive)
        {
            spaceKillerMeteorCooldown -= delta;
            if (spaceKillerMeteorCooldown <= 0f)
            {
                bool bossActive = campaignPhase == CampaignPhase.BossCombat;
                spaceKillerMeteorCooldown = bossActive
                    ? (bossCombatPhase >= 3 ? 3.2f : 4.5f)
                    : 5.8f;
                SpawnKillerMeteorite(speedMul: bossActive ? 1.15f : 0.95f);
            }
        }

        for (int i = spaceMeteorites.Count - 1; i >= 0; i--)
        {
            SpaceMeteorite m = spaceMeteorites[i];
            if (!m.Alive)
            {
                spaceMeteorites.RemoveAt(i);
                continue;
            }

            m.Age += delta;
            m.SpinAngle += m.SpinSpeed * delta;

            // During Hyperion's specials, nearby ambient asteroids visibly swirl & accelerate!
            if (!m.IsKiller && activeBoss is { Alive: true } && (bossSpecialCharge > 0f || bossActiveSpecialTimer > 0f))
            {
                Vector3 toBoss = activeBoss.Position - m.Position;
                float d = toBoss.Length();
                if (d > 110f && d < 1100f)
                {
                    Vector3 radial = toBoss / d;
                    Vector3 swirl = Vector3.Cross(radial, Vector3.Up);
                    m.Position += (radial * 45f + swirl * 65f) * delta;
                }
            }

            m.Position += m.Velocity * delta;

            if (m.IsKiller)
            {
                if (player.Alive && m.Age < 2.4f)
                {
                    Vector3 toP = player.Position - m.Position;
                    if (toP.LengthSquared() > 160f * 160f)
                    {
                        float spd = m.Velocity.Length();
                        Vector3 desired = Vector3.Normalize(toP);
                        Vector3 cur = m.Velocity / MathF.Max(1f, spd);
                        m.Velocity = Vector3.Normalize(Vector3.Lerp(cur, desired, 0.9f * delta)) * spd;
                    }
                }

                if (m.Age >= m.MaxAge)
                {
                    spaceMeteorites.RemoveAt(i);
                    continue;
                }
            }
            else
            {
                if (m.Position.X > 2300f) m.Position.X = -2300f;
                else if (m.Position.X < -2300f) m.Position.X = 2300f;
                if (m.Position.Z > 2300f) m.Position.Z = -2300f;
                else if (m.Position.Z < -2300f) m.Position.Z = 2300f;
                if (m.Position.Y > 1250f) m.Position.Y = 180f;
                else if (m.Position.Y < 140f) m.Position.Y = 1200f;
            }

            if (player.Alive && !IsCampaignCinematic)
            {
                float hitR = m.Radius + 5.0f;
                Vector3 diff = player.Position - m.Position;
                if (diff.LengthSquared() < hitR * hitR)
                {
                    Vector3 nrm = diff.LengthSquared() > 0.01f ? Vector3.Normalize(diff) : Vector3.Up;
                    player.Position = m.Position + nrm * (hitR + 6f);
                    CreateMissileImpact(m.Position + nrm * m.Radius, nrm, elapsed * 13f);
                    audio?.PlayExplosion(m.Position);
                    TriggerCameraShake(0.95f, 0.44f);
                    damageFlashRemaining = 0.55f;

                    if (player.InvulnerableRemaining <= 0f)
                    {
                        int dmg = m.IsKiller ? 38 : 30;
                        player.Hull -= dmg;
                        if (player.Hull <= 0)
                            CrashAircraft(player, activeBoss);
                    }

                    if (m.IsKiller)
                    {
                        spaceMeteorites.RemoveAt(i);
                        continue;
                    }
                }
            }
        }
    }

    private bool TryHitSpaceMeteorite(Vector3 start, Vector3 end, bool isPlayerShot, int damage, out Vector3 hitPoint)
    {
        hitPoint = Vector3.Zero;
        if (!IsSpaceMap)
            return false;

        Vector3 seg = end - start;
        float segLenSq = seg.LengthSquared();
        if (segLenSq < 0.0001f)
            return false;

        for (int i = spaceMeteorites.Count - 1; i >= 0; i--)
        {
            SpaceMeteorite m = spaceMeteorites[i];
            if (!m.Alive) continue;
            float t = MathHelper.Clamp(Vector3.Dot(m.Position - start, seg) / segLenSq, 0f, 1f);
            Vector3 closest = start + seg * t;
            float r = m.Radius + 2.4f;
            if (Vector3.DistanceSquared(closest, m.Position) <= r * r)
            {
                hitPoint = closest;
                if (isPlayerShot)
                {
                    m.Hull -= damage;
                    hitMarkerRemaining = 0.12f;
                    hitMarkerKill = false;
                    audio?.PlayHitMarker();
                    if (m.Hull <= 0)
                    {
                        CreateMissileImpact(m.Position, Vector3.Up, elapsed * 17f);
                        audio?.PlayExplosion(m.Position);
                        score += m.IsKiller ? 75 : 30;
                        hitMarkerKill = true;
                        m.Alive = false;
                    }
                }
                return true;
            }
        }
        return false;
    }

    private void BuildSpaceStarfieldAndPlanet()
    {
        // 1. Crisp Starfield (smooth 4-point diamond stars & soft glows — ZERO chunky squares!)
        var stars = new List<VertexPositionColor>(9000);
        var rng = new Random(30303);
        Color[] starPalette =
        {
            Rgb(248, 250, 255),
            Rgb(172, 224, 255),
            Rgb(255, 234, 192),
            Rgb(222, 184, 255),
            Rgb(144, 246, 255)
        };

        const float skyR = 7200f;
        for (int i = 0; i < 680; i++)
        {
            float u = (float)(rng.NextDouble() * 2.0 - 1.0);
            float phi = (float)(rng.NextDouble() * MathHelper.TwoPi);
            float s = MathF.Sqrt(MathF.Max(0f, 1f - u * u));
            Vector3 dir = new(s * MathF.Cos(phi), u, s * MathF.Sin(phi));
            Vector3 pos = dir * skyR;
            Vector3 side = Vector3.Cross(dir, MathF.Abs(dir.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY);
            side.Normalize();
            Vector3 up = Vector3.Normalize(Vector3.Cross(side, dir));
            Color col = starPalette[i % starPalette.Length];

            // Soft radial circular star (6-sided feathered disc — zero hard square edges!)
            float sz = (i % 11 == 0) ? 24f : (8f + (float)rng.NextDouble() * 10f);
            AddGlowDisc(stars, pos, side, up, sz, sz,
                Rgba(col.R, col.G, col.B, 255), Rgba(col.R, col.G, col.B, 0), 6);
            // Bright stars get delicate 4-point diffraction spikes
            if (i % 17 == 0)
            {
                AddGlowDisc(stars, pos, side, up, sz * 2.8f, sz * 0.35f,
                    Rgba(col.R, col.G, col.B, 175), Rgba(col.R, col.G, col.B, 0), 4);
                AddGlowDisc(stars, pos, side, up, sz * 0.35f, sz * 2.8f,
                    Rgba(col.R, col.G, col.B, 175), Rgba(col.R, col.G, col.B, 0), 4);
            }
        }
        spaceStarVertexCount = stars.Count;
        spaceStarBuffer = CreateVertexBuffer(stars.ToArray());

        // 2. Smooth Feathered Additive Cosmic Nebulae + Distant Solar Corona (ZERO rectangles!)
        var nebulae = new List<VertexPositionColor>(6000);
        Color[] nebColors =
        {
            Rgba(92, 34, 158, 56),   // Deep amethyst nebula
            Rgba(28, 86, 148, 48),   // Cosmic sapphire nebula
            Rgba(148, 38, 128, 44),  // Magenta stardust
            Rgba(34, 128, 156, 42)   // Cyan ionized gas
        };

        // Sweeping diagonal Milky Way galactic band made of 44 overlapping soft radial clouds
        for (int n = 0; n < 44; n++)
        {
            float a = MathHelper.TwoPi * n / 44f;
            float elev = MathF.Sin(a * 1.0f + 0.4f) * 0.42f + (float)(rng.NextDouble() * 0.14 - 0.07);
            Vector3 dir = Vector3.Normalize(new Vector3(MathF.Cos(a) * MathF.Cos(elev), MathF.Sin(elev), MathF.Sin(a) * MathF.Cos(elev)));
            Vector3 pos = dir * (skyR * 0.94f);
            Vector3 right = Vector3.Normalize(Vector3.Cross(MathF.Abs(dir.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, dir));
            Vector3 up = Vector3.Normalize(Vector3.Cross(dir, right));
            float rx = 1150f + (float)rng.NextDouble() * 850f;
            float ry = 560f + (float)rng.NextDouble() * 480f;
            Color c = nebColors[n % nebColors.Length];
            AddGlowDisc(nebulae, pos, right, up, rx, ry, c, Rgba(c.R, c.G, c.B, 0), 14);
        }

        // Distant Binary Star / Crimson-Gold Solar Corona on opposite horizon
        Vector3 sunDir = Vector3.Normalize(new Vector3(0.72f, 0.36f, 0.59f));
        Vector3 sunPos = sunDir * (skyR * 0.90f);
        Vector3 sunR = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, sunDir));
        Vector3 sunU = Vector3.Normalize(Vector3.Cross(sunDir, sunR));
        AddGlowDisc(nebulae, sunPos, sunR, sunU, 1450f, 1450f, Rgba(255, 118, 62, 62), Rgba(180, 42, 24, 0), 18);
        AddGlowDisc(nebulae, sunPos, sunR, sunU, 540f, 540f, Rgba(255, 206, 128, 165), Rgba(255, 110, 48, 0), 16);
        AddGlowDisc(nebulae, sunPos, sunR, sunU, 190f, 190f, Rgba(255, 250, 232, 255), Rgba(255, 210, 140, 0), 14);

        // Planetary atmospheric limb glow around the Ringed Gas Giant!
        Vector3 pDir = Vector3.Normalize(new Vector3(-2900f, 1350f, -3900f));
        Vector3 pR = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, pDir));
        Vector3 pU = Vector3.Normalize(Vector3.Cross(pDir, pR));
        Vector3 pGlowPos = new(-2900f, 1350f, -3900f);
        AddGlowDisc(nebulae, pGlowPos, pR, pU, 1180f, 1180f,
            Rgba(124, 152, 255, 88), Rgba(84, 48, 178, 0), 32);

        spaceNebulaVertexCount = nebulae.Count;
        spaceNebulaBuffer = CreateVertexBuffer(nebulae.ToArray());

        // 3. Massive Ringed Gas Giant Planet + Companion Moon (smooth shaded spheres & curved rings)
        var planet = new List<VertexPositionColor>(4200);
        Vector3 pCenter = new(-2900f, 1350f, -3900f);
        const float pRad = 860f;
        const int latSegs = 14;
        const int lonSegs = 24;
        Vector3 lightDir = Vector3.Normalize(new Vector3(0.65f, 0.55f, 0.52f));

        for (int lat = 0; lat < latSegs; lat++)
        {
            float t0 = -MathHelper.PiOver2 + MathHelper.Pi * lat / latSegs;
            float t1 = -MathHelper.PiOver2 + MathHelper.Pi * (lat + 1) / latSegs;
            Color band0 = Color.Lerp(Rgb(52, 32, 108), Rgb(134, 92, 212), 0.5f + 0.5f * MathF.Sin(lat * 1.45f));
            Color band1 = Color.Lerp(Rgb(52, 32, 108), Rgb(134, 92, 212), 0.5f + 0.5f * MathF.Sin((lat + 1) * 1.45f));

            for (int lon = 0; lon < lonSegs; lon++)
            {
                float p0 = MathHelper.TwoPi * lon / lonSegs;
                float p1 = MathHelper.TwoPi * (lon + 1) / lonSegs;
                Vector3 n00 = new(MathF.Cos(t0) * MathF.Cos(p0), MathF.Sin(t0), MathF.Cos(t0) * MathF.Sin(p0));
                Vector3 n10 = new(MathF.Cos(t0) * MathF.Cos(p1), MathF.Sin(t0), MathF.Cos(t0) * MathF.Sin(p1));
                Vector3 n11 = new(MathF.Cos(t1) * MathF.Cos(p1), MathF.Sin(t1), MathF.Cos(t1) * MathF.Sin(p1));
                Vector3 n01 = new(MathF.Cos(t1) * MathF.Cos(p0), MathF.Sin(t1), MathF.Cos(t1) * MathF.Sin(p0));

                Color Shade(Vector3 n, Color baseCol)
                {
                    float lit = MathHelper.Clamp(0.14f + MathF.Max(0f, Vector3.Dot(n, lightDir)) * 0.96f, 0.12f, 1.1f);
                    return new Color(
                        (byte)Math.Clamp((int)(baseCol.R * lit), 0, 255),
                        (byte)Math.Clamp((int)(baseCol.G * lit), 0, 255),
                        (byte)Math.Clamp((int)(baseCol.B * lit), 0, 255));
                }

                AddColoredQuad(planet,
                    pCenter + n00 * pRad, pCenter + n10 * pRad,
                    pCenter + n11 * pRad, pCenter + n01 * pRad,
                    Shade(n00, band0), Shade(n10, band0),
                    Shade(n11, band1), Shade(n01, band1));
            }
        }

        // Smooth curved planetary rings (inner bright cyan-ice ring + outer amethyst ring)
        Vector3 ringX = Vector3.Normalize(new Vector3(0.92f, 0.24f, -0.30f));
        Vector3 ringZ = Vector3.Normalize(new Vector3(0.26f, -0.42f, 0.87f));
        const int ringSegs = 48;
        for (int i = 0; i < ringSegs; i++)
        {
            float a0 = MathHelper.TwoPi * i / ringSegs;
            float a1 = MathHelper.TwoPi * (i + 1) / ringSegs;
            Vector3 d0 = ringX * MathF.Cos(a0) + ringZ * MathF.Sin(a0);
            Vector3 d1 = ringX * MathF.Cos(a1) + ringZ * MathF.Sin(a1);
            AddColoredQuad(planet,
                pCenter + d0 * (pRad * 1.28f), pCenter + d1 * (pRad * 1.28f),
                pCenter + d1 * (pRad * 1.68f), pCenter + d0 * (pRad * 1.68f),
                Rgb(118, 198, 238), Rgb(118, 198, 238), Rgb(178, 134, 232), Rgb(178, 134, 232));
            AddColoredQuad(planet,
                pCenter + d0 * (pRad * 1.78f), pCenter + d1 * (pRad * 1.78f),
                pCenter + d1 * (pRad * 2.18f), pCenter + d0 * (pRad * 2.18f),
                Rgb(142, 92, 206), Rgb(142, 92, 206), Rgb(62, 42, 108), Rgb(62, 42, 108));
        }

        spacePlanetVertexCount = planet.Count;
        spacePlanetBuffer = CreateVertexBuffer(planet.ToArray());
    }

    private void BuildMeteoriteMeshBuffer()
    {
        // High-res smooth-shaded craggy asteroid with realistic crater hollows & mineral rim lighting!
        var verts = new List<VertexPositionColor>(2400);
        const int latSegs = 10;
        const int lonSegs = 14;
        Vector3 sunDir = Vector3.Normalize(new Vector3(0.65f, 0.55f, 0.52f));

        Vector3 SampleRock(float lat, float lon)
        {
            float cx = MathF.Cos(lat) * MathF.Cos(lon);
            float cy = MathF.Sin(lat);
            float cz = MathF.Cos(lat) * MathF.Sin(lon);
            float crag = 1.0f
                + 0.18f * MathF.Sin(cx * 3.8f + cy * 2.9f)
                + 0.13f * MathF.Cos(cz * 4.9f - cx * 2.5f)
                + 0.09f * MathF.Sin(cy * 6.1f + cz * 3.9f);
            // Organic crater depressions
            float c1 = MathF.Max(0f, 0.42f - Vector3.Distance(new Vector3(cx, cy, cz), Vector3.Normalize(new Vector3(0.6f, 0.4f, 0.5f))));
            float c2 = MathF.Max(0f, 0.36f - Vector3.Distance(new Vector3(cx, cy, cz), Vector3.Normalize(new Vector3(-0.5f, -0.3f, 0.6f))));
            crag -= (c1 * c1 * 1.4f + c2 * c2 * 1.3f);
            return new Vector3(cx * crag, cy * crag * 0.86f, cz * crag);
        }

        Color ShadeVert(Vector3 v)
        {
            Vector3 n = Vector3.Normalize(v);
            float ndl = MathF.Max(0f, Vector3.Dot(n, sunDir));
            float backRim = MathF.Pow(MathF.Max(0f, -Vector3.Dot(n, sunDir)), 2f) * 0.22f;
            float lit = 0.28f + ndl * 0.88f + backRim;
            float mineral = 0.88f + 0.12f * MathF.Sin(v.X * 6f + v.Y * 5f + v.Z * 4f);
            return new Color(
                (byte)Math.Clamp((int)(134f * lit * mineral), 28, 232),
                (byte)Math.Clamp((int)(124f * lit * mineral), 26, 220),
                (byte)Math.Clamp((int)(146f * lit * mineral), 36, 240));
        }

        for (int lat = 0; lat < latSegs; lat++)
        {
            float t0 = -MathHelper.PiOver2 + MathHelper.Pi * lat / latSegs;
            float t1 = -MathHelper.PiOver2 + MathHelper.Pi * (lat + 1) / latSegs;
            for (int lon = 0; lon < lonSegs; lon++)
            {
                float p0 = MathHelper.TwoPi * lon / lonSegs;
                float p1 = MathHelper.TwoPi * (lon + 1) / lonSegs;
                Vector3 v00 = SampleRock(t0, p0);
                Vector3 v10 = SampleRock(t0, p1);
                Vector3 v11 = SampleRock(t1, p1);
                Vector3 v01 = SampleRock(t1, p0);
                AddColoredQuad(verts, v00, v10, v11, v01,
                    ShadeVert(v00), ShadeVert(v10), ShadeVert(v11), ShadeVert(v01));
            }
        }

        meteoriteMeshVertexCount = verts.Count;
        meteoriteMeshBuffer = CreateVertexBuffer(verts.ToArray());
    }

    private void DrawSpaceEnvironment()
    {
        EnsureSpaceAssets();

        RasterizerState prevRast = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        effect.FogEnabled = false;
        effect.World = Matrix.CreateTranslation(cameraPosition);
        effect.View = view;
        effect.Projection = projection;

        // 1. Smooth Additive Cosmic Nebulae + Distant Solar Corona (pulses brighter during Hyperion specials!)
        GraphicsDevice.BlendState = BlendState.Additive;
        float nebBoost = 1f + bossWorldDarken * 0.75f;
        effect.DiffuseColor = new Vector3(nebBoost, nebBoost * 0.92f, nebBoost * 1.15f);
        GraphicsDevice.SetVertexBuffer(spaceNebulaBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, spaceNebulaVertexCount / 3);
        }

        // 2. Soft Feathered Starfield (Additive — crisp circular stars & diffraction spikes!)
        effect.DiffuseColor = Vector3.One;
        GraphicsDevice.SetVertexBuffer(spaceStarBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, spaceStarVertexCount / 3);
        }

        // 3. Distant Ringed Gas Giant Planet (Opaque)
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.SetVertexBuffer(spacePlanetBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, spacePlanetVertexCount / 3);
        }
        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;

        // 4. Floating & Rogue Killer 3D Meteorites
        List<VertexPositionColor> meteorGlow = dynamicVertices;
        meteorGlow.Clear();
        GraphicsDevice.SetVertexBuffer(meteoriteMeshBuffer);

        for (int i = 0; i < spaceMeteorites.Count; i++)
        {
            SpaceMeteorite m = spaceMeteorites[i];
            if (!m.Alive) continue;
            if (cameraFrustum.Contains(new BoundingSphere(m.Position, m.Radius * 2.2f))
                == ContainmentType.Disjoint)
                continue;

            Matrix world = Matrix.CreateScale(m.Radius)
                * Matrix.CreateFromAxisAngle(m.SpinAxis, m.SpinAngle)
                * Matrix.CreateTranslation(m.Position);
            effect.World = world;
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, meteoriteMeshVertexCount / 3);
            }

            if (m.IsKiller)
            {
                Vector3 toCam = cameraPosition - m.Position;
                if (toCam.LengthSquared() < 0.001f) toCam = Vector3.UnitZ;
                else toCam.Normalize();
                Vector3 camR = Vector3.Cross(Vector3.Up, toCam);
                if (camR.LengthSquared() < 0.001f) camR = Vector3.UnitX;
                else camR.Normalize();
                Vector3 camU = Vector3.Normalize(Vector3.Cross(toCam, camR));

                Vector3 velDir = m.Velocity.LengthSquared() > 1f
                    ? Vector3.Normalize(m.Velocity)
                    : Vector3.UnitZ;
                float pulse = 0.85f + 0.15f * MathF.Sin(elapsed * 22f + i);

                AddGlowDisc(meteorGlow, m.Position, camR, camU,
                    m.Radius * 2.4f * pulse, m.Radius * 2.4f * pulse,
                    Rgba(255, 198, 86, 220), Rgba(255, 62, 24, 0), 10);
                AddSoftBeam(meteorGlow, m.Position, m.Position - velDir * (m.Radius * 9.5f),
                    camU, m.Radius * 1.15f, m.Radius * 0.25f,
                    Rgba(255, 134, 42, 215), Rgba(255, 42, 18, 0));
                AddSoftBeam(meteorGlow, m.Position, m.Position - velDir * (m.Radius * 6.0f),
                    camR, m.Radius * 0.72f, m.Radius * 0.15f,
                    Rgba(255, 244, 178, 235), Rgba(255, 96, 32, 0));
            }
        }
        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.RasterizerState = prevRast;
        effect.FogEnabled = true;

        if (meteorGlow.Count > 0)
            DrawAdditiveTriangles(meteorGlow);
        effect.FogEnabled = false;
        battlefield.DrawCarriersOnly(GraphicsDevice, effect, view, projection);
        DrawSkyCarrierAnimations();
        effect.FogEnabled = true;
    }
}
