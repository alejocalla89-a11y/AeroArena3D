using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace AeroArena3D;

internal sealed class CityBattlefield
{
    private static readonly float[] TreeProfileHeights =
    {
        -12, 0, 14, 32, 56, 86, 122, 156, 172, 176, 188, 198, 208, 220, 232, 244,
        254, 262, 268, 272, 310, 380, 470, 565, 660, 750, 835, 905, 948, 972
    };
    private static readonly float[] TreeProfileRadii =
    {
        318, 298, 274, 248, 226, 210, 201, 197, 196, 195, 193, 191, 189, 187.5f, 185f, 182.5f,
        180.5f, 179.5f, 178.5f, 177.5f, 160, 140, 123, 111, 100, 86, 68, 46, 22, 4
    };

    private static readonly Building[] Buildings =
    {
        new(0, 0, 620, 620, 1100, true)
    };

    public readonly record struct CarrierSpawn(Vector3 Position, float Yaw, Color Accent);

    private readonly record struct SkyCarrier(
        int Slot,
        Vector3 Center,
        Vector3 Forward,
        Vector3 Right,
        float Yaw,
        Color Accent);

    private static readonly Color[] CarrierAccents =
    {
        new(84, 224, 255),  // Slot 1: Cyan (Player 1)
        new(255, 168, 68),  // Slot 2: Amber
        new(92, 236, 148),  // Slot 3: Emerald
        new(188, 128, 255), // Slot 4: Violet
        new(255, 96, 92),   // Slot 5: Crimson
        new(255, 224, 96)   // Slot 6: Gold
    };

    public readonly record struct CarrierVisual(
        int Slot,
        Vector3 Center,
        Vector3 Forward,
        Vector3 Right,
        Color Accent);

    private static readonly SkyCarrier[] SkyCarriers = BuildSkyCarriers();

    private static readonly CarrierVisual[] CarrierVisualList =
        SkyCarriers.Select(c => new CarrierVisual(c.Slot, c.Center, c.Forward, c.Right, c.Accent)).ToArray();

    public static IReadOnlyList<CarrierVisual> GetCarrierVisuals() => CarrierVisualList;

    public static int CarrierCount => SkyCarriers.Length;

    public static CarrierSpawn GetCarrierSpawn(int slotIndex)
    {
        SkyCarrier c = SkyCarriers[((slotIndex % SkyCarriers.Length) + SkyCarriers.Length) % SkyCarriers.Length];
        // Spawn smoothly above the mid-forward launch catapult strip, facing inward toward the World Tree
        Vector3 spawnPos = c.Center + Vector3.Up * 11.5f + c.Forward * 24f;
        return new CarrierSpawn(spawnPos, c.Yaw, c.Accent);
    }

    private static SkyCarrier[] BuildSkyCarriers()
    {
        const int count = 6;
        const float orbitRadius = 1480f;
        const float deckAltitude = 415f;
        var list = new SkyCarrier[count];
        for (int i = 0; i < count; i++)
        {
            // Place 6 carriers evenly every 60 degrees around the outer valley
            float angle = MathHelper.TwoPi * i / count - MathHelper.PiOver2;
            Vector3 center = new(MathF.Cos(angle) * orbitRadius, deckAltitude, MathF.Sin(angle) * orbitRadius);
            Vector3 forward = Vector3.Normalize(new Vector3(-center.X, 0f, -center.Z));
            Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.Up));
            float yaw = MathF.Atan2(forward.X, -forward.Z);
            list[i] = new SkyCarrier(i, center, forward, right, yaw, CarrierAccents[i]);
        }
        return list;
    }

    private VertexPositionColor[]? vertices;
    private readonly int primitiveCount;
    private readonly int carrierPrimitiveCount;
    private readonly BoundingFrustum drawFrustum = new(Matrix.Identity);
    private VertexBuffer? vertexBuffer;

    public CityBattlefield()
    {
        vertices = BuildGeometry(out carrierPrimitiveCount);
        primitiveCount = vertices.Length / 3;
    }

    public void LoadContent(GraphicsDevice graphicsDevice)
    {
        if (vertices is null || vertices.Length == 0)
            return;

        vertexBuffer = new VertexBuffer(
            graphicsDevice, typeof(VertexPositionColor), vertices.Length, BufferUsage.WriteOnly);
        vertexBuffer.SetData(vertices);
        vertices = null;
    }

    public bool IsClear(Vector3 position, float radius)
    {
        return Buildings.All(building => building.IsGiantTree
            ? !OverlapsTree(position.X, position.Z, radius, building)
            : !Overlaps(building, position.X, position.Z, radius));
    }

    public bool IsFlightPositionClear(Vector3 position, float radius)
    {
        foreach (SkyCarrier carrier in SkyCarriers)
        {
            if (OverlapsSkyCarrier(position, radius, carrier))
                return false;
        }
        return Buildings.All(building =>
        {
            if (building.IsGiantTree)
                return !OverlapsTreeAtHeight(position, radius, building);

            Vector3 nearest = new(
                MathHelper.Clamp(position.X, building.X - building.Width / 2, building.X + building.Width / 2),
                MathHelper.Clamp(position.Y, 0, CollisionHeight(building)),
                MathHelper.Clamp(position.Z, building.Z - building.Depth / 2, building.Z + building.Depth / 2));
            return Vector3.DistanceSquared(position, nearest) >= radius * radius;
        });
    }

    public bool ResolveShipCollision(ref Vector3 position, ref Vector3 velocity, float radius)
    {
        bool collided = false;
        for (int pass = 0; pass < 2; pass++)
        foreach (Building building in Buildings)
        {
            if (building.IsGiantTree)
            {
                if (!ResolveTreeCollision(ref position, ref velocity, radius, building))
                    continue;
                collided = true;
                continue;
            }

            float minX = building.X - building.Width / 2 - radius;
            float maxX = building.X + building.Width / 2 + radius;
            float minZ = building.Z - building.Depth / 2 - radius;
            float maxZ = building.Z + building.Depth / 2 + radius;
            if (position.X <= minX || position.X >= maxX || position.Z <= minZ || position.Z >= maxZ)
                continue;

            collided = true;
            float pushLeft = position.X - minX;
            float pushRight = maxX - position.X;
            float pushTop = position.Z - minZ;
            float pushBottom = maxZ - position.Z;
            float smallestPush = Math.Min(Math.Min(pushLeft, pushRight), Math.Min(pushTop, pushBottom));

            if (smallestPush == pushLeft)
            {
                position.X = minX;
                velocity.X = Math.Min(0, velocity.X);
            }
            else if (smallestPush == pushRight)
            {
                position.X = maxX;
                velocity.X = Math.Max(0, velocity.X);
            }
            else if (smallestPush == pushTop)
            {
                position.Z = minZ;
                velocity.Z = Math.Min(0, velocity.Z);
            }
            else
            {
                position.Z = maxZ;
                velocity.Z = Math.Max(0, velocity.Z);
            }
        }

        return collided;
    }

    public bool BlocksShot(Vector3 start, Vector3 end)
    {
        return Buildings.Any(building => SegmentIntersectsBuilding(start, end, building));
    }

    public bool TryGetFlightShotBlock(Vector3 start, Vector3 end, out float fraction)
    {
        fraction = float.MaxValue;
        foreach (SkyCarrier carrier in SkyCarriers)
        {
            if (TryGetCarrierSegmentIntersection(start, end, carrier, out float carrierFraction))
                fraction = Math.Min(fraction, carrierFraction);
        }
        foreach (Building building in Buildings)
        {
            if (building.IsGiantTree)
            {
                if (TryGetTreeSegmentIntersection(start, end, 0, building, out float treeFraction))
                    fraction = Math.Min(fraction, treeFraction);
                continue;
            }
            if (!TryGetSegmentIntersection(start, end, building, 0, out float hitFraction))
                continue;
            fraction = Math.Min(fraction, hitFraction);
        }

        return fraction < float.MaxValue;
    }

    public bool ResolveFlightCollision(ref Vector3 position, ref Vector3 velocity, float radius)
    {
        bool collided = false;
        for (int pass = 0; pass < 2; pass++)
        foreach (SkyCarrier carrier in SkyCarriers)
        {
            if (ResolveSkyCarrierCollision(ref position, ref velocity, radius, carrier))
                collided = true;
        }
        foreach (Building building in Buildings)
        {
            if (building.IsGiantTree)
            {
                if (!ResolveTreeCollision(ref position, ref velocity, radius, building))
                    continue;
                collided = true;
                continue;
            }

            Vector3 nearest = new(
                MathHelper.Clamp(position.X, building.X - building.Width / 2, building.X + building.Width / 2),
                MathHelper.Clamp(position.Y, 0, CollisionHeight(building)),
                MathHelper.Clamp(position.Z, building.Z - building.Depth / 2, building.Z + building.Depth / 2));
            Vector3 away = position - nearest;
            float distanceSquared = away.LengthSquared();
            if (distanceSquared >= radius * radius)
                continue;

            collided = true;
            Vector3 normal;
            if (distanceSquared > 0.0001f)
            {
                float distance = MathF.Sqrt(distanceSquared);
                normal = away / distance;
                position += normal * (radius - distance);
            }
            else
            {
                float left = position.X - (building.X - building.Width / 2);
                float right = building.X + building.Width / 2 - position.X;
                float down = position.Y;
                float up = CollisionHeight(building) - position.Y;
                float back = position.Z - (building.Z - building.Depth / 2);
                float front = building.Z + building.Depth / 2 - position.Z;
                float smallest = Math.Min(Math.Min(Math.Min(left, right), Math.Min(down, up)), Math.Min(back, front));

                if (smallest == down)
                {
                    normal = Vector3.Down;
                    position.Y = -radius;
                }
                else if (smallest == up)
                {
                    normal = Vector3.Up;
                    position.Y = CollisionHeight(building) + radius;
                }
                else if (smallest == left)
                {
                    normal = Vector3.Left;
                    position.X = building.X - building.Width / 2 - radius;
                }
                else if (smallest == right)
                {
                    normal = Vector3.Right;
                    position.X = building.X + building.Width / 2 + radius;
                }
                else if (smallest == back)
                {
                    normal = Vector3.Backward;
                    position.Z = building.Z - building.Depth / 2 - radius;
                }
                else
                {
                    normal = Vector3.Forward;
                    position.Z = building.Z + building.Depth / 2 + radius;
                }
            }

            float inwardSpeed = Vector3.Dot(velocity, normal);
            if (inwardSpeed < 0)
                velocity -= normal * inwardSpeed * 1.25f;
        }

        return collided;
    }

    public void Draw(GraphicsDevice graphicsDevice, BasicEffect effect, Matrix view, Matrix projection)
    {
        if (vertexBuffer is null)
            throw new InvalidOperationException("City battlefield content has not been loaded.");

        drawFrustum.Matrix = view * projection;
        if (drawFrustum.Contains(new BoundingSphere(new Vector3(0, 480, 0), 2150f))
            == ContainmentType.Disjoint)
            return;

        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        RasterizerState prevRasterizer = graphicsDevice.RasterizerState;
        graphicsDevice.RasterizerState = RasterizerState.CullNone;
        graphicsDevice.SetVertexBuffer(vertexBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, primitiveCount);
        }
        graphicsDevice.SetVertexBuffer(null);
        graphicsDevice.RasterizerState = prevRasterizer;
    }

    public void DrawCarriersOnly(GraphicsDevice graphicsDevice, BasicEffect effect, Matrix view, Matrix projection)
    {
        if (vertexBuffer is null || carrierPrimitiveCount <= 0)
            return;

        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        RasterizerState prevRasterizer = graphicsDevice.RasterizerState;
        graphicsDevice.RasterizerState = RasterizerState.CullNone;
        graphicsDevice.SetVertexBuffer(vertexBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, carrierPrimitiveCount);
        }
        graphicsDevice.SetVertexBuffer(null);
        graphicsDevice.RasterizerState = prevRasterizer;
    }

    public void Dispose()
    {
        vertexBuffer?.Dispose();
        vertexBuffer = null;
    }

    private static VertexPositionColor[] BuildGeometry(out int carrierPrimitives)
    {
        var geometry = new List<VertexPositionColor>();
        AddAllSkyCarriers(geometry);
        carrierPrimitives = geometry.Count / 3;
        foreach (Building building in Buildings)
        {
            if (building.IsGiantTree)
                AddGiantTree(geometry, building);
            else
                AddBuilding(geometry, building);
        }
        return geometry.ToArray();
    }

    private static void AddAllSkyCarriers(List<VertexPositionColor> geometry)
    {
        foreach (SkyCarrier carrier in SkyCarriers)
            AddSkyCarrier(geometry, carrier);
    }

    private static void AddSkyCarrier(List<VertexPositionColor> geometry, SkyCarrier carrier)
    {
        Vector3 c = carrier.Center;
        Vector3 f = carrier.Forward;
        Vector3 r = carrier.Right;
        Vector3 u = Vector3.Up;

        Vector3 Local(float lx, float ly, float lz) => c + r * lx + u * ly + f * lz;

        void AddPrism(
            float x0, float x1, float z0, float z1,
            float yBot, float yTop,
            float topInsetX0, float topInsetX1, float topInsetZ0, float topInsetZ1,
            Color topCol, Color sideCol, Color botCol)
        {
            Vector3 b00 = Local(x0, yBot, z0);
            Vector3 b10 = Local(x1, yBot, z0);
            Vector3 b11 = Local(x1, yBot, z1);
            Vector3 b01 = Local(x0, yBot, z1);

            Vector3 t00 = Local(x0 + topInsetX0, yTop, z0 + topInsetZ0);
            Vector3 t10 = Local(x1 - topInsetX1, yTop, z0 + topInsetZ0);
            Vector3 t11 = Local(x1 - topInsetX1, yTop, z1 - topInsetZ1);
            Vector3 t01 = Local(x0 + topInsetX0, yTop, z1 - topInsetZ1);

            Color cTop = ShadeTreeSurface(topCol, u, 1.04f);
            Color cBot = ShadeTreeSurface(botCol, -u, 0.85f);
            Color cRight = ShadeTreeSurface(sideCol, Vector3.Normalize(r + u * 0.25f), 0.96f);
            Color cLeft = ShadeTreeSurface(sideCol, Vector3.Normalize(-r + u * 0.25f), 0.92f);
            Color cFront = ShadeTreeSurface(sideCol, Vector3.Normalize(f + u * 0.25f), 0.98f);
            Color cBack = ShadeTreeSurface(sideCol, Vector3.Normalize(-f + u * 0.25f), 0.88f);

            AddQuad(geometry, t00, t10, t11, t01, cTop);
            AddQuad(geometry, b00, b01, b11, b10, cBot);
            AddQuad(geometry, b00, t00, t01, b01, cLeft);
            AddQuad(geometry, b10, b11, t11, t10, cRight);
            AddQuad(geometry, b01, t01, t11, b11, cFront);
            AddQuad(geometry, b00, b10, t10, t00, cBack);
        }

        void AddOrientedBox(Vector3 localCenter, Vector3 size, Color topCol, Color sideCol, Color bottomCol)
        {
            float hx = size.X * 0.5f;
            float hy = size.Y * 0.5f;
            float hz = size.Z * 0.5f;
            AddPrism(
                localCenter.X - hx, localCenter.X + hx,
                localCenter.Z - hz, localCenter.Z + hz,
                localCenter.Y - hy, localCenter.Y + hy,
                0f, 0f, 0f, 0f, topCol, sideCol, bottomCol);
        }

        void AddCylinderLocal(
            Vector3 localCenter, Vector3 axis, Vector3 radA, Vector3 radB,
            float rBot, float rTop, float halfLen, int segs, Color bodyCol, Color capCol)
        {
            Vector3 pBot = localCenter - axis * halfLen;
            Vector3 pTop = localCenter + axis * halfLen;
            Color cTop = ShadeTreeSurface(capCol, axis, 1.0f);
            Color cBot = ShadeTreeSurface(capCol, -axis, 0.86f);
            for (int i = 0; i < segs; i++)
            {
                float a0 = MathHelper.TwoPi * i / segs;
                float a1 = MathHelper.TwoPi * (i + 1) / segs;
                Vector3 d0 = radA * MathF.Cos(a0) + radB * MathF.Sin(a0);
                Vector3 d1 = radA * MathF.Cos(a1) + radB * MathF.Sin(a1);
                Vector3 b0 = pBot + d0 * rBot;
                Vector3 b1 = pBot + d1 * rBot;
                Vector3 t0 = pTop + d0 * rTop;
                Vector3 t1 = pTop + d1 * rTop;
                Color w0 = ShadeTreeSurface(bodyCol, d0, 0.96f);
                Color w1 = ShadeTreeSurface(bodyCol, d1, 0.96f);
                AddColoredQuad(geometry, b0, b1, t1, t0, w0, w1, w1, w0);
                AddTriangle(geometry, pTop, t0, t1, cTop);
                AddTriangle(geometry, pBot, b1, b0, cBot);
            }
        }

        // Bright brushed battleship-titanium & light gunmetal palette (reads crisply against sky & valley)
        Color deckMain = Rgb(134, 146, 158);
        Color deckLight = Rgb(168, 180, 192);
        Color deckTrim = Rgb(102, 114, 128);
        Color hullArmor = Rgb(148, 160, 174);
        Color hullMid = Rgb(114, 126, 140);
        Color hullDark = Rgb(76, 88, 102);
        Color recessedDark = Rgb(54, 64, 76);
        Color stripeGold = Rgb(250, 214, 102);
        Color stripeWhite = Rgb(232, 240, 246);
        Color accent = carrier.Accent;
        Color accentBright = Color.Lerp(accent, Color.White, 0.45f);

        // 1. Main sculpted armored flight deck + beveled prow & stern + armored lower keel
        AddPrism(-33f, 33f, -96f, 94f, -4.5f, 0f, 1.5f, 1.5f, 2f, 2f, deckMain, hullArmor, hullMid);
        // Pointed sci-fi forward launch prow (tapered trapezoid)
        AddPrism(-30f, 30f, 92f, 122f, -6.5f, -0.2f, 11f, 11f, 0f, 4f, deckLight, hullArmor, hullMid);
        // Rear flight deck fantail overhang
        AddPrism(-31f, 31f, -114f, -94f, -6.5f, -0.4f, 6f, 6f, 3f, 0f, deckTrim, hullArmor, hullDark);
        // Tapered armored lower hull & ventral keel (multi-stepped warship underside)
        AddPrism(-29f, 29f, -98f, 98f, -14.5f, -4.5f, -3f, -3f, -4f, -4f, hullMid, hullArmor, hullDark);
        AddPrism(-20f, 20f, -84f, 82f, -23f, -14.5f, -6f, -6f, -6f, -6f, hullDark, hullMid, recessedDark);

        // 2. Side armored sponsons, ribbed armor plates & deck safety rails
        foreach (float s in new[] { -1f, 1f })
        {
            AddOrientedBox(new Vector3(s * 33.5f, -2.2f, -2f), new Vector3(4.5f, 3.6f, 178f),
                deckLight, hullArmor, hullDark);
            // Segmented hull armor ribs along the flanks
            for (int rib = -3; rib <= 3; rib++)
            {
                AddOrientedBox(new Vector3(s * 32.5f, -8.5f, rib * 24f), new Vector3(3.2f, 8.5f, 10f),
                    deckLight, hullArmor, hullDark);
            }
            // Forward angled bow stabilizer winglets
            AddPrism(
                s > 0 ? 24f : -44f, s > 0 ? 44f : -24f,
                76f, 102f, -5.5f, -3.2f,
                s > 0 ? 0f : 6f, s > 0 ? 6f : 0f, 0f, 10f,
                deckLight, hullArmor, hullDark);
        }

        // 3. Detailed Flight Deck Runway Surface: catapult trough, chevrons, hazard stripes, blast shield
        // Recessed catapult launch lane strip
        AddOrientedBox(new Vector3(0f, 0.10f, 6f), new Vector3(26f, 0.16f, 176f), deckTrim, deckTrim, deckTrim);
        AddOrientedBox(new Vector3(0f, 0.22f, 8f), new Vector3(1.8f, 0.18f, 174f), stripeGold, stripeGold, stripeGold);
        foreach (float sx in new[] { -14f, 14f })
            AddOrientedBox(new Vector3(sx, 0.20f, 8f), new Vector3(0.75f, 0.16f, 174f), stripeWhite, stripeWhite, stripeWhite);
        foreach (float sx in new[] { -28.5f, 28.5f })
            AddOrientedBox(new Vector3(sx, 0.22f, 2f), new Vector3(1.6f, 0.22f, 182f), accent, accent, accent);

        // Threshold hazard bars & launch bay markings
        for (int bar = -3; bar <= 3; bar++)
        {
            if (bar == 0) continue;
            AddOrientedBox(new Vector3(bar * 4.2f, 0.24f, -44f), new Vector3(2.4f, 0.18f, 7f), stripeWhite, stripeWhite, stripeWhite);
            AddOrientedBox(new Vector3(bar * 4.2f, 0.24f, 86f), new Vector3(2.4f, 0.18f, 6f), stripeGold, stripeGold, stripeGold);
        }
        // Angled jet-blast deflector behind launch pad with hydraulic struts
        AddPrism(-16f, 16f, -64f, -56f, 0f, 6.2f, 1.5f, 1.5f, 0f, 5.2f, deckLight, hullArmor, hullDark);
        AddOrientedBox(new Vector3(0f, 6.5f, -60f), new Vector3(28f, 0.7f, 1.2f), accentBright, accent, accent);

        // 4. Multi-Tiered Sculpted Command Island Superstructure (starboard side)
        // Lower armored citadel
        AddPrism(28f, 44f, -54f, 4f, -1f, 13f, 1.5f, 1.5f, 3f, 4f, deckLight, hullArmor, hullDark);
        // Mid command deck
        AddPrism(30f, 43f, -44f, -4f, 13f, 22f, 1.2f, 1.2f, 2f, 3f, deckLight, hullArmor, hullMid);
        // Panoramic armored bridge visor (glowing team-tinted glass)
        AddOrientedBox(new Vector3(34.5f, 19.2f, -20f), new Vector3(11.5f, 3.2f, 28f), accentBright, accent, accent);
        // Upper bridge roof & armored sensor penthouse
        AddPrism(31.5f, 42f, -40f, -12f, 22f, 27.5f, 1.5f, 1.5f, 2f, 2f, deckLight, hullMid, hullDark);
        // Tapered communications mast (radar dish on top is animated in DrawSkyCarrierAnimations!)
        AddPrism(35.2f, 38.4f, -31f, -27f, 27.5f, 40f, 0.9f, 0.9f, 0.9f, 0.9f, deckLight, hullArmor, hullDark);
        // Glowing hangar status strips on island flank
        AddOrientedBox(new Vector3(29.2f, 7.2f, -25f), new Vector3(0.8f, 1.4f, 42f), accentBright, accent, accent);

        // 5. Two Armored CIWS Point-Defense Turrets (port bow & port stern)
        foreach (float tz in new[] { -76f, 66f })
        {
            Vector3 tBase = Local(-28f, 1.5f, tz);
            AddCylinderLocal(tBase, u, r, f, 4.2f, 3.4f, 1.8f, 10, hullArmor, deckLight);
            AddCylinderLocal(tBase + u * 2.8f, u, r, f, 2.8f, 2.2f, 1.6f, 10, deckLight, hullArmor);
            AddOrientedBox(new Vector3(-28f, 4.6f, tz + 3.2f), new Vector3(1.1f, 0.9f, 6.2f), hullDark, hullDark, recessedDark);
        }

        // 6. Dual Rear Main Cruise Thruster Nacelles (stern)
        foreach (float s in new[] { -1f, 1f })
        {
            Vector3 engCenter = Local(s * 16f, -10.5f, -102f);
            AddCylinderLocal(engCenter, f, r, u, 7.2f, 6.0f, 12f, 12, hullArmor, hullDark);
            AddCylinderLocal(engCenter - f * 12.2f, f, r, u, 5.2f, 5.6f, 1.2f, 12, recessedDark, accentBright);
        }

        // 7. Four Heavy Shrouded VTOL Antigrav Turbine Pods (2 port, 2 starboard)
        //    Built with solid outer bevel rings, 4 radial structural struts, and a central
        //    armored rotor hub cone — spinning fan blades & plasma exhaust animate in real time!
        foreach (float sideSign in new[] { -1f, 1f })
        foreach (float zOff in new[] { -54f, 46f })
        {
            float podX = sideSign * 49f;
            // Heavy armored double-strut outrigger wing connecting hull to turbine shroud
            AddPrism(
                sideSign > 0 ? 27f : -40f, sideSign > 0 ? 40f : -27f,
                zOff - 10f, zOff + 10f, -9.5f, -3.0f,
                0f, 0f, 2.5f, 2.5f, deckLight, hullArmor, hullDark);

            Vector3 podCenter = Local(podX, -6.0f, zOff);
            const int segs = 18;
            const float outerR = 17.5f;
            const float bevelR = 16.0f;
            const float innerR = 12.6f;
            const float halfH = 5.4f;

            for (int seg = 0; seg < segs; seg++)
            {
                float a0 = MathHelper.TwoPi * seg / segs;
                float a1 = MathHelper.TwoPi * (seg + 1) / segs;
                Vector3 d0 = r * MathF.Cos(a0) + f * MathF.Sin(a0);
                Vector3 d1 = r * MathF.Cos(a1) + f * MathF.Sin(a1);

                Vector3 midOut0 = podCenter + d0 * outerR;
                Vector3 midOut1 = podCenter + d1 * outerR;
                Vector3 topOut0 = podCenter + d0 * bevelR + u * halfH;
                Vector3 topOut1 = podCenter + d1 * bevelR + u * halfH;
                Vector3 botOut0 = podCenter + d0 * bevelR - u * halfH;
                Vector3 botOut1 = podCenter + d1 * bevelR - u * halfH;
                Vector3 topIn0 = podCenter + d0 * innerR + u * halfH;
                Vector3 topIn1 = podCenter + d1 * innerR + u * halfH;
                Vector3 botIn0 = podCenter + d0 * innerR - u * halfH;
                Vector3 botIn1 = podCenter + d1 * innerR - u * halfH;

                Color cUpper = ShadeTreeSurface(hullArmor, Vector3.Normalize(d0 + u * 0.4f), 1.0f);
                Color cLower = ShadeTreeSurface(hullMid, Vector3.Normalize(d0 - u * 0.4f), 0.92f);
                Color cInner = ShadeTreeSurface(recessedDark, -d0, 0.85f);
                Color cLip = ShadeTreeSurface(deckLight, u, 1.02f);

                // Beveled outer turbine shroud
                AddQuad(geometry, midOut0, midOut1, topOut1, topOut0, cUpper);
                AddQuad(geometry, botOut0, botOut1, midOut1, midOut0, cLower);
                // Top & bottom shroud rims
                AddQuad(geometry, topOut0, topOut1, topIn1, topIn0, cLip);
                AddQuad(geometry, botIn0, botIn1, botOut1, botOut0, hullDark);
                // Solid inner duct wall
                AddQuad(geometry, topIn0, topIn1, botIn1, botIn0, cInner);

                // Glowing inner plasma coil ring
                Vector3 coilTop0 = podCenter + d0 * (innerR - 0.35f) - u * 1.8f;
                Vector3 coilTop1 = podCenter + d1 * (innerR - 0.35f) - u * 1.8f;
                Vector3 coilBot0 = podCenter + d0 * (innerR - 0.35f) - u * 3.8f;
                Vector3 coilBot1 = podCenter + d1 * (innerR - 0.35f) - u * 3.8f;
                AddQuad(geometry, coilTop0, coilTop1, coilBot1, coilBot0, accentBright);
            }

            // Solid metallic turbine core backing plate & glowing plasma reactor rings (zero see-through hole!)
            Vector3 floorCenter = podCenter - u * 2.2f;
            Vector3 lowerFloorCenter = podCenter - u * 4.4f;
            for (int seg = 0; seg < segs; seg++)
            {
                float a0 = MathHelper.TwoPi * seg / segs;
                float a1 = MathHelper.TwoPi * (seg + 1) / segs;
                Vector3 d0 = r * MathF.Cos(a0) + f * MathF.Sin(a0);
                Vector3 d1 = r * MathF.Cos(a1) + f * MathF.Sin(a1);

                // Dark metallic turbine stator floor (blocks sky/ground from showing through!)
                AddTriangle(geometry, floorCenter, floorCenter + d0 * innerR, floorCenter + d1 * innerR, recessedDark);
                // Glowing plasma thruster emitter disc underneath
                Color glowDisc = seg % 2 == 0 ? accentBright : accent;
                AddTriangle(geometry, lowerFloorCenter, lowerFloorCenter + d1 * (innerR * 0.88f), lowerFloorCenter + d0 * (innerR * 0.88f), glowDisc);
            }

            // Solid central armored rotor hub + top spinner cone + 6 thick radial stator ribs
            AddCylinderLocal(podCenter, u, r, f, 4.6f, 4.0f, 5.2f, 14, hullArmor, deckLight);
            AddCylinderLocal(podCenter + u * 6.0f, u, r, f, 3.6f, 0.7f, 2.0f, 14, deckLight, accentBright);
            AddCylinderLocal(podCenter - u * 5.6f, u, r, f, 1.8f, 4.0f, 1.5f, 14, accent, accentBright);
            for (int st = 0; st < 6; st++)
            {
                float sa = MathHelper.TwoPi * st / 6f;
                Vector3 sDir = r * MathF.Cos(sa) + f * MathF.Sin(sa);
                Vector3 sSide = r * -MathF.Sin(sa) + f * MathF.Cos(sa);
                Vector3 sA = podCenter + sDir * 3.8f - u * 0.6f;
                Vector3 sB = podCenter + sDir * (innerR + 0.5f) - u * 0.6f;
                AddQuad(geometry, sA - sSide * 1.15f, sA + sSide * 1.15f, sB + sSide * 1.15f, sB - sSide * 1.15f, hullMid);
            }
        }
    }

    private static bool OverlapsSkyCarrier(Vector3 position, float radius, SkyCarrier carrier)
    {
        Vector3 rel = position - carrier.Center;
        float lx = Vector3.Dot(rel, carrier.Right);
        float ly = rel.Y;
        float lz = Vector3.Dot(rel, carrier.Forward);
        // Main flight deck + lower hull volume (leaves airspace above deck Y >= +0.5f open for takeoff!)
        bool hitsDeck = Math.Abs(lx) < 34f + radius
            && ly > -22f - radius && ly < 0.2f + radius
            && Math.Abs(lz) < 104f + radius;
        // Starboard control tower island
        bool hitsTower = lx > 27f - radius && lx < 43f + radius
            && ly > 0f - radius && ly < 28f + radius
            && lz > -52f - radius && lz < 2f + radius;
        return hitsDeck || hitsTower;
    }

    private static bool ResolveSkyCarrierCollision(
        ref Vector3 position, ref Vector3 velocity, float radius, SkyCarrier carrier)
    {
        if (!OverlapsSkyCarrier(position, radius, carrier))
            return false;

        Vector3 rel = position - carrier.Center;
        float lx = Vector3.Dot(rel, carrier.Right);
        float ly = rel.Y;
        float lz = Vector3.Dot(rel, carrier.Forward);

        // Push gently out along the closest axis (typically upward off the flight deck)
        Vector3 normal = ly >= -4f ? Vector3.Up : Vector3.Down;
        if (lx > 27f - radius && ly > 0.2f)
            normal = -carrier.Right;
        position += normal * Math.Max(2f, radius * 0.5f);
        float inward = Vector3.Dot(velocity, normal);
        if (inward < 0f)
            velocity -= normal * inward * 1.2f;
        return true;
    }

    private static bool TryGetCarrierSegmentIntersection(
        Vector3 start, Vector3 end, SkyCarrier carrier, out float fraction)
    {
        float length = Vector3.Distance(start, end);
        int samples = Math.Max(1, (int)MathF.Ceiling(length / 8f));
        for (int s = 0; s <= samples; s++)
        {
            float f = s / (float)samples;
            if (OverlapsSkyCarrier(Vector3.Lerp(start, end, f), 0.5f, carrier))
            {
                fraction = f;
                return true;
            }
        }
        fraction = float.MaxValue;
        return false;
    }

    private static void AddBuilding(List<VertexPositionColor> geometry, Building building)
    {
        Color armor = building.Height < 6 ? Rgb(52, 65, 73) : Rgb(39, 54, 68);
        Color shadow = Rgb(22, 32, 43);
        Color light = Rgb(70, 91, 105);
        Color accent = Rgb(255, 112, 55);
        Color window = Rgb(71, 194, 224);
        Vector3 center = new(building.X, building.Height / 2, building.Z);

        AddBox(geometry, center, new Vector3(building.Width, building.Height, building.Depth), armor, shadow);

        float roofHeight = building.Height + 0.5f;
        AddBox(geometry, new Vector3(building.X, roofHeight, building.Z),
            new Vector3(building.Width + 1.2f, 0.7f, building.Depth + 1.2f), light, shadow);

        AddFacadeRibs(geometry, building, light, shadow);

        if (building.Height >= 32)
        {
            float tierHeight = building.Height * 0.22f;
            AddBox(geometry,
                new Vector3(building.X, building.Height - tierHeight / 2, building.Z),
                new Vector3(building.Width * 0.72f, tierHeight, building.Depth * 0.72f),
                light, armor);
            AddBox(geometry,
                new Vector3(building.X, building.Height + 1.2f, building.Z),
                new Vector3(building.Width * 0.42f, 1.4f, building.Depth * 0.42f),
                accent, shadow);
            AddBox(geometry,
                new Vector3(building.X, building.Height + 4f, building.Z),
                new Vector3(0.7f, 5f, 0.7f), window, shadow);
            AddBox(geometry,
                new Vector3(building.X - building.Width * 0.22f,
                    building.Height + 2.2f, building.Z - building.Depth * 0.18f),
                new Vector3(1.8f, 1.1f, 1.8f), shadow, light);
            AddBox(geometry,
                new Vector3(building.X + building.Width * 0.22f,
                    building.Height + 2.2f, building.Z + building.Depth * 0.18f),
                new Vector3(1.8f, 1.1f, 1.8f), shadow, light);
            AddRooftopEquipment(geometry, building, accent, shadow, window);
        }

        if (building.Height >= 10)
        {
            AddFacadeWindows(geometry, building, window);
            float trimHeight = building.Height >= 32 ? building.Height * 0.72f : building.Height * 0.38f;
            Color trim = Rgb(51, 79, 91);
            AddBox(geometry,
                new Vector3(building.X, trimHeight, building.Z - building.Depth / 2 - 0.08f),
                new Vector3(building.Width + 0.18f, 0.35f, 0.08f), trim, trim);
            AddBox(geometry,
                new Vector3(building.X, trimHeight, building.Z + building.Depth / 2 + 0.08f),
                new Vector3(building.Width + 0.18f, 0.35f, 0.08f), trim, trim);
            AddBox(geometry,
                new Vector3(building.X - building.Width / 2 - 0.08f, trimHeight, building.Z),
                new Vector3(0.08f, 0.35f, building.Depth + 0.18f), trim, trim);
            AddBox(geometry,
                new Vector3(building.X + building.Width / 2 + 0.08f, trimHeight, building.Z),
                new Vector3(0.08f, 0.35f, building.Depth + 0.18f), trim, trim);
            AddBox(geometry,
                new Vector3(building.X, building.Height + 1.25f, building.Z),
                new Vector3(building.Width * 0.42f, 0.8f, building.Depth * 0.42f), accent, shadow);
        }
        else
        {
            AddBox(geometry, new Vector3(building.X, building.Height + 0.65f, building.Z),
                new Vector3(building.Width * 0.65f, 0.55f, building.Depth * 0.65f), accent, shadow);
        }
    }

    private static readonly Vector3 TreeSunDir =
        Vector3.Normalize(new Vector3(-0.50f, 0.55f, -0.67f));

    private static float TreeNoise2D(float x, float y)
    {
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        float tx = x - x0;
        float ty = y - y0;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);
        static float H(int ix, int iy)
        {
            uint h = unchecked((uint)(ix * 374761393 + iy * 668265263 + 1442695041));
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777215f;
        }
        return MathHelper.Lerp(
            MathHelper.Lerp(H(x0, y0), H(x0 + 1, y0), tx),
            MathHelper.Lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), tx),
            ty);
    }

    private static float ComputeButtressWave(float angle, float height)
    {
        // 8 primary sweeping buttress flanges + 8 secondary root flutes twisting gently
        // down into the valley floor. Smooth positive lobes prevent jagged creases.
        float spiral = angle + (170f - Math.Min(height, 170f)) * 0.0014f;
        float primaryRaw = 0.5f + 0.5f * MathF.Cos(spiral * 8f + 0.35f);
        float secondaryRaw = 0.5f + 0.5f * MathF.Cos(spiral * 8f + MathF.PI + 0.55f * MathF.Sin(spiral * 3f));
        float asymmetry = 0.78f + 0.22f * MathF.Sin(angle * 3f + 1.2f)
            + 0.14f * MathF.Cos(angle * 5f - 0.7f);
        float primary = MathF.Pow(primaryRaw, 2.3f) * asymmetry;
        float secondary = MathF.Pow(secondaryRaw, 3.1f) * 0.48f * asymmetry;
        return primary + secondary;
    }

    private static float TrunkBarkOffset(float angle, float height)
    {
        // Giant World Tree is 100% solid and sculpted organically all 360 degrees.

        float twistAngle = angle + height * 0.00058f;

        // Continuous sculpted buttress roots flaring smoothly into the earth below Y = 175
        float rootZone = MathHelper.Clamp(1f - (height + 12f) / 192f, 0f, 1f);
        float rootFlare = rootZone * rootZone * (3f - 2f * rootZone);
        float buttressLobe = ComputeButtressWave(angle, height);

        // Upper muscular bark ribs running vertically into the main boughs
        float trunkRibs = MathF.Sin(twistAngle * 7f + 0.4f) * 0.52f
            + MathF.Sin(twistAngle * 12f - 1.1f) * 0.26f
            + MathF.Cos(twistAngle * 5f + 0.9f) * 0.22f;
        float fineBark = MathF.Sin(twistAngle * 24f + height * 0.011f) * 0.42f
            + (TreeNoise2D(MathF.Cos(twistAngle) * 3.8f + 10f, height * 0.014f) - 0.5f) * 1.15f;

        float crownTaper = 1f - MathHelper.Clamp((height - 880f) / 92f, 0f, 1f);
        float displacement = (buttressLobe * 92f - 18f) * rootFlare
            + trunkRibs * (6.8f + rootFlare * 10f) * crownTaper
            + fineBark * 3.2f * crownTaper;
        return displacement;
    }

    private static Color ShadeTreeSurface(Color baseColor, Vector3 normal, float ao = 1f)
    {
        float diff = MathF.Max(0f, Vector3.Dot(normal, TreeSunDir));
        float backFill = MathF.Max(0f, Vector3.Dot(normal, -TreeSunDir)) * 0.20f;
        float skyFactor = normal.Y * 0.5f + 0.5f;
        Vector3 ambient = Vector3.Lerp(
            new Vector3(0.46f, 0.48f, 0.42f),
            new Vector3(0.70f, 0.76f, 0.80f),
            skyFactor);
        Vector3 sun = new Vector3(0.82f, 0.78f, 0.70f) * (diff + backFill);
        Vector3 lit = (ambient + sun) * ao;
        return new Color(
            (byte)Math.Clamp((int)(baseColor.R * lit.X), 0, 255),
            (byte)Math.Clamp((int)(baseColor.G * lit.Y), 0, 255),
            (byte)Math.Clamp((int)(baseColor.B * lit.Z), 0, 255));
    }

    private static void AddColoredTriangle(
        List<VertexPositionColor> geometry,
        Vector3 a, Vector3 b, Vector3 c,
        Color colorA, Color colorB, Color colorC)
    {
        geometry.Add(new VertexPositionColor(a, colorA));
        geometry.Add(new VertexPositionColor(b, colorB));
        geometry.Add(new VertexPositionColor(c, colorC));
    }

    private static void AddColoredQuad(
        List<VertexPositionColor> geometry,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Color colorA, Color colorB, Color colorC, Color colorD)
    {
        geometry.Add(new VertexPositionColor(a, colorA));
        geometry.Add(new VertexPositionColor(b, colorB));
        geometry.Add(new VertexPositionColor(c, colorC));
        geometry.Add(new VertexPositionColor(a, colorA));
        geometry.Add(new VertexPositionColor(c, colorC));
        geometry.Add(new VertexPositionColor(d, colorD));
    }

    private static Color SampleTrunkBarkColor(float angle, float height, float disp)
    {
        float furrow = MathHelper.Clamp((disp + 16f) / 48f, 0f, 1f);
        float grain = TreeNoise2D(angle * 7.5f + height * 0.008f, height * 0.025f);
        Color deepBark = Rgb(82, 56, 38);
        Color warmBark = Rgb(142, 98, 62);
        Color ridgeHighlight = Rgb(162, 118, 78);
        Color bark = Color.Lerp(deepBark, warmBark,
            MathHelper.Clamp(furrow * 0.62f + grain * 0.38f, 0f, 1f));
        bark = Color.Lerp(bark, ridgeHighlight, MathHelper.Clamp(furrow - 0.55f, 0f, 0.45f) * 0.45f);

        // Natural forest moss in the damp lower hollows & root valleys (subtle olive-emerald, never neon yellow)
        float groundProximity = MathHelper.Clamp(1f - height / 155f, 0f, 1f);
        float hollowFactor = 1f - MathHelper.Clamp(furrow * 1.15f, 0f, 1f);
        float mossNoise = TreeNoise2D(angle * 4.2f + 5.3f, height * 0.018f);
        float moss = groundProximity * (0.28f + hollowFactor * 0.52f)
            * MathHelper.Clamp((mossNoise - 0.28f) * 1.9f, 0f, 1f);
        return Color.Lerp(bark, Rgb(62, 104, 54), MathHelper.Clamp(moss, 0f, 0.68f));
    }

    private static void AddGiantTree(List<VertexPositionColor> geometry, Building tree)
    {
        const int radialSegments = 144;
        var trunkHeights = new List<float>();
        var trunkRadii = new List<float>();
        for (int profile = 0; profile < TreeProfileHeights.Length - 1; profile++)
        {
            float h0 = TreeProfileHeights[profile];
            float h1 = TreeProfileHeights[profile + 1];
            float span = h1 - h0;
            // Finer vertical sampling in the flared buttress base for silky-smooth root curves
            float targetStep = h1 <= 160f ? 5.5f : 14f;
            int subdivisions = Math.Max(1, (int)MathF.Ceiling(span / targetStep));
            for (int step = 0; step < subdivisions; step++)
            {
                float t = (float)step / subdivisions;
                trunkHeights.Add(MathHelper.Lerp(h0, h1, t));
                trunkRadii.Add(MathHelper.Lerp(
                    TreeProfileRadii[profile], TreeProfileRadii[profile + 1], t));
            }
        }
        trunkHeights.Add(TreeProfileHeights[^1]);
        trunkRadii.Add(TreeProfileRadii[^1]);

        Vector3 TrunkCenter(float height) => new(
            tree.X + MathF.Sin(Math.Max(0f, height) * 0.0022f) * 17f,
            height,
            tree.Z + MathF.Sin(Math.Max(0f, height) * 0.0031f) * 11f);

        int ringCount = trunkHeights.Count;
        var trunkPts = new Vector3[ringCount, radialSegments];
        var trunkColors = new Color[ringCount, radialSegments];

        for (int ring = 0; ring < ringCount; ring++)
        {
            float h = trunkHeights[ring];
            Vector3 center = TrunkCenter(h);
            float baseR = trunkRadii[ring];
            for (int side = 0; side < radialSegments; side++)
            {
                float angle = MathHelper.TwoPi * side / radialSegments;
                float disp = TrunkBarkOffset(angle, h);
                float r = Math.Max(3f, baseR + disp);
                trunkPts[ring, side] = center + new Vector3(MathF.Cos(angle) * r, 0f, MathF.Sin(angle) * r);
            }
        }

        // Smooth per-vertex normals & colors across the unified buttress-root + trunk mesh
        for (int ring = 0; ring < ringCount; ring++)
        {
            int rPrev = Math.Max(0, ring - 1);
            int rNext = Math.Min(ringCount - 1, ring + 1);
            float h = trunkHeights[ring];
            for (int side = 0; side < radialSegments; side++)
            {
                int sPrev = (side + radialSegments - 1) % radialSegments;
                int sNext = (side + 1) % radialSegments;
                float angle = MathHelper.TwoPi * side / radialSegments;
                Vector3 tangentU = trunkPts[ring, sNext] - trunkPts[ring, sPrev];
                Vector3 tangentV = trunkPts[rNext, side] - trunkPts[rPrev, side];
                Vector3 n = Vector3.Cross(tangentU, tangentV);
                Vector3 radial = new(MathF.Cos(angle), 0f, MathF.Sin(angle));
                if (n.LengthSquared() < 0.001f)
                    n = radial;
                else
                {
                    n.Normalize();
                    if (Vector3.Dot(n, radial) < 0f)
                        n = -n;
                }

                float disp = TrunkBarkOffset(angle, h);
                float furrow = MathHelper.Clamp((disp + 16f) / 48f, 0f, 1f);
                Color bark = SampleTrunkBarkColor(angle, h, disp);
                trunkColors[ring, side] = ShadeTreeSurface(bark, n, 0.86f + furrow * 0.16f);
            }
        }

        for (int ring = 0; ring < ringCount - 1; ring++)
        for (int side = 0; side < radialSegments; side++)
        {
            int nextSide = (side + 1) % radialSegments;

            AddColoredQuad(geometry,
                trunkPts[ring, side], trunkPts[ring, nextSide],
                trunkPts[ring + 1, nextSide], trunkPts[ring + 1, side],
                trunkColors[ring, side], trunkColors[ring, nextSide],
                trunkColors[ring + 1, nextSide], trunkColors[ring + 1, side]);
        }

        // Seal top dome cap cleanly inside the central crown so no flat cut cylinder top ever shows
        Vector3 topTip = TrunkCenter(TreeProfileHeights[^1] + 8f);
        Color topColor = ShadeTreeSurface(Rgb(98, 68, 44), Vector3.Up, 0.9f);
        for (int side = 0; side < radialSegments; side++)
        {
            int nextSide = (side + 1) % radialSegments;
            AddColoredTriangle(geometry, topTip, trunkPts[ringCount - 1, nextSide], trunkPts[ringCount - 1, side],
                topColor, trunkColors[ringCount - 1, nextSide], trunkColors[ringCount - 1, side]);
        }

        // Giant Tree is completely solid (spawns moved to the 6 Flying Sky Carriers).

        // Smooth half-buried surface root tendrils radiating cleanly out along the meadow floor
        // from the 8 primary buttress ridges (dome arch cross-section resting on Y = -5f: zero spikes, zero gaps!).
        for (int rIdx = 0; rIdx < 8; rIdx++)
        {
            // Align exactly with the 8 primary buttress crests of ComputeButtressWave
            float crestAngle = (MathHelper.TwoPi * rIdx - 0.35f) / 8f - 170f * 0.0014f;
            // All 8 buttress root tendrils radiate symmetrically around the solid trunk base.

            Vector3 dir = new(MathF.Cos(crestAngle), 0f, MathF.Sin(crestAngle));
            Vector3 side = new(-dir.Z, 0f, dir.X);
            float curveSign = rIdx % 2 == 0 ? 1f : -1f;
            float innerR = 255f;
            float outerR = 485f + Hash01(rIdx * 31 + 7) * 85f;

            Vector3 p0 = new Vector3(tree.X, 0f, tree.Z) + dir * innerR;
            Vector3 p1 = new Vector3(tree.X, 0f, tree.Z) + dir * MathHelper.Lerp(innerR, outerR, 0.54f)
                + side * (curveSign * (22f + Hash01(rIdx * 47) * 22f));
            Vector3 p2 = new Vector3(tree.X, 0f, tree.Z) + dir * outerR
                + side * (curveSign * (14f + Hash01(rIdx * 59) * 30f));

            AddGroundedRootTendril(geometry, p0, p1, p2,
                startWidth: 38f, startCrestHeight: 28f,
                midWidth: 22f, midCrestHeight: 14f,
                endWidth: 6.5f, endCrestHeight: 0.4f,
                crestAngle, rIdx * 19 + 3);

            // Gentle secondary surface root branching smoothly along the grass
            Vector3 forkOrigin = BezierPoint(p0, p1, p2, 0.38f);
            Vector3 forkDir = Vector3.Normalize(dir + side * (-curveSign * 0.52f));
            Vector3 fp1 = forkOrigin + forkDir * 72f;
            Vector3 fp2 = forkOrigin + forkDir * (145f + Hash01(rIdx * 73) * 45f);
            AddGroundedRootTendril(geometry, forkOrigin, fp1, fp2,
                startWidth: 20f, startCrestHeight: 14f,
                midWidth: 12f, midCrestHeight: 7.5f,
                endWidth: 4.5f, endCrestHeight: 0.4f,
                crestAngle, rIdx * 29 + 11);
        }

        // 18 Majestic Layered World-Tree Boughs (3 natural tiers: sweeping lower canopy,
        // broad mid-crown arms, and ascending sovereign crown boughs) using 4-point Cubic Beziers
        // with rotation-minimizing frames & trunk-blended collar normals so ZERO hollow seams appear!
        var foliageAnchors = new List<(Vector3 Pos, Vector3 Scale, Color Leaf, int Clusters, int Seed, bool HangVines)>();
        const int primaryBoughCount = 18;
        for (int b = 0; b < primaryBoughCount; b++)
        {
            int tier = b < 7 ? 0 : (b < 13 ? 1 : 2);
            int tierIdx = tier == 0 ? b : (tier == 1 ? b - 7 : b - 13);
            int tierTotal = tier == 0 ? 7 : (tier == 1 ? 6 : 5);
            float tierOffset = tier == 0 ? 0.15f : (tier == 1 ? 0.62f : 1.14f);
            float angle = MathHelper.TwoPi * tierIdx / tierTotal + tierOffset
                + (Hash01(b * 17 + 5) - 0.5f) * 0.24f;

            float height = tier switch
            {
                0 => 575f + tierIdx * 16f + Hash01(b * 23) * 18f,
                1 => 715f + tierIdx * 18f + Hash01(b * 29) * 18f,
                _ => 845f + tierIdx * 17f + Hash01(b * 31) * 14f
            };
            float reach = tier switch
            {
                0 => 355f + Hash01(b * 41 + 3) * 95f,
                1 => 305f + Hash01(b * 43 + 7) * 85f,
                _ => 215f + Hash01(b * 47 + 9) * 65f
            };
            float rise = tier switch
            {
                0 => 135f + Hash01(b * 53) * 55f,
                1 => 168f + Hash01(b * 59) * 55f,
                _ => 185f + Hash01(b * 61) * 45f
            };

            Vector3 dir = new(MathF.Cos(angle), 0f, MathF.Sin(angle));
            Vector3 side = new(-dir.Z, 0f, dir.X);
            float sway = (b % 2 == 0 ? 1f : -1f) * (24f + Hash01(b * 67) * 32f);

            float trunkR = TreeRadiusAt(height);
            Vector3 tCenter = TrunkCenter(height);
            // Cubic curve starts inside trunk core below emergence and rises tangentially out of the bark
            Vector3 p0 = TrunkCenter(height - 44f) + dir * (trunkR * 0.16f);
            Vector3 p1 = tCenter + Vector3.Up * 26f + dir * (trunkR * 0.96f);
            Vector3 p2 = tCenter + dir * (trunkR + reach * 0.54f) + Vector3.Up * (rise * 0.72f) + side * (sway * 0.55f);
            Vector3 p3 = tCenter + dir * (trunkR * 0.75f + reach) + Vector3.Up * rise + side * sway;

            float baseRadius = Math.Min(36f, trunkR * 0.40f);
            Color boughBark = b % 2 == 0 ? Rgb(126, 88, 56) : Rgb(114, 79, 50);
            AddSculptedBough(geometry, p0, p1, p2, p3,
                collarRadius: baseRadius * 1.26f,
                midRadius: baseRadius * 0.56f,
                tipRadius: 6.5f,
                boughBark, collarBlendNormal: dir,
                lengthSegments: 14, radialSegments: 10, seed: b * 37 + 11);

            Color tierLeaf = (b % 3) switch
            {
                0 => Rgb(56, 136, 64),
                1 => Rgb(70, 148, 70),
                _ => Rgb(48, 122, 58)
            };

            // Broad umbrella canopy terrace crowning the primary bough tip
            float padW = tier == 0 ? 185f : (tier == 1 ? 170f : 155f);
            float padH = tier == 0 ? 64f : (tier == 1 ? 68f : 72f);
            foliageAnchors.Add((p3 + Vector3.Up * 14f, new Vector3(padW, padH, padW * 0.94f),
                tierLeaf, 4, 4000 + b * 19, tier <= 1));

            // Two tangential secondary limbs peeling smoothly off the bough (start strictly ON parent centerline!)
            for (int f = 0; f < 2; f++)
            {
                float tFork = f == 0 ? 0.48f : 0.70f;
                Vector3 fOrigin = CubicPoint(p0, p1, p2, p3, tFork);
                Vector3 fTan = CubicTangent(p0, p1, p2, p3, tFork);
                float parentR = MathHelper.Lerp(baseRadius * 0.56f, 6.5f, (tFork - 0.45f) / 0.55f);
                float fSign = ((b + f) % 2 == 0 ? 1f : -1f);
                Vector3 fOut = Vector3.Normalize(dir + side * (fSign * (0.62f + f * 0.14f)));

                float fLen = reach * (f == 0 ? 0.46f : 0.34f);
                float fRise = rise * (f == 0 ? 0.42f : 0.36f);
                Vector3 fp0 = fOrigin;
                Vector3 fp1 = fOrigin + fTan * (fLen * 0.34f) + fOut * (fLen * 0.16f);
                Vector3 fp2 = fOrigin + fOut * (fLen * 0.68f) + Vector3.Up * (fRise * 0.72f);
                Vector3 fp3 = fOrigin + fOut * fLen + Vector3.Up * fRise;

                Vector3 collarN = Vector3.Normalize(fOut + Vector3.Up * 0.35f);
                AddSculptedBough(geometry, fp0, fp1, fp2, fp3,
                    collarRadius: parentR * 0.62f,
                    midRadius: parentR * 0.38f,
                    tipRadius: 3.8f,
                    boughBark, collarBlendNormal: collarN,
                    lengthSegments: 9, radialSegments: 8, seed: b * 53 + f * 17 + 7);

                float subW = f == 0 ? 138f : 118f;
                Color subLeaf = Color.Lerp(tierLeaf, Rgb(96, 168, 78), f == 0 ? 0.18f : 0.30f);
                foliageAnchors.Add((fp3 + Vector3.Up * 10f, new Vector3(subW, 52f, subW * 0.92f),
                    subLeaf, 3, 5200 + b * 31 + f * 13, f == 0 && tier == 0));
            }
        }

        // Render all bough-tip canopy terraces
        foreach (var pad in foliageAnchors)
        {
            AddOrganicFoliageMass(geometry, pad.Pos, pad.Scale, pad.Leaf, pad.Clusters, pad.Seed);
        }

        // Rich, majestic multi-layered sovereign crown dome (completely enclosing upper trunk & inner boughs)
        (Vector3 Offset, Vector3 Scale, Color Color, int Clusters)[] crowns =
        {
            // Lower inner canopy bridge (hides upper trunk split & fills interior sky gaps)
            (new(0, 915, 0), new(330, 105, 325), Rgb(44, 114, 58), 5),
            (new(-240, 885, -135), new(255, 88, 248), Rgb(50, 124, 62), 4),
            (new(245, 892, -130), new(255, 88, 248), Rgb(54, 128, 64), 4),
            (new(-220, 890, 165), new(255, 88, 248), Rgb(48, 120, 60), 4),
            (new(225, 888, 170), new(255, 88, 248), Rgb(58, 134, 66), 4),

            // Broad mid-crown billowing ring
            (new(0, 1015, 0), new(380, 128, 370), Rgb(56, 136, 66), 5),
            (new(-285, 995, -35), new(290, 106, 280), Rgb(52, 128, 64), 5),
            (new(290, 1002, 35), new(298, 108, 284), Rgb(66, 146, 72), 5),
            (new(-95, 1025, 265), new(292, 106, 280), Rgb(70, 150, 74), 5),
            (new(100, 1018, -268), new(296, 108, 284), Rgb(58, 136, 66), 5),
            (new(-395, 965, 155), new(235, 92, 240), Rgb(56, 132, 66), 4),
            (new(400, 972, -150), new(242, 94, 246), Rgb(72, 152, 76), 4),

            // Sunlit upper sovereign dome crest
            (new(-170, 1110, 42), new(285, 114, 275), Rgb(76, 158, 78), 5),
            (new(175, 1102, -32), new(292, 116, 278), Rgb(68, 148, 74), 5),
            (new(0, 1118, -145), new(275, 110, 268), Rgb(74, 154, 76), 4),
            (new(0, 1185, 12), new(270, 112, 262), Rgb(88, 168, 84), 5)
        };
        for (int crownIndex = 0; crownIndex < crowns.Length; crownIndex++)
        {
            var crown = crowns[crownIndex];
            AddOrganicFoliageMass(geometry, new Vector3(tree.X, 0, tree.Z) + crown.Offset,
                crown.Scale, crown.Color, crown.Clusters, crownIndex * 173 + 17);
        }

        // Hanging mossy aerial vines & glowing spirit pods tucked naturally beneath foliage terraces
        Color vineColor = Rgb(58, 136, 88);
        Color glowPod = Rgb(148, 246, 200);
        int vineSeed = 0;
        foreach (var pad in foliageAnchors)
        {
            if (!pad.HangVines)
                continue;
            int strands = 2;
            for (int s = 0; s < strands; s++)
            {
                vineSeed++;
                float ang = Hash01(vineSeed * 37) * MathHelper.TwoPi;
                float rad = pad.Scale.X * (0.28f + Hash01(vineSeed * 53) * 0.28f);
                Vector3 vStart = pad.Pos + new Vector3(
                    MathF.Cos(ang) * rad, -pad.Scale.Y * 0.25f, MathF.Sin(ang) * rad);
                float hang = 72f + Hash01(vineSeed * 71) * 68f;
                Vector3 sway = new(MathF.Cos(ang + 0.8f) * 14f, 0f, MathF.Sin(ang + 0.8f) * 14f);
                Vector3 vp1 = vStart + Vector3.Down * (hang * 0.35f) + sway * 0.5f;
                Vector3 vp2 = vStart + Vector3.Down * (hang * 0.72f) + sway;
                Vector3 vp3 = vStart + Vector3.Down * hang + sway * 0.7f;
                AddSculptedBough(geometry, vStart, vp1, vp2, vp3,
                    2.4f, 1.3f, 0.55f, vineColor, Vector3.Up, 6, 5, vineSeed * 97);
                if (vineSeed % 2 == 0)
                {
                    AddOrganicCanopyBlob(geometry, vp3, new Vector3(5.6f, 8.0f, 5.6f),
                        glowPod, 8, 6, vineSeed * 53 + 11, true);
                }
            }
        }
    }

    private static Vector3 BezierPoint(Vector3 start, Vector3 control, Vector3 end, float t)
    {
        float inverse = 1f - t;
        return inverse * inverse * start + 2f * inverse * t * control + t * t * end;
    }

    private static Vector3 CubicPoint(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return u * u * u * p0
            + 3f * u * u * t * p1
            + 3f * u * t * t * p2
            + t * t * t * p3;
    }

    private static Vector3 CubicTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        Vector3 d = 3f * u * u * (p1 - p0)
            + 6f * u * t * (p2 - p1)
            + 3f * t * t * (p3 - p2);
        return d.LengthSquared() > 0.0001f ? Vector3.Normalize(d) : Vector3.Up;
    }

    private static void AddGroundedRootTendril(
        List<VertexPositionColor> geometry,
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        float startWidth,
        float startCrestHeight,
        float midWidth,
        float midCrestHeight,
        float endWidth,
        float endCrestHeight,
        float trunkAngle,
        int seed)
    {
        // Plump, rounded half-dome root ridge resting solidly below ground (baseY = -5f):
        // smooth arched bark crest above Y=0, sealed underneath, zero jagged triangles or gaps!
        const int lengthSegs = 14;
        const int arcSegs = 9;
        const float baseY = -5f;

        var pts = new Vector3[lengthSegs + 1, arcSegs + 1];
        var cols = new Color[lengthSegs + 1, arcSegs + 1];

        for (int ring = 0; ring <= lengthSegs; ring++)
        {
            float t = ring / (float)lengthSegs;
            Vector3 center = BezierPoint(p0, p1, p2, t);
            Vector3 tan = 2f * (1f - t) * (p1 - p0) + 2f * t * (p2 - p1);
            tan.Y = 0f;
            if (tan.LengthSquared() < 0.0001f)
                tan = Vector3.UnitZ;
            else
                tan.Normalize();
            Vector3 side = new(-tan.Z, 0f, tan.X);

            float halfW = t < 0.5f
                ? MathHelper.Lerp(startWidth, midWidth, t * 2f)
                : MathHelper.Lerp(midWidth, endWidth, (t - 0.5f) * 2f);
            float crestH = t < 0.5f
                ? MathHelper.Lerp(startCrestHeight, midCrestHeight, t * 2f)
                : MathHelper.Lerp(midCrestHeight, endCrestHeight, (t - 0.5f) * 2f);
            // Smoothly sink tip into the soil at the end
            float tipSink = SmoothStep01((t - 0.78f) / 0.22f) * 4.5f;

            for (int a = 0; a <= arcSegs; a++)
            {
                float u = a / (float)arcSegs; // 0..1 across root arch from -side to +side
                float theta = MathF.PI * u;
                float lat = -MathF.Cos(theta); // -1 .. +1
                float arch = MathF.Sin(theta); // 0 -> 1 -> 0 (plump rounded dome)
                float organic = 0.92f + 0.16f * TreeNoise2D(u * 3.5f + seed * 0.23f, t * 5.2f + seed * 0.17f);

                float y = baseY + arch * (crestH + 5f) * organic - tipSink;
                pts[ring, a] = new Vector3(
                    center.X + side.X * (lat * halfW * organic),
                    y,
                    center.Z + side.Z * (lat * halfW * organic));

                Vector3 normal = Vector3.Normalize(side * (lat * 0.78f) + Vector3.Up * (0.35f + arch * 0.95f));
                Color baseBark = SampleTrunkBarkColor(trunkAngle, Math.Max(0f, y), arch * 26f);
                // Blend outer low flanks softly toward mossy earth so roots melt into the grass
                float grassEdge = (1f - arch) * SmoothStep01(t * 1.4f) * 0.45f;
                baseBark = Color.Lerp(baseBark, Rgb(62, 108, 54), grassEdge);
                cols[ring, a] = ShadeTreeSurface(baseBark, normal, 0.88f + arch * 0.12f);
            }
        }

        for (int ring = 0; ring < lengthSegs; ring++)
        for (int a = 0; a < arcSegs; a++)
        {
            AddColoredQuad(geometry,
                pts[ring, a], pts[ring, a + 1], pts[ring + 1, a + 1], pts[ring + 1, a],
                cols[ring, a], cols[ring, a + 1], cols[ring + 1, a + 1], cols[ring + 1, a]);
        }
    }

    private static float SmoothStep01(float x)
    {
        x = MathHelper.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    private static void AddSculptedBough(
        List<VertexPositionColor> geometry,
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        float collarRadius,
        float midRadius,
        float tipRadius,
        Color color,
        Vector3 collarBlendNormal,
        int lengthSegments,
        int radialSegments,
        int seed)
    {
        // Parallel-transport (rotation-minimizing) frame along 4-point Cubic Bezier prevents
        // twisting/pinching, and collarBlendNormal welds the base lighting seamlessly to the trunk!
        var rings = new Vector3[lengthSegments + 1, radialSegments];
        var colors = new Color[lengthSegments + 1, radialSegments];

        Vector3 prevTan = CubicTangent(p0, p1, p2, p3, 0f);
        Vector3 frameRight = Vector3.Cross(prevTan, Vector3.Up);
        if (frameRight.LengthSquared() < 0.001f)
            frameRight = Vector3.Cross(prevTan, Vector3.UnitX);
        frameRight.Normalize();
        Vector3 frameUp = Vector3.Normalize(Vector3.Cross(frameRight, prevTan));

        Vector3 safeCollarN = collarBlendNormal.LengthSquared() > 0.001f
            ? Vector3.Normalize(collarBlendNormal)
            : Vector3.Up;

        for (int ring = 0; ring <= lengthSegments; ring++)
        {
            float t = ring / (float)lengthSegments;
            Vector3 center = CubicPoint(p0, p1, p2, p3, t);
            Vector3 tan = CubicTangent(p0, p1, p2, p3, t);

            // Parallel-transport previous frame onto new tangent
            frameRight -= tan * Vector3.Dot(frameRight, tan);
            if (frameRight.LengthSquared() < 0.0001f)
                frameRight = Vector3.Cross(tan, Vector3.Up);
            frameRight.Normalize();
            frameUp = Vector3.Normalize(Vector3.Cross(frameRight, tan));

            float baseRadius = t < 0.45f
                ? MathHelper.Lerp(collarRadius, midRadius, SmoothStep01(t / 0.45f))
                : MathHelper.Lerp(midRadius, tipRadius, (t - 0.45f) / 0.55f);

            // At t = 0..0.38 (where bough exits trunk or parent limb), smoothly blend shading normal
            // from the parent surface normal into the cylindrical radial normal -> zero dark V-seam!
            float normalWeld = 1f - SmoothStep01((t - 0.10f) / 0.30f);

            for (int s = 0; s < radialSegments; s++)
            {
                float a = MathHelper.TwoPi * s / radialSegments;
                Vector3 radial = frameRight * MathF.Cos(a) + frameUp * MathF.Sin(a);
                float gnarl = 0.91f + 0.17f * TreeNoise2D(s * 0.85f + seed * 0.37f, ring * 0.7f + seed * 0.19f);
                rings[ring, s] = center + radial * (baseRadius * gnarl);

                float grain = TreeNoise2D(s * 1.1f + seed, ring * 0.75f);
                Color bark = Color.Lerp(Rgb(82, 56, 38), color, 0.65f + grain * 0.35f);
                if (radial.Y > 0.36f && t > 0.25f)
                    bark = Color.Lerp(bark, Rgb(70, 110, 56), (radial.Y - 0.36f) * 0.38f);

                // Soften bottom contrast slightly so limbs look warm & cylindrical, never pitch-black
                Vector3 liftedRadial = Vector3.Normalize(radial + Vector3.Up * 0.22f);
                Vector3 shadedNormal = Vector3.Normalize(Vector3.Lerp(liftedRadial, safeCollarN, normalWeld * 0.78f));
                colors[ring, s] = ShadeTreeSurface(bark, shadedNormal, 0.94f);
            }
        }

        for (int ring = 0; ring < lengthSegments; ring++)
        for (int s = 0; s < radialSegments; s++)
        {
            int next = (s + 1) % radialSegments;
            AddColoredQuad(geometry,
                rings[ring, s], rings[ring, next], rings[ring + 1, next], rings[ring + 1, s],
                colors[ring, s], colors[ring, next], colors[ring + 1, next], colors[ring + 1, s]);
        }

        // Closed rounded caps on both ends
        Vector3 startCapPt = CubicPoint(p0, p1, p2, p3, 0f);
        Vector3 endCapPt = CubicPoint(p0, p1, p2, p3, 1f) + CubicTangent(p0, p1, p2, p3, 1f) * (tipRadius * 0.6f);
        Color startCapCol = ShadeTreeSurface(color, safeCollarN, 0.92f);
        Color endCapCol = ShadeTreeSurface(color, CubicTangent(p0, p1, p2, p3, 1f), 0.95f);
        for (int s = 0; s < radialSegments; s++)
        {
            int next = (s + 1) % radialSegments;
            AddColoredTriangle(geometry, startCapPt, rings[0, next], rings[0, s],
                startCapCol, colors[0, next], colors[0, s]);
            AddColoredTriangle(geometry, endCapPt, rings[lengthSegments, s], rings[lengthSegments, next],
                endCapCol, colors[lengthSegments, s], colors[lengthSegments, next]);
        }
    }

    private static void AddOrganicFoliageMass(
        List<VertexPositionColor> geometry,
        Vector3 center,
        Vector3 scale,
        Color baseColor,
        int subClusters,
        int seed)
    {
        AddOrganicCanopyBlob(geometry, center, scale * new Vector3(0.76f, 0.72f, 0.76f),
            baseColor, 14, 9, seed, false);

        for (int i = 0; i < subClusters; i++)
        {
            float angle = i * 2.39996323f + Hash01(seed + i * 17) * MathHelper.TwoPi;
            float dist = 0.36f + Hash01(seed + i * 29) * 0.36f;
            float yOff = (Hash01(seed + i * 43) - 0.42f) * 0.45f;
            Vector3 subCenter = center + new Vector3(
                MathF.Cos(angle) * scale.X * dist,
                yOff * scale.Y,
                MathF.Sin(angle) * scale.Z * dist);
            float sizeMul = 0.44f + Hash01(seed + i * 61) * 0.28f;
            Vector3 subScale = scale * new Vector3(
                sizeMul * (0.85f + Hash01(seed + i * 71) * 0.32f),
                sizeMul * (0.72f + Hash01(seed + i * 83) * 0.38f),
                sizeMul * (0.85f + Hash01(seed + i * 97) * 0.32f));
            Color subColor = Color.Lerp(
                Color.Lerp(baseColor, Rgb(36, 90, 52), 0.22f),
                Color.Lerp(baseColor, Rgb(138, 188, 92), 0.32f),
                MathHelper.Clamp(yOff + 0.55f, 0f, 1f));
            AddOrganicCanopyBlob(geometry, subCenter, subScale, subColor, 12, 7, seed + (i + 1) * 31, false);
        }
    }

    private static void AddOrganicCanopyBlob(
        List<VertexPositionColor> geometry,
        Vector3 center,
        Vector3 scale,
        Color baseColor,
        int lonSegments,
        int latSegments,
        int seed,
        bool emissive)
    {
        var pts = new Vector3[latSegments + 1, lonSegments];
        var vColors = new Color[latSegments + 1, lonSegments];
        var dispVals = new float[latSegments + 1, lonSegments];
        float seedA = (seed % 97) * 0.37f;
        float seedB = (seed % 53) * 0.61f;

        for (int lat = 0; lat <= latSegments; lat++)
        {
            float v = lat / (float)latSegments;
            float phi = -MathHelper.PiOver2 + MathHelper.Pi * v;
            float cosPhi = MathF.Cos(phi);
            float sinPhi = MathF.Sin(phi);
            float verticalShape = sinPhi < 0f ? sinPhi * 0.72f : sinPhi * 1.06f;

            for (int lon = 0; lon < lonSegments; lon++)
            {
                float theta = MathHelper.TwoPi * lon / lonSegments;
                float cx = cosPhi * MathF.Cos(theta);
                float cz = cosPhi * MathF.Sin(theta);
                float n1 = TreeNoise2D(cx * 2.1f + seedA, cz * 2.1f + sinPhi * 1.8f + seedB);
                float n2 = TreeNoise2D(cx * 4.6f - seedB, cz * 4.6f - sinPhi * 3.2f + seedA);
                float lobe = 0.74f + n1 * 0.36f + (n2 - 0.5f) * 0.20f;
                dispVals[lat, lon] = n1 * 0.65f + n2 * 0.35f;
                pts[lat, lon] = center + new Vector3(
                    cx * scale.X * lobe,
                    verticalShape * scale.Y * lobe,
                    cz * scale.Z * lobe);
            }
        }

        Color deepShade = Color.Lerp(baseColor, Rgb(26, 72, 46), 0.42f);
        Color sunlitLeaf = Color.Lerp(baseColor, Rgb(168, 212, 102), 0.42f);

        // Smooth per-vertex shading eliminates flat low-poly facets!
        for (int lat = 0; lat <= latSegments; lat++)
        {
            int latPrev = Math.Max(0, lat - 1);
            int latNext = Math.Min(latSegments, lat + 1);
            for (int lon = 0; lon < lonSegments; lon++)
            {
                int lonPrev = (lon + lonSegments - 1) % lonSegments;
                int lonNext = (lon + 1) % lonSegments;
                Vector3 pt = pts[lat, lon];
                Vector3 outward = pt - center;
                Vector3 radialN = outward.LengthSquared() > 0.0001f
                    ? Vector3.Normalize(outward)
                    : Vector3.Up;
                Vector3 tU = pts[lat, lonNext] - pts[lat, lonPrev];
                Vector3 tV = pts[latNext, lon] - pts[latPrev, lon];
                Vector3 n = Vector3.Cross(tU, tV);
                if (n.LengthSquared() < 0.0001f)
                    n = radialN;
                else
                {
                    n.Normalize();
                    if (Vector3.Dot(n, radialN) < 0f)
                        n = -n;
                    n = Vector3.Normalize(Vector3.Lerp(radialN, n, 0.55f));
                }

                float dapple = dispVals[lat, lon];
                float heightGrad = MathHelper.Clamp((pt.Y - (center.Y - scale.Y * 0.6f))
                    / Math.Max(1f, scale.Y * 1.45f), 0f, 1f);
                Color leaf = Color.Lerp(deepShade, baseColor,
                    MathHelper.Clamp(heightGrad * 0.85f + dapple * 0.25f, 0f, 1f));
                leaf = Color.Lerp(leaf, sunlitLeaf,
                    MathHelper.Clamp((dapple - 0.46f) * 1.4f, 0f, 0.58f) * heightGrad);

                vColors[lat, lon] = emissive
                    ? Color.Lerp(baseColor, Rgb(220, 255, 236), MathHelper.Clamp(heightGrad * 0.5f + dapple * 0.3f, 0f, 1f))
                    : ShadeTreeSurface(leaf, n, 0.86f + heightGrad * 0.20f);
            }
        }

        for (int lat = 0; lat < latSegments; lat++)
        for (int lon = 0; lon < lonSegments; lon++)
        {
            int nextLon = (lon + 1) % lonSegments;
            AddColoredQuad(geometry,
                pts[lat, lon], pts[lat, nextLon], pts[lat + 1, nextLon], pts[lat + 1, lon],
                vColors[lat, lon], vColors[lat, nextLon], vColors[lat + 1, nextLon], vColors[lat + 1, lon]);
        }
    }

    private static float Hash01(int value)
    {
        float sample = MathF.Sin(value * 127.1f + 311.7f) * 43758.5453f;
        return sample - MathF.Floor(sample);
    }

    private static void AddTriangle(
        List<VertexPositionColor> geometry,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Color color)
    {
        geometry.Add(new VertexPositionColor(a, color));
        geometry.Add(new VertexPositionColor(b, color));
        geometry.Add(new VertexPositionColor(c, color));
    }

    private static void AddFacadeRibs(
        List<VertexPositionColor> geometry, Building building, Color light, Color shadow)
    {
        if (building.Height < 12)
            return;

        float ribWidth = Math.Clamp(building.Width * 0.055f, 0.42f, 1.15f);
        float ribDepth = Math.Clamp(building.Depth * 0.055f, 0.42f, 1.15f);
        float ribHeight = building.Height * 0.82f;
        float centerY = ribHeight * 0.5f + 1f;
        Color rib = Color.Lerp(light, shadow, 0.34f);
        foreach (float sideX in new[] { -1f, 1f })
        foreach (float sideZ in new[] { -1f, 1f })
        {
            AddBox(geometry,
                new Vector3(
                    building.X + sideX * (building.Width / 2 + 0.035f),
                    centerY,
                    building.Z + sideZ * (building.Depth / 2 + 0.035f)),
                new Vector3(ribWidth, ribHeight, ribDepth), rib, shadow);
        }
    }

    private static void AddRooftopEquipment(
        List<VertexPositionColor> geometry,
        Building building,
        Color accent,
        Color shadow,
        Color window)
    {
        float roofY = building.Height + 1.15f;
        float unitWidth = Math.Max(2.2f, building.Width * 0.2f);
        float unitDepth = Math.Max(2.2f, building.Depth * 0.2f);
        float offsetX = building.Width * 0.24f;
        float offsetZ = building.Depth * 0.22f;

        foreach (float sideX in new[] { -1f, 1f })
        {
            Vector3 unitCenter = new(
                building.X + sideX * offsetX,
                roofY + 1.1f,
                building.Z - offsetZ);
            AddBox(geometry, unitCenter,
                new Vector3(unitWidth, 2.2f, unitDepth), shadow, Rgb(37, 48, 57));
            AddBox(geometry,
                unitCenter + new Vector3(0, 0.8f, -unitDepth / 2 - 0.045f),
                new Vector3(unitWidth * 0.7f, 0.42f, 0.09f), window, window);
            AddBox(geometry,
                unitCenter + new Vector3(0, 1.15f, unitDepth / 2 + 0.12f),
                new Vector3(unitWidth * 0.75f, 0.18f, 0.32f), accent, shadow);
        }

        AddBox(geometry,
            new Vector3(building.X, building.Height + 3.2f, building.Z + offsetZ),
            new Vector3(0.55f, 4.2f, 0.55f), shadow, shadow);
        AddBox(geometry,
            new Vector3(building.X, building.Height + 4.1f, building.Z + offsetZ),
            new Vector3(building.Width * 0.36f, 0.28f, 0.32f), accent, shadow);
        AddBox(geometry,
            new Vector3(building.X, building.Height + 2.2f, building.Z + offsetZ),
            new Vector3(building.Width * 0.24f, 0.2f, 0.22f), window, shadow);
    }

    private static void AddFacadeWindows(
        List<VertexPositionColor> geometry, Building building, Color window)
    {
        int floors = Math.Clamp((int)(building.Height / 7f), 1, 10);
        int frontColumns = Math.Clamp((int)(building.Width / 3.4f), 1, 6);
        int sideColumns = Math.Clamp((int)(building.Depth / 3.4f), 1, 6);
        float floorSpacing = building.Height / (floors + 0.6f);
        float windowHeight = Math.Min(2.6f, floorSpacing * 0.54f);
        float frontWindowWidth = Math.Min(1.65f, building.Width / (frontColumns + 1f));
        float sideWindowWidth = Math.Min(1.65f, building.Depth / (sideColumns + 1f));

        for (int floor = 0; floor < floors; floor++)
        {
            float y = floorSpacing * (floor + 0.8f);
            for (int column = 0; column < frontColumns; column++)
            {
                float x = building.X + ((column + 1f) / (frontColumns + 1f) - 0.5f)
                    * (building.Width - frontWindowWidth * 1.4f);
                AddBox(geometry,
                    new Vector3(x, y, building.Z - building.Depth / 2 - 0.045f),
                    new Vector3(frontWindowWidth, windowHeight, 0.08f), window, window);
                AddBox(geometry,
                    new Vector3(x, y, building.Z + building.Depth / 2 + 0.045f),
                    new Vector3(frontWindowWidth, windowHeight, 0.08f),
                    Color.Lerp(window, Rgb(46, 125, 151), 0.28f), window);
            }

            for (int column = 0; column < sideColumns; column++)
            {
                float z = building.Z + ((column + 1f) / (sideColumns + 1f) - 0.5f)
                    * (building.Depth - sideWindowWidth * 1.4f);
                AddBox(geometry,
                    new Vector3(building.X - building.Width / 2 - 0.045f, y, z),
                    new Vector3(0.08f, windowHeight, sideWindowWidth),
                    Color.Lerp(window, Rgb(46, 125, 151), 0.18f), window);
                AddBox(geometry,
                    new Vector3(building.X + building.Width / 2 + 0.045f, y, z),
                    new Vector3(0.08f, windowHeight, sideWindowWidth),
                    Color.Lerp(window, Rgb(46, 125, 151), 0.38f), window);
            }
        }
    }

    private static void AddBox(
        List<VertexPositionColor> geometry,
        Vector3 center,
        Vector3 size,
        Color top,
        Color side)
    {
        Vector3 min = center - size / 2;
        Vector3 max = center + size / 2;
        Vector3 p000 = new(min.X, min.Y, min.Z);
        Vector3 p001 = new(min.X, min.Y, max.Z);
        Vector3 p010 = new(min.X, max.Y, min.Z);
        Vector3 p011 = new(min.X, max.Y, max.Z);
        Vector3 p100 = new(max.X, min.Y, min.Z);
        Vector3 p101 = new(max.X, min.Y, max.Z);
        Vector3 p110 = new(max.X, max.Y, min.Z);
        Vector3 p111 = new(max.X, max.Y, max.Z);

        AddQuad(geometry, p010, p110, p111, p011, top);
        AddQuad(geometry, p000, p001, p101, p100, side);
        AddQuad(geometry, p000, p010, p011, p001, side);
        AddQuad(geometry, p100, p101, p111, p110, Darken(side));
        AddQuad(geometry, p001, p011, p111, p101, Darken(side));
        AddQuad(geometry, p000, p100, p110, p010, Darken(side));
    }

    private static void AddQuad(
        List<VertexPositionColor> geometry,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Color color)
    {
        geometry.Add(new VertexPositionColor(a, color));
        geometry.Add(new VertexPositionColor(b, color));
        geometry.Add(new VertexPositionColor(c, color));
        geometry.Add(new VertexPositionColor(a, color));
        geometry.Add(new VertexPositionColor(c, color));
        geometry.Add(new VertexPositionColor(d, color));
    }

    private static bool Overlaps(Building building, float x, float z, float radius)
    {
        float nearestX = MathHelper.Clamp(x, building.X - building.Width / 2, building.X + building.Width / 2);
        float nearestZ = MathHelper.Clamp(z, building.Z - building.Depth / 2, building.Z + building.Depth / 2);
        float offsetX = x - nearestX;
        float offsetZ = z - nearestZ;
        if (offsetX == 0 && offsetZ == 0)
            return true;
        return offsetX * offsetX + offsetZ * offsetZ < radius * radius;
    }

    private static bool SegmentIntersectsBuilding(Vector3 start, Vector3 end, Building building)
    {
        if (building.IsGiantTree)
            return TryGetTreeSegmentIntersection(start, end, 0, building, out _);
        return TryGetSegmentIntersection(start, end, building, 0, out _);
    }

    private static bool OverlapsTree(float x, float z, float radius, Building tree)
    {
        float centerX = tree.X;
        float centerZ = tree.Z;
        float distanceX = x - centerX;
        float distanceZ = z - centerZ;
        float combinedRadius = TreeProfileRadii[0] + radius;
        return distanceX * distanceX + distanceZ * distanceZ < combinedRadius * combinedRadius;
    }

    private static bool OverlapsTreeAtHeight(Vector3 position, float padding, Building tree)
    {
        float y = MathHelper.Clamp(position.Y, TreeProfileHeights[0], TreeProfileHeights[^1]);
        float verticalGap = position.Y - y;
        if (padding <= 0f
            ? position.Y < TreeProfileHeights[0] || position.Y > TreeProfileHeights[^1]
            : Math.Abs(verticalGap) >= padding)
            return false;

        float radius = TreeRadiusAt(y);
        float allowedHorizontalDistance = radius
            + MathF.Sqrt(Math.Max(0f, padding * padding - verticalGap * verticalGap));
        Vector3 center = TreeCenterAt(tree, y);
        float distanceX = position.X - center.X;
        float distanceZ = position.Z - center.Z;
        return distanceX * distanceX + distanceZ * distanceZ
            < allowedHorizontalDistance * allowedHorizontalDistance;
    }

    private static bool ResolveTreeCollision(
        ref Vector3 position, ref Vector3 velocity, float padding, Building tree)
    {
        if (!OverlapsTreeAtHeight(position, padding, tree))
            return false;

        float y = MathHelper.Clamp(position.Y, TreeProfileHeights[0], TreeProfileHeights[^1]);
        float verticalGap = position.Y - y;
        float radius = TreeRadiusAt(y)
            + MathF.Sqrt(Math.Max(0f, padding * padding - verticalGap * verticalGap));
        Vector3 center = TreeCenterAt(tree, y);
        Vector2 away = new(position.X - center.X, position.Z - center.Z);
        float distance = away.Length();
        Vector2 normal;
        if (distance > 0.001f)
            normal = away / distance;
        else
        {
            Vector2 oppositeVelocity = new(-velocity.X, -velocity.Z);
            normal = oppositeVelocity.LengthSquared() > 0.001f
                ? Vector2.Normalize(oppositeVelocity)
                : Vector2.UnitX;
        }

        position.X = center.X + normal.X * radius;
        position.Z = center.Z + normal.Y * radius;
        float inwardSpeed = velocity.X * normal.X + velocity.Z * normal.Y;
        if (inwardSpeed < 0)
        {
            velocity.X -= normal.X * inwardSpeed * 1.25f;
            velocity.Z -= normal.Y * inwardSpeed * 1.25f;
        }

        return true;
    }

    private static bool TryGetTreeSegmentIntersection(
        Vector3 start, Vector3 end, float padding, Building tree, out float fraction)
    {
        float length = Vector3.Distance(start, end);
        int samples = Math.Max(1, (int)MathF.Ceiling(length / 4f));
        for (int sample = 0; sample <= samples; sample++)
        {
            float candidateFraction = sample / (float)samples;
            Vector3 point = Vector3.Lerp(start, end, candidateFraction);
            if (!OverlapsTreeAtHeight(point, padding, tree))
                continue;

            fraction = candidateFraction;
            return true;
        }

        fraction = float.MaxValue;
        return false;
    }

    private static float TreeRadiusAt(float height)
    {
        for (int profile = 0; profile < TreeProfileHeights.Length - 1; profile++)
        {
            if (height <= TreeProfileHeights[profile + 1])
            {
                float t = (height - TreeProfileHeights[profile])
                    / (TreeProfileHeights[profile + 1] - TreeProfileHeights[profile]);
                return MathHelper.Lerp(TreeProfileRadii[profile], TreeProfileRadii[profile + 1], t);
            }
        }

        return TreeProfileRadii[^1];
    }

    private static Vector3 TreeCenterAt(Building tree, float height) => new(
        tree.X + MathF.Sin(height * 0.0022f) * 17f,
        height,
        tree.Z + MathF.Sin(height * 0.0031f) * 11f);

    private static bool TryGetSegmentIntersection(
        Vector3 start,
        Vector3 end,
        Building building,
        float padding,
        out float fraction)
    {
        float minX = building.X - building.Width / 2;
        float maxX = building.X + building.Width / 2;
        float minZ = building.Z - building.Depth / 2;
        float maxZ = building.Z + building.Depth / 2;
        float minY = 0;
        float maxY = CollisionHeight(building);
        Vector3 direction = end - start;
        float near = 0;
        float far = 1;

        bool intersects = ClipAxis(start.X, direction.X, minX - padding, maxX + padding, ref near, ref far)
            && ClipAxis(start.Y, direction.Y, minY - padding, maxY + padding, ref near, ref far)
            && ClipAxis(start.Z, direction.Z, minZ - padding, maxZ + padding, ref near, ref far);
        fraction = intersects ? near : float.MaxValue;
        return intersects;
    }

    private static float CollisionHeight(Building building) =>
        building.Height + (building.Height >= 32 ? 7f : 1.6f);

    private static bool ClipAxis(float origin, float direction, float minimum, float maximum, ref float near, ref float far)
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

    private static Color Rgb(byte r, byte g, byte b) => new(r, g, b);
    private static Color Darken(Color color) =>
        new((byte)(color.R * 0.68f), (byte)(color.G * 0.68f), (byte)(color.B * 0.68f));

    private readonly record struct Building(
        float X, float Z, float Width, float Depth, float Height, bool IsGiantTree = false);
}
