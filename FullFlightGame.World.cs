using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{    private VertexBuffer CreateVertexBuffer(VertexPositionColor[] vertices)
    {
        if (vertices.Length == 0)
            vertices = new VertexPositionColor[3];

        var buffer = new VertexBuffer(
            GraphicsDevice, typeof(VertexPositionColor), vertices.Length, BufferUsage.WriteOnly);
        buffer.SetData(vertices);
        return buffer;
    }

    private VertexBuffer CreateTerrainVertexBuffer(
        TerrainVertex[] vertices,
        out TerrainChunkRange[] chunks)
    {
        const int chunksPerAxis = 16;
        const int chunkCount = chunksPerAxis * chunksPerAxis;
        var counts = new int[chunkCount];
        var offsets = new int[chunkCount];
        var cursors = new int[chunkCount];
        var minima = new Vector3[chunkCount];
        var maxima = new Vector3[chunkCount];
        var triangleChunks = new int[vertices.Length / 3];
        Array.Fill(minima, new Vector3(float.MaxValue));
        Array.Fill(maxima, new Vector3(float.MinValue));

        // Assign each triangle once, then copy directly into its contiguous GPU range.
        // This avoids keeping growing lists per chunk and a duplicate combined list.
        for (int triangle = 0; triangle < vertices.Length; triangle += 3)
        {
            Vector3 center = (vertices[triangle].Position + vertices[triangle + 1].Position
                + vertices[triangle + 2].Position) / 3f;
            int chunkX = Math.Clamp((int)((center.X + TerrainHalfExtent)
                / (TerrainHalfExtent * 2f) * chunksPerAxis), 0, chunksPerAxis - 1);
            int chunkZ = Math.Clamp((int)((center.Z + TerrainHalfExtent)
                / (TerrainHalfExtent * 2f) * chunksPerAxis), 0, chunksPerAxis - 1);
            int index = chunkZ * chunksPerAxis + chunkX;
            triangleChunks[triangle / 3] = index;
            counts[index] += 3;
        }

        int total = 0;
        for (int i = 0; i < chunkCount; i++)
        {
            offsets[i] = cursors[i] = total;
            total += counts[i];
        }
        var ordered = new TerrainVertex[total];
        for (int triangle = 0; triangle < vertices.Length; triangle += 3)
        {
            int index = triangleChunks[triangle / 3];
            for (int vertex = 0; vertex < 3; vertex++)
            {
                TerrainVertex value = vertices[triangle + vertex];
                ordered[cursors[index]++] = value;
                minima[index] = Vector3.Min(minima[index], value.Position);
                maxima[index] = Vector3.Max(maxima[index], value.Position);
            }
        }
        var ranges = new List<TerrainChunkRange>(chunkCount);
        for (int i = 0; i < chunkCount; i++)
        {
            if (counts[i] > 0)
                ranges.Add(new TerrainChunkRange(offsets[i], counts[i],
                    BoundingSphere.CreateFromBoundingBox(new BoundingBox(minima[i], maxima[i]))));
        }
        chunks = ranges.ToArray();
        var buffer = new VertexBuffer(GraphicsDevice, TerrainVertex.Declaration,
            Math.Max(3, total), BufferUsage.WriteOnly);
        if (total > 0) buffer.SetData(ordered);
        return buffer;
    }

    private Texture2D CreateTerrainDetailTexture()
    {
        var texture = new Texture2D(
            GraphicsDevice, TerrainTextureSize, TerrainTextureSize, true, SurfaceFormat.Color);
        var pixels = new Color[TerrainTextureSize * TerrainTextureSize];

        static float Smooth(float value)
        {
            value = MathHelper.Clamp(value, 0, 1);
            return value * value * (3 - 2 * value);
        }

        static float Hash(int x, int y, int period)
        {
            x %= period;
            y %= period;
            if (x < 0)
                x += period;
            if (y < 0)
                y += period;
            uint value = unchecked((uint)(x * 374761393 + y * 668265263));
            value = unchecked((value ^ (value >> 13)) * 1274126177);
            return (value & 0x00FFFFFF) / 16777215f;
        }

        float Noise(float x, float y, int period)
        {
            float scaledX = x / TerrainTextureSize * period;
            float scaledY = y / TerrainTextureSize * period;
            int x0 = (int)MathF.Floor(scaledX);
            int y0 = (int)MathF.Floor(scaledY);
            float tx = Smooth(scaledX - x0);
            float ty = Smooth(scaledY - y0);
            float top = MathHelper.Lerp(Hash(x0, y0, period), Hash(x0 + 1, y0, period), tx);
            float bottom = MathHelper.Lerp(Hash(x0, y0 + 1, period), Hash(x0 + 1, y0 + 1, period), tx);
            return MathHelper.Lerp(top, bottom, ty);
        }

        for (int y = 0; y < TerrainTextureSize; y++)
        for (int x = 0; x < TerrainTextureSize; x++)
        {
            float broad = Noise(x, y, 8);
            float medium = Noise(x, y, 32);
            float fine = Noise(x, y, 128);
            float variation = (broad - 0.5f) * 28f
                + (medium - 0.5f) * 24f
                + (fine - 0.5f) * 18f;
            int value = (int)MathHelper.Clamp(240f + variation, 202f, 255f);
            pixels[y * TerrainTextureSize + x] = new Color(value, value, value);
        }

        texture.SetData(pixels);
        Color[] mipPixels = pixels;
        int mipSize = TerrainTextureSize;
        int mipLevel = 1;
        while (mipSize > 1)
        {
            int nextSize = Math.Max(1, mipSize / 2);
            var nextMip = new Color[nextSize * nextSize];
            for (int y = 0; y < nextSize; y++)
            for (int x = 0; x < nextSize; x++)
            {
                int sourceX = x * 2;
                int sourceY = y * 2;
                Color topLeft = mipPixels[sourceY * mipSize + sourceX];
                Color topRight = mipPixels[sourceY * mipSize + Math.Min(sourceX + 1, mipSize - 1)];
                Color bottomLeft = mipPixels[Math.Min(sourceY + 1, mipSize - 1) * mipSize + sourceX];
                Color bottomRight = mipPixels[Math.Min(sourceY + 1, mipSize - 1) * mipSize
                    + Math.Min(sourceX + 1, mipSize - 1)];
                nextMip[y * nextSize + x] = new Color(
                    (topLeft.R + topRight.R + bottomLeft.R + bottomRight.R) / 4,
                    (topLeft.G + topRight.G + bottomLeft.G + bottomRight.G) / 4,
                    (topLeft.B + topRight.B + bottomLeft.B + bottomRight.B) / 4);
            }

            texture.SetData(mipLevel, null, nextMip, 0, nextMip.Length);
            mipPixels = nextMip;
            mipSize = nextSize;
            mipLevel++;
        }

        return texture;
    }

    private Texture2D CreateTerrainPatchTexture()
    {
        const int size = 256;
        var texture = new Texture2D(GraphicsDevice, size, size, true, SurfaceFormat.Color);
        var pixels = new Color[size * size];

        static float Smooth(float value)
        {
            value = MathHelper.Clamp(value, 0, 1);
            return value * value * (3 - 2 * value);
        }

        static float Hash(int x, int y, int period)
        {
            x %= period;
            y %= period;
            if (x < 0)
                x += period;
            if (y < 0)
                y += period;
            uint value = unchecked((uint)(x * 668265263 + y * 374761393 + 7919));
            value = unchecked((value ^ (value >> 13)) * 1274126177);
            return (value & 0x00FFFFFF) / 16777215f;
        }

        float Noise(float x, float y, int period)
        {
            float scaledX = x / size * period;
            float scaledY = y / size * period;
            int x0 = (int)MathF.Floor(scaledX);
            int y0 = (int)MathF.Floor(scaledY);
            float tx = Smooth(scaledX - x0);
            float ty = Smooth(scaledY - y0);
            float top = MathHelper.Lerp(Hash(x0, y0, period), Hash(x0 + 1, y0, period), tx);
            float bottom = MathHelper.Lerp(Hash(x0, y0 + 1, period), Hash(x0 + 1, y0 + 1, period), tx);
            return MathHelper.Lerp(top, bottom, ty);
        }

        Color dry = new(255, 247, 219);
        Color olive = new(242, 250, 230);
        Color lush = new(219, 245, 224);
        Color dark = new(189, 214, 204);

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float broad = Noise(x, y, 5);
            float medium = Noise(x, y, 13);
            float fine = Noise(x, y, 29);
            float blend = MathHelper.Clamp(broad * 0.6f + medium * 0.3f + fine * 0.1f, 0, 1);

            Color color = blend < 0.35f
                ? Color.Lerp(dark, lush, blend / 0.35f)
                : blend < 0.68f
                    ? Color.Lerp(lush, olive, (blend - 0.35f) / 0.33f)
                    : Color.Lerp(olive, dry, (blend - 0.68f) / 0.32f);

            pixels[y * size + x] = color;
        }

        texture.SetData(pixels);
        Color[] mipPixels = pixels;
        int mipSize = size;
        int mipLevel = 1;
        while (mipSize > 1)
        {
            int nextSize = Math.Max(1, mipSize / 2);
            var nextMip = new Color[nextSize * nextSize];
            for (int y = 0; y < nextSize; y++)
            for (int x = 0; x < nextSize; x++)
            {
                int sourceX = x * 2;
                int sourceY = y * 2;
                Color topLeft = mipPixels[sourceY * mipSize + sourceX];
                Color topRight = mipPixels[sourceY * mipSize + Math.Min(sourceX + 1, mipSize - 1)];
                Color bottomLeft = mipPixels[Math.Min(sourceY + 1, mipSize - 1) * mipSize + sourceX];
                Color bottomRight = mipPixels[Math.Min(sourceY + 1, mipSize - 1) * mipSize
                    + Math.Min(sourceX + 1, mipSize - 1)];
                nextMip[y * nextSize + x] = new Color(
                    (topLeft.R + topRight.R + bottomLeft.R + bottomRight.R) / 4,
                    (topLeft.G + topRight.G + bottomLeft.G + bottomRight.G) / 4,
                    (topLeft.B + topRight.B + bottomLeft.B + bottomRight.B) / 4);
            }

            texture.SetData(mipLevel, null, nextMip, 0, nextMip.Length);
            mipPixels = nextMip;
            mipSize = nextSize;
            mipLevel++;
        }

        return texture;
    }

    private void DrawTerrain()
    {
        ConfigureTerrainEffect();
        terrainEffect.Parameters["World"].SetValue(Matrix.Identity);
        terrainEffect.Parameters["WorldInverseTranspose"].SetValue(Matrix.Identity);
        GraphicsDevice.SamplerStates[0] = SamplerState.AnisotropicWrap;
        float detailLodDistance = graphicsQuality switch
        {
            <= 0 => 1050f,
            1 => 1500f,
            _ => 2050f
        };

        GraphicsDevice.SetVertexBuffer(terrainBuffer);
        foreach (EffectPass pass in terrainEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            foreach (TerrainChunkRange chunk in terrainChunks)
            {
                if (cameraFrustum.Contains(chunk.Bounds) == ContainmentType.Disjoint)
                    continue;

                GraphicsDevice.DrawPrimitives(
                    PrimitiveType.TriangleList, chunk.StartVertex, chunk.VertexCount / 3);
            }
        }

        if (terrainDetailBuffer is not null && terrainDetailChunks.Length > 0)
        {
            GraphicsDevice.SetVertexBuffer(terrainDetailBuffer);
            foreach (EffectPass pass in terrainEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                foreach (TerrainChunkRange chunk in terrainDetailChunks)
                {
                    float maxDist = detailLodDistance + chunk.Bounds.Radius;
                    if (Vector3.DistanceSquared(cameraPosition, chunk.Bounds.Center)
                        > maxDist * maxDist)
                        continue;
                    if (cameraFrustum.Contains(chunk.Bounds) == ContainmentType.Disjoint)
                        continue;

                    GraphicsDevice.DrawPrimitives(
                        PrimitiveType.TriangleList, chunk.StartVertex, chunk.VertexCount / 3);
                }
            }
        }

        GraphicsDevice.SetVertexBuffer(null);
    }

    private void DrawStaticTriangles(VertexBuffer buffer, int vertexCount)
    {
        RasterizerState prevRasterizer = GraphicsDevice.RasterizerState;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(buffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, vertexCount / 3);
        }
        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.RasterizerState = prevRasterizer;
    }

    private void DrawTranslucentTriangles(VertexBuffer buffer, int vertexCount)
    {
        if (vertexCount == 0)
            return;

        GraphicsDevice.BlendState = BlendState.NonPremultiplied;
        GraphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(buffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, vertexCount / 3);
        }
        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private VertexPositionColor[] CopyToScratch(List<VertexPositionColor> vertices)
    {
        if (drawScratch.Length < vertices.Count)
            drawScratch = new VertexPositionColor[Math.Max(vertices.Count, Math.Max(256, drawScratch.Length * 2))];
        vertices.CopyTo(drawScratch, 0);
        return drawScratch;
    }

    private void DrawTranslucentTriangles(VertexPositionColor[] vertices)
    {
        DrawTranslucentTriangles(vertices, vertices.Length);
    }

    private void DrawTranslucentTriangles(List<VertexPositionColor> vertices)
    {
        if (vertices.Count == 0)
            return;
        DrawTranslucentTriangles(CopyToScratch(vertices), vertices.Count);
    }

    private void DrawTranslucentTriangles(VertexPositionColor[] vertices, int vertexCount)
    {
        if (vertexCount == 0)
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
                PrimitiveType.TriangleList, vertices, 0, vertexCount / 3);
        }
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private void DrawAdditiveTriangles(List<VertexPositionColor> vertices)
    {
        if (vertices.Count == 0)
            return;

        VertexPositionColor[] data = CopyToScratch(vertices);
        GraphicsDevice.BlendState = BlendState.Additive;
        GraphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
        effect.World = Matrix.Identity;
        effect.View = view;
        effect.Projection = projection;
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(
                PrimitiveType.TriangleList, data, 0, vertices.Count / 3);
        }
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private void DrawSky()
    {
        effect.FogEnabled = false;
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        effect.World = Matrix.CreateTranslation(cameraPosition);
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(skyBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, skyVertexCount / 3);
        }
        GraphicsDevice.SetVertexBuffer(null);
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        effect.FogEnabled = true;
    }

    private void DrawClouds()
    {
        GraphicsDevice.BlendState = BlendState.NonPremultiplied;
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        effect.FogEnabled = false;
        Vector3 cloudDrift = new(elapsed * 1.8f, 0, elapsed * 0.65f);
        effect.World = Matrix.CreateTranslation(cameraPosition + cloudDrift);
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(cloudBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, cloudVertexCount / 3);
        }
        GraphicsDevice.SetVertexBuffer(null);
        effect.FogEnabled = true;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private void DrawCloudShadows()
    {
        if (elapsed - cloudShadowLastRefresh >= 0.35f || cloudShadowVertices.Length == 0)
        {
            cloudShadowVertices = BuildCloudShadowGeometry();
            cloudShadowLastRefresh = elapsed;
        }

        DrawTranslucentTriangles(cloudShadowVertices);
    }

    private VertexPositionColor[] BuildCloudShadowGeometry()
    {
        const int shadowCount = 18;
        const int radialSegments = 3;
        const int angularSegments = 16;
        float driftX = elapsed * 10f;
        float driftZ = elapsed * 4f;
        var vertices = new List<VertexPositionColor>(shadowCount * radialSegments * angularSegments * 6);
        float[] radii = { 0f, 0.42f, 0.76f, 1f };
        byte[] opacity = { 78, 64, 34, 0 };

        for (int shadow = 0; shadow < shadowCount; shadow++)
        {
            float phase = shadow * 2.39996323f;
            float orbit = 420f + (shadow % 4) * 370f;
            float centerX = player.Position.X + MathF.Cos(phase) * orbit
                + MathF.Sin(elapsed * 0.018f + phase) * 220f + driftX;
            float centerZ = player.Position.Z + MathF.Sin(phase) * orbit
                + MathF.Cos(elapsed * 0.015f + phase) * 220f + driftZ;
            float radiusX = 180f + (shadow % 5) * 46f;
            float radiusZ = radiusX * (1.25f + (shadow % 3) * 0.22f);
            float rotation = phase * 0.7f;
            float rotationCos = MathF.Cos(rotation);
            float rotationSin = MathF.Sin(rotation);
            var rings = new Vector3[radialSegments + 1][];

            for (int ring = 0; ring <= radialSegments; ring++)
            {
                rings[ring] = new Vector3[angularSegments];
                float radius = radii[ring];
                for (int segment = 0; segment < angularSegments; segment++)
                {
                    float angle = MathHelper.TwoPi * segment / angularSegments;
                    float localX = MathF.Cos(angle) * radiusX * radius;
                    float localZ = MathF.Sin(angle) * radiusZ * radius;
                    float x = centerX + localX * rotationCos - localZ * rotationSin;
                    float z = centerZ + localX * rotationSin + localZ * rotationCos;
                    rings[ring][segment] = new Vector3(
                        x, GetTerrainSurfaceHeight(x, z) + 0.45f, z);
                }
            }

            for (int ring = 0; ring < radialSegments; ring++)
            for (int segment = 0; segment < angularSegments; segment++)
            {
                int next = (segment + 1) % angularSegments;
                Color inner = new(16, 25, 18, (int)opacity[ring]);
                Color outer = new(16, 25, 18, (int)opacity[ring + 1]);
                AddColoredQuad(vertices,
                    rings[ring][segment], rings[ring][next],
                    rings[ring + 1][next], rings[ring + 1][segment],
                    inner, inner, outer, outer);
            }
        }

        return vertices.ToArray();
    }

    private void DrawAircraftShadows()
    {
        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();
        Vector3 sunDirection = Vector3.Normalize(new Vector3(-0.50f, 0.55f, -0.67f));

        foreach (Aircraft ship in aircraft)
        {
            if (!ship.Alive || ship.Position.Y <= 0)
                continue;

            float altitude = Math.Max(0, ship.Position.Y);
            float alpha = MathHelper.Clamp(168f - altitude * 0.38f, 38f, 158f);
            GetAircraftVisualOrientation(ship, out Vector3 forward, out Vector3 up);
            Vector3 right = Vector3.Normalize(Vector3.Cross(forward, up));

            Vector3 ProjectToGround(Vector3 point)
            {
                Vector3 projected = point - sunDirection * (point.Y / sunDirection.Y);
                Vector2 offset = new(projected.X - point.X, projected.Z - point.Z);
                float maxOffset = Math.Max(5f, point.Y * 0.28f);
                if (offset.LengthSquared() > maxOffset * maxOffset)
                {
                    offset.Normalize();
                    offset *= maxOffset;
                    projected.X = point.X + offset.X;
                    projected.Z = point.Z + offset.Y;
                }
                projected.Y = GetTerrainSurfaceHeight(projected.X, projected.Z) + 1.6f;
                return projected;
            }

            Vector3[] silhouette =
            {
                ProjectToGround(ship.Position + forward * 5.2f),
                ProjectToGround(ship.Position + forward * 1.15f + right * 5.1f),
                ProjectToGround(ship.Position - forward * 1.5f + right * 1.65f),
                ProjectToGround(ship.Position - forward * 4.25f + right * 1.9f),
                ProjectToGround(ship.Position - forward * 4.25f - right * 1.9f),
                ProjectToGround(ship.Position - forward * 1.5f - right * 1.65f),
                ProjectToGround(ship.Position + forward * 1.15f - right * 5.1f)
            };
            Color bodyShadow = new(10, 14, 12, (int)alpha);
            for (int i = 1; i < silhouette.Length - 1; i++)
                AddTriangle(vertices, silhouette[0], silhouette[i], silhouette[i + 1], bodyShadow);

            float blur = 1.8f + altitude * 0.012f;
            Color soft = new(14, 19, 16, (int)(alpha * 0.46f));
            Color transparent = new(14, 19, 16, 0);
            for (int i = 0; i < 12; i++)
            {
                float angle = MathHelper.TwoPi * i / 12;
                float nextAngle = MathHelper.TwoPi * (i + 1) / 12;
                Vector3 InnerPoint(float value) => ProjectToGround(ship.Position
                    + right * (MathF.Cos(value) * 5.1f)
                    + forward * (MathF.Sin(value) * 4.7f));
                Vector3 OuterPoint(float value) => ProjectToGround(ship.Position
                    + right * (MathF.Cos(value) * (5.1f + blur))
                    + forward * (MathF.Sin(value) * (4.7f + blur)));
                AddColoredQuad(vertices,
                    InnerPoint(angle), InnerPoint(nextAngle),
                    OuterPoint(nextAngle), OuterPoint(angle),
                    soft, soft, transparent, transparent);
            }
        }

        DrawTranslucentTriangles(vertices);
    }

    private void DrawSun()
    {
        GraphicsDevice.BlendState = BlendState.NonPremultiplied;
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        effect.FogEnabled = false;
        effect.World = Matrix.CreateTranslation(cameraPosition);
        effect.View = view;
        effect.Projection = projection;
        GraphicsDevice.SetVertexBuffer(sunBuffer);
        foreach (EffectPass pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, sunVertexCount / 3);
        }
        GraphicsDevice.SetVertexBuffer(null);
        effect.FogEnabled = true;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
    }

    private static VertexPositionColor[] BuildSkyDome()
    {
        const int azimuthSegments = 96;
        const int elevationSegments = 48;
        const float radius = 12000f;
        var vertices = new List<VertexPositionColor>(azimuthSegments * elevationSegments * 6);
        Color horizon = Rgb(171, 210, 230);
        Color upper = Rgb(34, 86, 145);
        Color lower = Rgb(105, 145, 150);

        Vector3 Point(float elevation, float azimuth) => new(
            radius * MathF.Cos(elevation) * MathF.Sin(azimuth),
            radius * MathF.Sin(elevation),
            radius * MathF.Cos(elevation) * MathF.Cos(azimuth));

        Color Shade(float elevation)
        {
            if (elevation < 0)
            {
                float lowerAmount = MathHelper.Clamp(-elevation / MathHelper.PiOver2, 0, 1);
                return Color.Lerp(horizon, lower, lowerAmount * lowerAmount);
            }

            float amount = MathHelper.Clamp(elevation / MathHelper.PiOver2, 0, 1);
            amount = amount * amount * (3 - 2 * amount);
            return Color.Lerp(horizon, upper, amount);
        }

        for (int ring = 0; ring < elevationSegments; ring++)
        {
            float lowerElevation = -MathHelper.PiOver2 + MathHelper.Pi * ring / elevationSegments;
            float upperElevation = -MathHelper.PiOver2 + MathHelper.Pi * (ring + 1f) / elevationSegments;
            for (int slice = 0; slice < azimuthSegments; slice++)
            {
                float start = MathHelper.TwoPi * slice / azimuthSegments;
                float end = MathHelper.TwoPi * (slice + 1) / azimuthSegments;
                VertexPositionColor lowerLeft = new(Point(lowerElevation, start), Shade(lowerElevation));
                VertexPositionColor lowerRight = new(Point(lowerElevation, end), Shade(lowerElevation));
                VertexPositionColor upperRight = new(Point(upperElevation, end), Shade(upperElevation));
                VertexPositionColor upperLeft = new(Point(upperElevation, start), Shade(upperElevation));
                vertices.Add(lowerLeft);
                vertices.Add(lowerRight);
                vertices.Add(upperRight);
                vertices.Add(lowerLeft);
                vertices.Add(upperRight);
                vertices.Add(upperLeft);
            }
        }

        return vertices.ToArray();
    }

    private static VertexPositionColor[] BuildCloudDome()
    {
        const float domeRadius = 11950f;
        const int patches = 120;
        const int radialSegments = 5;
        const int angularSegments = 18;
        var random = new Random(24817);
        var vertices = new List<VertexPositionColor>(patches * radialSegments * angularSegments * 6);

        for (int patch = 0; patch < patches; patch++)
        {
            float azimuth = (float)random.NextDouble() * MathHelper.TwoPi;
            float elevation = 0.03f + (float)random.NextDouble() * 0.53f;
            Vector3 centerDirection = new(
                MathF.Cos(elevation) * MathF.Sin(azimuth),
                MathF.Sin(elevation),
                MathF.Cos(elevation) * MathF.Cos(azimuth));
            Vector3 east = Vector3.Normalize(Vector3.Cross(Vector3.Up, centerDirection));
            Vector3 north = Vector3.Normalize(Vector3.Cross(centerDirection, east));
            float width = 290f + (float)random.NextDouble() * 430f;
            float length = width * (1.7f + (float)random.NextDouble() * 1.4f);
            float rotation = (float)random.NextDouble() * MathHelper.TwoPi;
            float rotationCos = MathF.Cos(rotation);
            float rotationSin = MathF.Sin(rotation);
            float phase = (float)random.NextDouble() * MathHelper.TwoPi;

            Vector3 Point(float radial, float angle)
            {
                float lobe = 1f + 0.13f * MathF.Sin(angle * 3f + phase)
                    + 0.07f * MathF.Sin(angle * 5f - phase * 1.7f);
                float offsetX = MathF.Cos(angle) * radial * length * lobe;
                float offsetY = MathF.Sin(angle) * radial * width * lobe;
                float rotatedX = offsetX * rotationCos - offsetY * rotationSin;
                float rotatedY = offsetX * rotationSin + offsetY * rotationCos;
                Vector3 direction = Vector3.Normalize(centerDirection
                    + east * (rotatedX / domeRadius)
                    + north * (rotatedY / domeRadius));
                return direction * domeRadius;
            }

            byte Alpha(int ring)
            {
                float radial = ring / (float)radialSegments;
                return (byte)(78f * (1f - radial) * (1f - radial));
            }

            for (int ring = 0; ring < radialSegments; ring++)
            for (int slice = 0; slice < angularSegments; slice++)
            {
                float startAngle = MathHelper.TwoPi * slice / angularSegments;
                float endAngle = MathHelper.TwoPi * (slice + 1) / angularSegments;
                float innerRadius = ring / (float)radialSegments;
                float outerRadius = (ring + 1f) / radialSegments;
                Vector3 a = Point(innerRadius, startAngle);
                Vector3 b = Point(outerRadius, startAngle);
                Vector3 c = Point(outerRadius, endAngle);
                Vector3 d = Point(innerRadius, endAngle);
                Color innerColor = new Color(255, 255, 255, (int)Alpha(ring));
                Color outerColor = new Color(255, 255, 255, (int)Alpha(ring + 1));
                vertices.Add(new VertexPositionColor(a, innerColor));
                vertices.Add(new VertexPositionColor(b, outerColor));
                vertices.Add(new VertexPositionColor(c, outerColor));
                vertices.Add(new VertexPositionColor(a, innerColor));
                vertices.Add(new VertexPositionColor(c, outerColor));
                vertices.Add(new VertexPositionColor(d, innerColor));
            }
        }

        return vertices.ToArray();
    }

    private static VertexPositionColor[] BuildSunDome()
    {
        const float domeRadius = 11900f;
        const int radialSegments = 18;
        const int angularSegments = 64;
        const float haloAngle = 0.085f;
        Vector3 sunDirection = Vector3.Normalize(new Vector3(-0.50f, 0.55f, -0.67f));
        Vector3 tangent = Vector3.Normalize(Vector3.Cross(Vector3.Up, sunDirection));
        Vector3 bitangent = Vector3.Normalize(Vector3.Cross(sunDirection, tangent));
        var vertices = new List<VertexPositionColor>(radialSegments * angularSegments * 6);

        Vector3 Point(float radial, float angle)
        {
            float offset = MathF.Tan(haloAngle * radial);
            Vector3 direction = Vector3.Normalize(sunDirection
                + tangent * (MathF.Cos(angle) * offset)
                + bitangent * (MathF.Sin(angle) * offset));
            return direction * domeRadius;
        }

        Color Shade(float radial)
        {
            if (radial < 0.2f)
                return new Color(255, 247, 214, 235);
            float halo = 1f - (radial - 0.2f) / 0.8f;
            byte alpha = (byte)(MathHelper.Clamp(halo * halo * 34f, 0, 34));
            return new Color(255, 221, 157, (int)alpha);
        }

        for (int ring = 0; ring < radialSegments; ring++)
        for (int slice = 0; slice < angularSegments; slice++)
        {
            float startAngle = MathHelper.TwoPi * slice / angularSegments;
            float endAngle = MathHelper.TwoPi * (slice + 1) / angularSegments;
            float innerRadius = ring / (float)radialSegments;
            float outerRadius = (ring + 1f) / radialSegments;
            Vector3 a = Point(innerRadius, startAngle);
            Vector3 b = Point(outerRadius, startAngle);
            Vector3 c = Point(outerRadius, endAngle);
            Vector3 d = Point(innerRadius, endAngle);
            Color innerColor = Shade(innerRadius);
            Color outerColor = Shade(outerRadius);
            vertices.Add(new VertexPositionColor(a, innerColor));
            vertices.Add(new VertexPositionColor(b, outerColor));
            vertices.Add(new VertexPositionColor(c, outerColor));
            vertices.Add(new VertexPositionColor(a, innerColor));
            vertices.Add(new VertexPositionColor(c, outerColor));
            vertices.Add(new VertexPositionColor(d, innerColor));
        }

        return vertices.ToArray();
    }

    private static (TerrainVertex[] Base, TerrainVertex[] Detail) BuildDistantTerrain()
    {
        int sideLength = TerrainGridSegments + 1;
        var samples = new TerrainVertex[sideLength * sideLength];
        float gridStep = TerrainHalfExtent * 2f / TerrainGridSegments;
        for (int xIndex = 0; xIndex <= TerrainGridSegments; xIndex++)
        for (int zIndex = 0; zIndex <= TerrainGridSegments; zIndex++)
        {
            float x = -TerrainHalfExtent + xIndex * gridStep;
            float z = -TerrainHalfExtent + zIndex * gridStep;
            var point = TerrainPoint(x, z);
            Color color = point.Color;
            if (point.Position.Y < 0.15f)
                color = Color.Lerp(color, Rgb(92, 150, 74), 0.45f);
            else if (point.Position.Y < 10f)
                color = Color.Lerp(color, Rgb(117, 176, 83), 0.30f);
            samples[xIndex * sideLength + zIndex] =
                new TerrainVertex(point.Position, color, Vector3.Up,
                    new Vector2(x / TerrainTextureTileSize, z / TerrainTextureTileSize));
        }

        for (int xIndex = 0; xIndex <= TerrainGridSegments; xIndex++)
        for (int zIndex = 0; zIndex <= TerrainGridSegments; zIndex++)
        {
            int left = Math.Max(0, xIndex - 1);
            int right = Math.Min(TerrainGridSegments, xIndex + 1);
            int back = Math.Max(0, zIndex - 1);
            int front = Math.Min(TerrainGridSegments, zIndex + 1);
            float heightLeft = samples[left * sideLength + zIndex].Position.Y;
            float heightRight = samples[right * sideLength + zIndex].Position.Y;
            float heightBack = samples[xIndex * sideLength + back].Position.Y;
            float heightFront = samples[xIndex * sideLength + front].Position.Y;
            float distanceX = (right - left) * gridStep;
            float distanceZ = (front - back) * gridStep;
            Vector3 normal = Vector3.Normalize(new Vector3(
                -(heightRight - heightLeft) / distanceX,
                1f,
                -(heightFront - heightBack) / distanceZ));
            int index = xIndex * sideLength + zIndex;
            TerrainVertex sample = samples[index];
            sample.Normal = normal;
            samples[index] = sample;
        }

        var vertices = new List<TerrainVertex>(TerrainGridSegments * TerrainGridSegments * 6);
        for (int xIndex = 0; xIndex < TerrainGridSegments; xIndex++)
        for (int zIndex = 0; zIndex < TerrainGridSegments; zIndex++)
        {
            TerrainVertex a = samples[xIndex * sideLength + zIndex];
            TerrainVertex b = samples[(xIndex + 1) * sideLength + zIndex];
            TerrainVertex c = samples[(xIndex + 1) * sideLength + zIndex + 1];
            TerrainVertex d = samples[xIndex * sideLength + zIndex + 1];
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(a);
            vertices.Add(c);
            vertices.Add(d);
        }

        var detailVertices = new List<TerrainVertex>(260000);
        AddMountainVegetation(vertices, detailVertices);
        AddMountainRocks(vertices, detailVertices);
        AddMeadowCover(detailVertices);
        return (vertices.ToArray(), detailVertices.ToArray());
    }

    private static void AddMountainVegetation(
        List<TerrainVertex> baseVertices,
        List<TerrainVertex> detailVertices)
    {
        var random = new Random(7145);
        const int treeAttempts = 12500;
        const float slopeStep = 7f;
        const int pineSides = 6;
        var ring = new Vector3[pineSides];
        var ringNormals = new Vector3[pineSides];

        for (int i = 0; i < treeAttempts; i++)
        {
            float radius = MathHelper.Lerp(
                MountainStartRadius + 45f, 2580f, MathF.Sqrt((float)random.NextDouble()));
            float angle = (float)random.NextDouble() * MathHelper.TwoPi;
            float x = MathF.Cos(angle) * radius;
            float z = MathF.Sin(angle) * radius;
            float terrainHeight = GetTerrainSurfaceHeight(x, z);
            if (terrainHeight < 10f || terrainHeight > 180f
                || IsNearMountainStream(x, z, 24f)
                || IsNearFlightArch(x, z, 145f))
                continue;

            float grove = TerrainFbm(x * 0.00145f + 31.4f, z * 0.00145f - 19.8f, 3);
            if (grove < 0.35f && random.NextDouble() > 0.14)
                continue;

            float hL = GetTerrainSurfaceHeight(x - slopeStep, z);
            float hR = GetTerrainSurfaceHeight(x + slopeStep, z);
            float hB = GetTerrainSurfaceHeight(x, z - slopeStep);
            float hF = GetTerrainSurfaceHeight(x, z + slopeStep);
            float slope = MathF.Sqrt(
                ((hR - hL) / (slopeStep * 2f)) * ((hR - hL) / (slopeStep * 2f))
                + ((hF - hB) / (slopeStep * 2f)) * ((hF - hB) / (slopeStep * 2f)));
            if (slope > 0.44f)
                continue;

            // Bigger, fuller trees (~1.38x taller) so they read with rich scale from the air.
            float height = (8.5f + (float)random.NextDouble() * 15.5f)
                * (0.85f + grove * 0.45f);
            float width = height * (0.24f + (float)random.NextDouble() * 0.11f);
            List<TerrainVertex> target = height >= 16.5f ? baseVertices : detailVertices;

            Vector3 basePosition = new(x, terrainHeight - 0.55f, z);
            float leanAngle = (float)random.NextDouble() * MathHelper.TwoPi;
            float leanStrength = 0.025f + (float)random.NextDouble() * 0.055f;
            Vector3 upAxis = Vector3.Normalize(new Vector3(
                MathF.Cos(leanAngle) * leanStrength,
                1f,
                MathF.Sin(leanAngle) * leanStrength));
            float turn = (float)random.NextDouble() * MathHelper.TwoPi;
            Vector3 right = Vector3.Normalize(Vector3.Cross(
                upAxis, new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn))));
            Vector3 forward = Vector3.Normalize(Vector3.Cross(right, upAxis));

            Vector3 trunkTop = basePosition + upAxis * (height * 0.48f);
            float trunkHalf = width * 0.12f;
            Color bark = random.Next(2) == 0 ? Rgb(92, 68, 46) : Rgb(78, 58, 40);
            AddSmoothPropTriangle(target,
                basePosition + right * trunkHalf, basePosition - right * trunkHalf, trunkTop,
                forward, -forward, upAxis, bark, bark, bark);
            AddSmoothPropTriangle(target,
                basePosition + forward * trunkHalf, basePosition - forward * trunkHalf, trunkTop,
                right, -right, upAxis, bark, bark, bark);

            // Mix ~32% rounded broadleaf trees in lower/mid elevations for organic variety!
            bool broadleaf = terrainHeight < 98f && random.Next(100) < 32;
            if (broadleaf)
            {
                Color canopyColor = random.Next(4) switch
                {
                    0 => Rgb(56, 134, 52),
                    1 => Rgb(72, 148, 56),
                    2 => Rgb(88, 152, 54),
                    _ => Rgb(50, 122, 54)
                };
                Color canopyShade = Color.Lerp(canopyColor, Rgb(28, 72, 34), 0.36f);
                Color canopyTop = Color.Lerp(canopyColor, Rgb(146, 192, 82), 0.32f);
                float crownR = width * 1.15f;
                float crownH = height * 0.42f;
                Vector3 crownCenter = basePosition + upAxis * (height * 0.66f);

                // Sculpted 2-cluster rounded broadleaf crown with smooth outward normals.
                for (int lobe = 0; lobe < 2; lobe++)
                {
                    Vector3 c = lobe == 0
                        ? crownCenter
                        : crownCenter + (right * ((float)random.NextDouble() - 0.5f)
                            + forward * ((float)random.NextDouble() - 0.5f)) * (crownR * 0.65f)
                            + upAxis * (crownH * 0.25f);
                    float rMul = lobe == 0 ? 1f : 0.72f;
                    float r = crownR * rMul;
                    float h = crownH * rMul;
                    Vector3 topPt = c + upAxis * h;
                    Vector3 botPt = c - upAxis * (h * 0.65f);
                    for (int s = 0; s < pineSides; s++)
                    {
                        float a = turn + MathHelper.TwoPi * s / pineSides;
                        float jit = 0.80f + (float)random.NextDouble() * 0.38f;
                        Vector3 dir = right * MathF.Cos(a) + forward * MathF.Sin(a);
                        ring[s] = c + dir * (r * jit) + upAxis * (((float)random.NextDouble() - 0.5f) * h * 0.22f);
                        ringNormals[s] = Vector3.Normalize(dir * 0.82f + upAxis * 0.57f);
                    }
                    for (int s = 0; s < pineSides; s++)
                    {
                        int next = (s + 1) % pineSides;
                        AddSmoothPropTriangle(target, ring[s], ring[next], topPt,
                            ringNormals[s], ringNormals[next], upAxis,
                            canopyColor, canopyColor, canopyTop);
                        AddSmoothPropTriangle(target, ring[next], ring[s], botPt,
                            ringNormals[next], ringNormals[s], -upAxis,
                            canopyShade, canopyShade, canopyShade);
                    }
                }
                continue;
            }

            // Lush vibrant evergreen pines with smooth radial normals (no harsh facets, no gray!).
            Color baseFoliage = random.Next(5) switch
            {
                0 => Rgb(42, 114, 52),
                1 => Rgb(54, 128, 56),
                2 => Rgb(68, 138, 60),
                3 => Rgb(36, 102, 50),
                _ => Rgb(78, 136, 54)
            };

            for (int tier = 0; tier < 3; tier++)
            {
                float lower = height * (0.20f + tier * 0.22f);
                float upper = height * (0.60f + tier * 0.21f);
                float tierWidth = width * (1.12f - tier * 0.26f);
                float tierTwist = tier * 0.58f + (float)random.NextDouble() * 0.35f;
                Vector3 center = basePosition + upAxis * lower;
                Vector3 peakOffset = (right * ((float)random.NextDouble() - 0.5f)
                    + forward * ((float)random.NextDouble() - 0.5f)) * (tierWidth * 0.14f);
                Vector3 peak = basePosition + upAxis * upper + peakOffset;

                for (int s = 0; s < pineSides; s++)
                {
                    float a = tierTwist + MathHelper.TwoPi * s / pineSides;
                    float jitter = 0.80f + (float)random.NextDouble() * 0.38f;
                    float droop = ((float)random.NextDouble() - 0.5f) * (height * 0.035f);
                    Vector3 radial = right * MathF.Cos(a) + forward * MathF.Sin(a);
                    ring[s] = center + radial * (tierWidth * jitter) + upAxis * droop;
                    ringNormals[s] = Vector3.Normalize(radial * 0.72f + upAxis * 0.69f);
                }

                Color tierBase = tier switch
                {
                    0 => Color.Lerp(baseFoliage, Rgb(26, 72, 36), 0.24f),
                    1 => baseFoliage,
                    _ => Color.Lerp(baseFoliage, Rgb(128, 178, 84), 0.25f)
                };
                Color tierTip = Color.Lerp(tierBase, Rgb(138, 188, 88), 0.28f);

                for (int s = 0; s < pineSides; s++)
                {
                    int next = (s + 1) % pineSides;
                    AddSmoothPropTriangle(target, ring[s], ring[next], peak,
                        ringNormals[s], ringNormals[next], upAxis,
                        tierBase, tierBase, tierTip);
                }
            }
        }
    }

    private static void AddMountainRocks(
        List<TerrainVertex> baseVertices,
        List<TerrainVertex> detailVertices)
    {
        var random = new Random(29531);
        const int outcropClusters = 680;
        const int looseBoulders = 900;
        const float sampleOffset = 6f;

        for (int i = 0; i < outcropClusters; i++)
        {
            float radius = MathHelper.Lerp(540f, 3150f, MathF.Sqrt((float)random.NextDouble()));
            float angle = (float)random.NextDouble() * MathHelper.TwoPi;
            float x = MathF.Cos(angle) * radius;
            float z = MathF.Sin(angle) * radius;
            float groundHeight = GetTerrainSurfaceHeight(x, z);
            if (groundHeight < 7f || IsNearMountainStream(x, z, 22f)
                || IsNearFlightArch(x, z, 130f))
                continue;

            float left = GetTerrainSurfaceHeight(x - sampleOffset, z);
            float rightHeight = GetTerrainSurfaceHeight(x + sampleOffset, z);
            float back = GetTerrainSurfaceHeight(x, z - sampleOffset);
            float front = GetTerrainSurfaceHeight(x, z + sampleOffset);
            Vector3 normal = Vector3.Normalize(new Vector3(
                left - rightHeight, sampleOffset * 2f, back - front));

            // Bias larger dramatic outcrops toward steeper ridges and higher elevations.
            float slope = 1f - normal.Y;
            float elevationBoost = SmoothRange(groundHeight, 45f, 165f);
            float heroSize = (5.2f + (float)random.NextDouble() * 9.5f)
                * (0.85f + slope * 1.4f + elevationBoost * 0.45f);
            float heroHeight = heroSize * (0.42f + (float)random.NextDouble() * 0.58f);
            Color clusterStone = PickStoneColor(random, groundHeight);

            AddOrganicBoulder(baseVertices, random, x, z, groundHeight, normal,
                heroSize, heroHeight, clusterStone, elevationBoost);

            // Satellite rocks around each outcrop -> detail LOD buffer
            int satellites = 2 + random.Next(3);
            for (int s = 0; s < satellites; s++)
            {
                float satAngle = (float)random.NextDouble() * MathHelper.TwoPi;
                float satDist = heroSize * (0.65f + (float)random.NextDouble() * 1.35f);
                float sx = x + MathF.Cos(satAngle) * satDist;
                float sz = z + MathF.Sin(satAngle) * satDist;
                float sg = GetTerrainSurfaceHeight(sx, sz);
                if (sg < 4f)
                    continue;
                float satSize = heroSize * (0.28f + (float)random.NextDouble() * 0.38f);
                float satHeight = satSize * (0.35f + (float)random.NextDouble() * 0.52f);
                Color satStone = Color.Lerp(clusterStone, PickStoneColor(random, sg), 0.35f);
                AddOrganicBoulder(detailVertices, random, sx, sz, sg, normal,
                    satSize, satHeight, satStone, elevationBoost);
            }
        }

        // Smaller scattered hillside stones (detail LOD buffer)
        for (int i = 0; i < looseBoulders; i++)
        {
            float radius = MathHelper.Lerp(520f, 2950f, MathF.Sqrt((float)random.NextDouble()));
            float angle = (float)random.NextDouble() * MathHelper.TwoPi;
            float x = MathF.Cos(angle) * radius;
            float z = MathF.Sin(angle) * radius;
            float groundHeight = GetTerrainSurfaceHeight(x, z);
            if (groundHeight < 6f || IsNearMountainStream(x, z, 20f)
                || IsNearFlightArch(x, z, 120f))
                continue;

            float left = GetTerrainSurfaceHeight(x - sampleOffset, z);
            float rightHeight = GetTerrainSurfaceHeight(x + sampleOffset, z);
            float back = GetTerrainSurfaceHeight(x, z - sampleOffset);
            float front = GetTerrainSurfaceHeight(x, z + sampleOffset);
            Vector3 normal = Vector3.Normalize(new Vector3(
                left - rightHeight, sampleOffset * 2f, back - front));
            float size = 2.1f + (float)random.NextDouble() * 4.8f;
            float height = size * (0.34f + (float)random.NextDouble() * 0.55f);
            float elevationBoost = SmoothRange(groundHeight, 45f, 165f);
            AddOrganicBoulder(detailVertices, random, x, z, groundHeight, normal,
                size, height, PickStoneColor(random, groundHeight), elevationBoost);
        }
    }

    private static Color PickStoneColor(Random random, float groundHeight)
    {
        Color baseStone = random.Next(5) switch
        {
            0 => Rgb(122, 114, 98),
            1 => Rgb(142, 131, 108),
            2 => Rgb(106, 104, 94),
            3 => Rgb(150, 138, 114),
            _ => Rgb(96, 98, 92)
        };
        float highTint = SmoothRange(groundHeight, 125f, 205f) * 0.35f;
        return Color.Lerp(baseStone, Rgb(178, 174, 162), highTint);
    }

    private static void AddOrganicBoulder(
        List<TerrainVertex> vertices,
        Random random,
        float x,
        float z,
        float groundHeight,
        Vector3 terrainNormal,
        float size,
        float height,
        Color stone,
        float elevationBoost)
    {
        // Blend rock up-axis between world Up and terrain normal so boulders sit
        // naturally on hills without looking pasted perpendicular to cliffs.
        Vector3 up = Vector3.Normalize(Vector3.Lerp(Vector3.Up, terrainNormal, 0.45f));
        Vector3 right = Vector3.Cross(up, Vector3.UnitZ);
        if (right.LengthSquared() < 0.001f)
            right = Vector3.UnitX;
        else
            right.Normalize();
        Vector3 forward = Vector3.Normalize(Vector3.Cross(right, up));

        // Sink base slightly into the ground so rocks never float on slopes.
        Vector3 center = new(x, groundHeight - height * 0.26f, z);
        float rotation = (float)random.NextDouble() * MathHelper.TwoPi;
        float cosR = MathF.Cos(rotation);
        float sinR = MathF.Sin(rotation);
        float stretchX = 0.72f + (float)random.NextDouble() * 0.68f;
        float stretchZ = 0.72f + (float)random.NextDouble() * 0.68f;

        // Asymmetric skew/ridge vector so each boulder has a broken natural silhouette.
        Vector3 topShift = (right * ((float)random.NextDouble() - 0.5f) * 0.45f
            + forward * ((float)random.NextDouble() - 0.5f) * 0.45f) * size;
        float slopeTiltX = ((float)random.NextDouble() - 0.5f) * 0.35f;
        float slopeTiltZ = ((float)random.NextDouble() - 0.5f) * 0.35f;

        const int sides = 7;
        var baseRing = new Vector3[sides];
        var midRing = new Vector3[sides];
        var capRing = new Vector3[sides];

        for (int s = 0; s < sides; s++)
        {
            float a = MathHelper.TwoPi * s / sides
                + ((float)random.NextDouble() - 0.5f) * 0.24f;
            float radialJitter = 0.68f + (float)random.NextDouble() * 0.52f;
            float lx = MathF.Cos(a) * size * stretchX * radialJitter;
            float lz = MathF.Sin(a) * size * stretchZ * radialJitter;
            float rx = lx * cosR - lz * sinR;
            float rz = lx * sinR + lz * cosR;
            Vector3 radial = right * rx + forward * rz;
            float tiltOffset = (rx * slopeTiltX + rz * slopeTiltZ) * (height / Math.Max(size, 1f));

            baseRing[s] = center + radial;
            float midScale = 0.80f + (float)random.NextDouble() * 0.22f;
            float midHeight = height * (0.50f + (float)random.NextDouble() * 0.16f);
            midRing[s] = center + radial * midScale + topShift * 0.45f + up * (midHeight + tiltOffset * 0.5f);

            float capScale = 0.34f + (float)random.NextDouble() * 0.22f;
            float capHeight = height * (0.92f + (float)random.NextDouble() * 0.14f);
            capRing[s] = center + radial * capScale + topShift + up * (capHeight + tiltOffset);
        }

        // Fractured flat/sloped top plateau instead of a pointy pyramid peak.
        Vector3 capCenter = center + topShift + up * (height * (1.02f + (float)random.NextDouble() * 0.08f));
        Color mossTop = Color.Lerp(stone, Rgb(92, 114, 70),
            (1f - elevationBoost) * (0.18f + (float)random.NextDouble() * 0.22f));
        Color darkCrevice = Color.Lerp(stone, Rgb(54, 56, 50), 0.34f);
        Color sunlitFacet = Color.Lerp(stone, Rgb(186, 174, 146), 0.20f);

        for (int s = 0; s < sides; s++)
        {
            int next = (s + 1) % sides;
            Color lowerFace = s % 2 == 0
                ? Color.Lerp(stone, darkCrevice, 0.25f)
                : Color.Lerp(stone, darkCrevice, 0.42f);
            Color upperFace = s % 3 == 0
                ? sunlitFacet
                : Color.Lerp(stone, sunlitFacet, 0.35f);

            AddTerrainTriangle(vertices, baseRing[s], baseRing[next], midRing[next], lowerFace);
            AddTerrainTriangle(vertices, baseRing[s], midRing[next], midRing[s],
                Color.Lerp(lowerFace, stone, 0.3f));
            AddTerrainTriangle(vertices, midRing[s], midRing[next], capRing[next], upperFace);
            AddTerrainTriangle(vertices, midRing[s], capRing[next], capRing[s],
                Color.Lerp(upperFace, mossTop, 0.25f));
            AddTerrainTriangle(vertices, capRing[s], capRing[next], capCenter,
                Color.Lerp(mossTop, sunlitFacet, 0.22f));
        }
    }

    private static void AddTerrainTriangle(
        List<TerrainVertex> vertices, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 0.0001f)
            normal = Vector3.Up;
        else
            normal.Normalize();
        if (normal.Y < 0)
            normal = -normal;
        // Alpha=0 tells Terrain.fx this is a prop (rock/grass/tree), not terrain cliff.
        Color propColor = new(color.R, color.G, color.B, (byte)0);
        vertices.Add(new TerrainVertex(a, propColor, normal,
            new Vector2(a.X / TerrainTextureTileSize, a.Z / TerrainTextureTileSize)));
        vertices.Add(new TerrainVertex(b, propColor, normal,
            new Vector2(b.X / TerrainTextureTileSize, b.Z / TerrainTextureTileSize)));
        vertices.Add(new TerrainVertex(c, propColor, normal,
            new Vector2(c.X / TerrainTextureTileSize, c.Z / TerrainTextureTileSize)));
    }

    private static void AddSmoothPropTriangle(
        List<TerrainVertex> vertices,
        Vector3 a, Vector3 b, Vector3 c,
        Vector3 nA, Vector3 nB, Vector3 nC,
        Color colorA, Color colorB, Color colorC)
    {
        Color pA = new(colorA.R, colorA.G, colorA.B, (byte)0);
        Color pB = new(colorB.R, colorB.G, colorB.B, (byte)0);
        Color pC = new(colorC.R, colorC.G, colorC.B, (byte)0);
        vertices.Add(new TerrainVertex(a, pA, nA,
            new Vector2(a.X / TerrainTextureTileSize, a.Z / TerrainTextureTileSize)));
        vertices.Add(new TerrainVertex(b, pB, nB,
            new Vector2(b.X / TerrainTextureTileSize, b.Z / TerrainTextureTileSize)));
        vertices.Add(new TerrainVertex(c, pC, nC,
            new Vector2(c.X / TerrainTextureTileSize, c.Z / TerrainTextureTileSize)));
    }

    private static VertexPositionColor[] BuildMountainWaterGeometry()
    {
        var vertices = new List<VertexPositionColor>(MountainStreamCount * 128 * 30);
        const int streamSegments = 128;
        const float waterOffset = 0.62f;
        const float bankWidth = 19f;
        const float channelWidth = 10f;

        for (int stream = 0; stream < MountainStreamCount; stream++)
        {
            for (int segment = 0; segment < streamSegments; segment++)
            {
                float startProgress = segment / (float)streamSegments;
                float endProgress = (segment + 1f) / streamSegments;
                Vector3 start = GetMountainStreamPoint(stream, startProgress);
                Vector3 end = GetMountainStreamPoint(stream, endProgress);
                Vector2 direction = Vector2.Normalize(new Vector2(end.X - start.X, end.Z - start.Z));
                Vector2 side = new(-direction.Y, direction.X);
                Vector3 startLeftBank = OffsetStreamPoint(start, side, -bankWidth, waterOffset);
                Vector3 startLeftWater = OffsetStreamPoint(start, side, -channelWidth, waterOffset + 0.08f);
                Vector3 startRightWater = OffsetStreamPoint(start, side, channelWidth, waterOffset + 0.08f);
                Vector3 startRightBank = OffsetStreamPoint(start, side, bankWidth, waterOffset);
                Vector3 endLeftBank = OffsetStreamPoint(end, side, -bankWidth, waterOffset);
                Vector3 endLeftWater = OffsetStreamPoint(end, side, -channelWidth, waterOffset + 0.08f);
                Vector3 endRightWater = OffsetStreamPoint(end, side, channelWidth, waterOffset + 0.08f);
                Vector3 endRightBank = OffsetStreamPoint(end, side, bankWidth, waterOffset);

                AddColoredQuad(vertices, startLeftBank, startLeftWater, endLeftWater, endLeftBank,
                    new Color(178, 215, 187, 0), new Color(93, 196, 206, 126),
                    new Color(93, 196, 206, 126), new Color(178, 215, 187, 0));
                AddColoredQuad(vertices, startLeftWater, startRightWater, endRightWater, endLeftWater,
                    new Color(90, 190, 207, 142), new Color(80, 175, 198, 142),
                    new Color(80, 175, 198, 142), new Color(90, 190, 207, 142));
                AddColoredQuad(vertices, startRightWater, startRightBank, endRightBank, endRightWater,
                    new Color(93, 196, 206, 126), new Color(178, 215, 187, 0),
                    new Color(178, 215, 187, 0), new Color(93, 196, 206, 126));
            }

            AddStreamCascades(vertices, stream);
            AddStreamPool(vertices, stream);
        }

        return vertices.ToArray();
    }

    private static void AddStreamCascades(List<VertexPositionColor> vertices, int stream)
    {
        const float waterOffset = 0.9f;
        const float halfWidth = 9f;
        foreach (float progress in new[] { 0.28f, 0.54f, 0.79f })
        {
            Vector3 upper = GetMountainStreamPoint(stream, progress);
            Vector3 lower = GetMountainStreamPoint(stream, Math.Min(0.98f, progress + 0.038f));
            if (upper.Y - lower.Y < 2.2f)
                continue;

            float upperRadius = MathHelper.Lerp(1450f, 3400f, progress);
            float angle = GetMountainStreamAngle(stream, upperRadius);
            Vector2 side = new(-MathF.Sin(angle), MathF.Cos(angle));
            Vector3 upperLeft = OffsetStreamPoint(upper, side, -halfWidth, waterOffset);
            Vector3 upperRight = OffsetStreamPoint(upper, side, halfWidth, waterOffset);
            Vector3 lowerLeft = OffsetStreamPoint(lower, side, -halfWidth, waterOffset);
            Vector3 lowerRight = OffsetStreamPoint(lower, side, halfWidth, waterOffset);
            AddColoredQuad(vertices, upperLeft, upperRight, lowerRight, lowerLeft,
                new Color(112, 218, 228, 172), new Color(112, 218, 228, 172),
                new Color(74, 176, 202, 126), new Color(74, 176, 202, 126));

            Vector3 foamLeft = lowerLeft + Vector3.Up * 0.16f;
            Vector3 foamRight = lowerRight + Vector3.Up * 0.16f;
            AddColoredQuad(vertices, foamLeft, foamRight,
                foamRight + Vector3.Up * 0.22f, foamLeft + Vector3.Up * 0.22f,
                new Color(218, 246, 235, 190), new Color(218, 246, 235, 190),
                new Color(218, 246, 235, 0), new Color(218, 246, 235, 0));
        }
    }

    private static void AddStreamPool(List<VertexPositionColor> vertices, int stream)
    {
        Vector3 center = GetMountainStreamPoint(stream, 1f);
        const int segments = 20;
        const float radius = 30f;
        Vector3 poolCenter = new(center.X, center.Y + 0.76f, center.Z);
        for (int segment = 0; segment < segments; segment++)
        {
            float startAngle = MathHelper.TwoPi * segment / segments;
            float endAngle = MathHelper.TwoPi * (segment + 1f) / segments;
            float startRadius = radius * (0.92f + 0.08f * MathF.Sin(segment * 3.4f));
            float endRadius = radius * (0.92f + 0.08f * MathF.Sin((segment + 1f) * 3.4f));
            Vector3 a = new(poolCenter.X + MathF.Cos(startAngle) * startRadius,
                poolCenter.Y, poolCenter.Z + MathF.Sin(startAngle) * startRadius);
            Vector3 b = new(poolCenter.X + MathF.Cos(endAngle) * endRadius,
                poolCenter.Y, poolCenter.Z + MathF.Sin(endAngle) * endRadius);
            Color deep = new(62, 153, 183, 142);
            Color shore = new(116, 204, 211, 96);
            vertices.Add(new VertexPositionColor(poolCenter, deep));
            vertices.Add(new VertexPositionColor(a, deep));
            vertices.Add(new VertexPositionColor(b, shore));
        }
    }

    private static Vector3 GetMountainStreamPoint(int stream, float progress)
    {
        float radius = MathHelper.Lerp(1450f, 3400f, progress);
        float angle = GetMountainStreamAngle(stream, radius);
        float x = MathF.Cos(angle) * radius;
        float z = MathF.Sin(angle) * radius;
        return new Vector3(x, GetTerrainSurfaceHeight(x, z), z);
    }

    private static float GetMountainStreamAngle(int stream, float radius)
    {
        float baseAngle = MathHelper.TwoPi * stream / MountainStreamCount;
        return baseAngle
            + 0.075f * MathF.Sin(radius * 0.0028f + stream * 1.73f)
            + 0.028f * MathF.Sin(radius * 0.0071f - stream * 0.91f);
    }

    private static Vector3 OffsetStreamPoint(Vector3 center, Vector2 side, float offset, float heightOffset)
    {
        float x = center.X + side.X * offset;
        float z = center.Z + side.Y * offset;
        return new Vector3(x, GetTerrainSurfaceHeight(x, z) + heightOffset, z);
    }

    private void DrawMountainStreamFlow()
    {
        const int streaksPerStream = 8;
        List<VertexPositionColor> vertices = dynamicVertices;
        vertices.Clear();
        for (int stream = 0; stream < MountainStreamCount; stream++)
        for (int streak = 0; streak < streaksPerStream; streak++)
        {
            float progress = ((elapsed * 0.045f + streak / (float)streaksPerStream
                + stream * 0.173f) % 1f) * 0.955f;
            float segmentLength = 0.035f + (streak % 3) * 0.01f;
            float endProgress = Math.Min(0.995f, progress + segmentLength);
            Vector3 start = GetMountainStreamPoint(stream, progress);
            Vector3 end = GetMountainStreamPoint(stream, endProgress);
            Vector2 delta2D = new(end.X - start.X, end.Z - start.Z);
            if (delta2D.LengthSquared() < 0.0001f)
                continue;
            Vector2 direction = Vector2.Normalize(delta2D);
            Vector2 side = new(-direction.Y, direction.X);
            float width = 0.65f + streak % 3 * 0.32f;
            Vector3 startLeft = OffsetStreamPoint(start, side, -width, 1.08f);
            Vector3 startRight = OffsetStreamPoint(start, side, width, 1.08f);
            Vector3 endLeft = OffsetStreamPoint(end, side, -width, 1.08f);
            Vector3 endRight = OffsetStreamPoint(end, side, width, 1.08f);
            byte alpha = (byte)(92 + streak % 3 * 32);
            Color highlight = new(211, 247, 241, (int)alpha);
            Color fade = new(151, 221, 225, 28);
            AddColoredQuad(vertices, startLeft, startRight, endRight, endLeft,
                highlight, highlight, fade, fade);
        }

        DrawTranslucentTriangles(vertices);
    }

    private static void AddMeadowCover(List<TerrainVertex> vertices)
    {
        var random = new Random(68117);
        const int clumpCount = 5200;
        const float terrainSampleOffset = 5f;
        Color[] grassColors =
        {
            Rgb(56, 111, 44),
            Rgb(72, 131, 47),
            Rgb(87, 143, 57),
            Rgb(105, 151, 65),
            Rgb(48, 101, 48)
        };

        for (int i = 0; i < clumpCount; i++)
        {
            float radius = MathHelper.Lerp(500f, 2600f, MathF.Sqrt((float)random.NextDouble()));
            float angle = (float)random.NextDouble() * MathHelper.TwoPi;
            float x = MathF.Cos(angle) * radius;
            float z = MathF.Sin(angle) * radius;
            float height = GetTerrainSurfaceHeight(x, z);
            if (height > 92f || IsNearFlightArch(x, z, 155f)
                || IsNearMountainStream(x, z, 22f))
                continue;

            float left = GetTerrainSurfaceHeight(x - terrainSampleOffset, z);
            float rightHeight = GetTerrainSurfaceHeight(x + terrainSampleOffset, z);
            float back = GetTerrainSurfaceHeight(x, z - terrainSampleOffset);
            float front = GetTerrainSurfaceHeight(x, z + terrainSampleOffset);
            Vector3 normal = Vector3.Normalize(new Vector3(
                left - rightHeight, terrainSampleOffset * 2f, back - front));
            Vector3 tangent = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, normal));
            if (tangent.LengthSquared() < 0.001f)
                tangent = Vector3.UnitX;
            Vector3 bitangent = Vector3.Normalize(Vector3.Cross(normal, tangent));
            Vector3 basePosition = new(x, height + 0.12f, z);
            float bladeHeight = 1.4f + (float)random.NextDouble() * 2.4f;
            float bladeWidth = 0.22f + (float)random.NextDouble() * 0.24f;
            Color grass = grassColors[random.Next(grassColors.Length)];

            for (int blade = 0; blade < 3; blade++)
            {
                float bladeAngle = MathHelper.TwoPi * blade / 3f
                    + (float)random.NextDouble() * 0.35f;
                Vector3 side = tangent * MathF.Cos(bladeAngle) + bitangent * MathF.Sin(bladeAngle);
                Vector3 lean = (tangent * MathF.Sin(bladeAngle) - bitangent * MathF.Cos(bladeAngle))
                    * bladeHeight * 0.18f;
                Vector3 leftTip = basePosition - side * bladeWidth + normal * bladeHeight * 0.58f + lean;
                Vector3 rightTip = basePosition + side * bladeWidth + normal * bladeHeight * 0.58f + lean;
                Vector3 tip = basePosition + normal * bladeHeight + lean;
                Color shadedGrass = blade == 0 ? grass : Color.Lerp(grass, Rgb(132, 159, 72), 0.14f);
                AddTerrainTriangle(vertices, basePosition, leftTip, tip, shadedGrass);
                AddTerrainTriangle(vertices, basePosition, tip, rightTip,
                    Color.Lerp(shadedGrass, Rgb(39, 88, 43), 0.12f));
            }

            if (random.Next(9) == 0)
            {
                Color flower = random.Next(3) switch
                {
                    0 => Rgb(240, 216, 139),
                    1 => Rgb(226, 236, 214),
                    _ => Rgb(222, 164, 133)
                };
                Vector3 bloom = basePosition + normal * (bladeHeight * 0.78f);
                Vector3 bloomSide = tangent * 0.2f;
                AddTerrainTriangle(vertices,
                    bloom - bloomSide, bloom + bloomSide, bloom + bitangent * 0.18f, flower);
            }
        }
    }

    private static bool IsNearFlightArch(float x, float z, float clearance)
    {
        for (int direction = 0; direction < 4; direction++)
        for (int radiusIndex = 0; radiusIndex < FlightArchRadii.Length; radiusIndex++)
        {
            float angle = direction * MathHelper.PiOver2 + MathHelper.PiOver4;
            float centerX = MathF.Cos(angle) * FlightArchRadii[radiusIndex];
            float centerZ = MathF.Sin(angle) * FlightArchRadii[radiusIndex];
            float offsetX = x - centerX;
            float offsetZ = z - centerZ;
            if (offsetX * offsetX + offsetZ * offsetZ < clearance * clearance)
                return true;
        }

        return false;
    }

    private static bool IsNearMountainStream(float x, float z, float clearance)
    {
        float radius = MathF.Sqrt(x * x + z * z);
        if (radius < 1320f || radius > 3620f)
            return false;

        float angle = MathF.Atan2(z, x);
        for (int stream = 0; stream < MountainStreamCount; stream++)
        {
            float distance = Math.Abs(MathHelper.WrapAngle(
                angle - GetMountainStreamAngle(stream, radius))) * radius;
            if (distance < clearance)
                return true;
        }

        return false;
    }

    private static FlightArch[] BuildFlightArches()
    {
        var arches = new List<FlightArch>();
        const float outerRadius = 118f;
        const float springHeight = 56f;
        for (int direction = 0; direction < 4; direction++)
        {
            float angle = direction * MathHelper.PiOver2 + MathHelper.PiOver4;
            Vector3 forward = new(MathF.Cos(angle), 0, MathF.Sin(angle));
            Vector3 right = new(-forward.Z, 0, forward.X);
            foreach (float radius in FlightArchRadii)
            {
                float x = forward.X * radius;
                float z = forward.Z * radius;
                float leftGround = GetTerrainSurfaceHeight(
                    x - right.X * outerRadius, z - right.Z * outerRadius);
                float rightGround = GetTerrainSurfaceHeight(
                    x + right.X * outerRadius, z + right.Z * outerRadius);
                float centerGround = GetTerrainSurfaceHeight(x, z);
                float baseHeight = Math.Max(leftGround, rightGround) + 1.5f;
                arches.Add(new FlightArch(
                    new Vector3(x, baseHeight, z), forward, right, baseHeight, 10f,
                    centerGround, outerRadius, 82f, springHeight));
            }
        }

        return arches.ToArray();
    }

    private static VertexPositionColor[] BuildFlightArchGeometry(FlightArch[] arches)
    {
        var vertices = new List<VertexPositionColor>();
        Vector3 sunDir = Vector3.Normalize(new Vector3(-0.50f, 0.55f, -0.67f));

        Color ShadeStone(Color baseCol, Vector3 normal)
        {
            if (normal.LengthSquared() > 0.0001f) normal.Normalize();
            else normal = Vector3.Up;
            float diff = MathF.Max(0f, Vector3.Dot(normal, sunDir));
            float sky = normal.Y * 0.5f + 0.5f;
            float lit = (0.48f + sky * 0.24f) + diff * 0.52f;
            return new Color(
                (byte)Math.Clamp((int)(baseCol.R * lit), 0, 255),
                (byte)Math.Clamp((int)(baseCol.G * lit), 0, 255),
                (byte)Math.Clamp((int)(baseCol.B * lit), 0, 255));
        }

        foreach (FlightArch arch in arches)
        {
            float midRadius = (arch.InnerRadius + arch.OuterRadius) * 0.5f;
            float legHalfWidth = (arch.OuterRadius - arch.InnerRadius) * 0.5f;
            float leftGround = GetTerrainSurfaceHeight(
                arch.Center.X - arch.Right.X * midRadius,
                arch.Center.Z - arch.Right.Z * midRadius);
            float rightGround = GetTerrainSurfaceHeight(
                arch.Center.X + arch.Right.X * midRadius,
                arch.Center.Z + arch.Right.Z * midRadius);

            // Aligned, grounded tapered stone pillars centered directly under each arch leg (zero overhang!)
            AddArchSupport(vertices, arch, -midRadius, legHalfWidth, leftGround, ShadeStone);
            AddArchSupport(vertices, arch, midRadius, legHalfWidth, rightGround, ShadeStone);

            // Smooth continuous stone arch ring (shared vertices -> zero stair-stepping or jagged gaps!)
            const int segments = 36;
            var outerFront = new Vector3[segments + 1];
            var innerFront = new Vector3[segments + 1];
            var outerBack = new Vector3[segments + 1];
            var innerBack = new Vector3[segments + 1];
            var frontCol = new Color[segments + 1];
            var backCol = new Color[segments + 1];
            var topCol = new Color[segments + 1];
            var underCol = new Color[segments + 1];

            for (int i = 0; i <= segments; i++)
            {
                float angle = MathHelper.Pi * i / segments;
                float cos = MathF.Cos(angle);
                float sin = MathF.Sin(angle);
                // Smooth subtle weathering along the arch crest (zero seam at ends i=0 and i=segments)
                float endPin = MathF.Sin(angle);
                float weather = MathF.Sin(angle * 7f + 0.6f) * 1.4f * endPin;
                float outer = arch.OuterRadius + weather;
                float inner = arch.InnerRadius + weather * 0.35f;
                float depth = arch.HalfDepth * (1f + 0.08f * endPin);

                Vector3 outPos = arch.Center + arch.Right * (cos * outer) + Vector3.Up * (arch.SpringHeight + sin * outer);
                Vector3 inPos = arch.Center + arch.Right * (cos * inner) + Vector3.Up * (arch.SpringHeight + sin * inner);

                outerFront[i] = outPos - arch.Forward * depth;
                innerFront[i] = inPos - arch.Forward * depth;
                outerBack[i] = outPos + arch.Forward * depth;
                innerBack[i] = inPos + arch.Forward * depth;

                Color baseStone = Color.Lerp(Rgb(136, 128, 114), Rgb(172, 160, 138),
                    0.5f + 0.5f * MathF.Sin(angle * 5f + 0.8f));
                // Subtle moss near top crest
                if (sin > 0.72f)
                    baseStone = Color.Lerp(baseStone, Rgb(92, 122, 74), (sin - 0.72f) * 0.9f);

                Vector3 radialOut = arch.Right * cos + Vector3.Up * sin;
                frontCol[i] = ShadeStone(baseStone, -arch.Forward);
                backCol[i] = ShadeStone(baseStone, arch.Forward);
                topCol[i] = ShadeStone(baseStone, radialOut);
                underCol[i] = ShadeStone(baseStone, -radialOut);
            }

            for (int i = 0; i < segments; i++)
            {
                AddColoredQuad(vertices, outerFront[i], outerFront[i + 1], innerFront[i + 1], innerFront[i],
                    frontCol[i], frontCol[i + 1], frontCol[i + 1], frontCol[i]);
                AddColoredQuad(vertices, outerBack[i + 1], outerBack[i], innerBack[i], innerBack[i + 1],
                    backCol[i + 1], backCol[i], backCol[i], backCol[i + 1]);
                AddColoredQuad(vertices, outerFront[i], outerBack[i], outerBack[i + 1], outerFront[i + 1],
                    topCol[i], topCol[i], topCol[i + 1], topCol[i + 1]);
                AddColoredQuad(vertices, innerFront[i + 1], innerBack[i + 1], innerBack[i], innerFront[i],
                    underCol[i + 1], underCol[i + 1], underCol[i], underCol[i]);
            }
        }

        return vertices.ToArray();
    }

    private static void AddArchSupport(
        List<VertexPositionColor> vertices,
        FlightArch arch,
        float lateral,
        float legHalfWidth,
        float ground,
        Func<Color, Vector3, Color> shadeStone)
    {
        // Tapered stone pier sunk deeply (-28 units) into the hillside so it never floats on slopes
        float bottom = ground - arch.BaseHeight - 28f;
        float top = arch.SpringHeight + 1.5f;
        Vector3 baseCenter = arch.Center + arch.Right * lateral + Vector3.Up * bottom;
        Vector3 topCenter = arch.Center + arch.Right * lateral + Vector3.Up * top;

        float topW = legHalfWidth;
        float botW = legHalfWidth * 1.28f;
        float topD = arch.HalfDepth;
        float botD = arch.HalfDepth * 1.32f;

        Vector3 b00 = baseCenter - arch.Right * botW - arch.Forward * botD;
        Vector3 b10 = baseCenter + arch.Right * botW - arch.Forward * botD;
        Vector3 b11 = baseCenter + arch.Right * botW + arch.Forward * botD;
        Vector3 b01 = baseCenter - arch.Right * botW + arch.Forward * botD;

        Vector3 t00 = topCenter - arch.Right * topW - arch.Forward * topD;
        Vector3 t10 = topCenter + arch.Right * topW - arch.Forward * topD;
        Vector3 t11 = topCenter + arch.Right * topW + arch.Forward * topD;
        Vector3 t01 = topCenter - arch.Right * topW + arch.Forward * topD;

        Color stoneTop = Rgb(146, 136, 118);
        Color stoneBot = Rgb(96, 110, 82); // Mossy stone base blending into hillside grass

        Color cFrontT = shadeStone(stoneTop, -arch.Forward);
        Color cFrontB = shadeStone(stoneBot, -arch.Forward);
        Color cBackT = shadeStone(stoneTop, arch.Forward);
        Color cBackB = shadeStone(stoneBot, arch.Forward);
        Color cLeftT = shadeStone(stoneTop, -arch.Right);
        Color cLeftB = shadeStone(stoneBot, -arch.Right);
        Color cRightT = shadeStone(stoneTop, arch.Right);
        Color cRightB = shadeStone(stoneBot, arch.Right);

        AddColoredQuad(vertices, b00, b10, t10, t00, cFrontB, cFrontB, cFrontT, cFrontT);
        AddColoredQuad(vertices, b11, b01, t01, t11, cBackB, cBackB, cBackT, cBackT);
        AddColoredQuad(vertices, b01, b00, t00, t01, cLeftB, cLeftB, cLeftT, cLeftT);
        AddColoredQuad(vertices, b10, b11, t11, t10, cRightB, cRightB, cRightT, cRightT);
    }

    private static VertexPositionColor[] BuildWaterfallGeometry(FlightArch[] arches)
    {
        // Removed flat vertical floating water sheets that sliced awkwardly out of organic hillsides.
        _ = arches;
        return Array.Empty<VertexPositionColor>();
    }

    private void DrawWaterfallFlow()
    {
    }

    private static void AddSolidBox(
        List<VertexPositionColor> vertices,
        Vector3 center,
        Vector3 right,
        Vector3 up,
        Vector3 forward,
        float halfRight,
        float halfUp,
        float halfForward,
        Color color)
    {
        Vector3 a = center - right * halfRight - up * halfUp - forward * halfForward;
        Vector3 b = center + right * halfRight - up * halfUp - forward * halfForward;
        Vector3 c = center + right * halfRight + up * halfUp - forward * halfForward;
        Vector3 d = center - right * halfRight + up * halfUp - forward * halfForward;
        Vector3 e = center - right * halfRight - up * halfUp + forward * halfForward;
        Vector3 f = center + right * halfRight - up * halfUp + forward * halfForward;
        Vector3 g = center + right * halfRight + up * halfUp + forward * halfForward;
        Vector3 h = center - right * halfRight + up * halfUp + forward * halfForward;

        AddQuad(vertices, e, f, g, h, color);
        AddQuad(vertices, b, a, d, c, Color.Lerp(color, Rgb(31, 44, 51), 0.24f));
        AddQuad(vertices, a, e, h, d, Color.Lerp(color, Rgb(31, 44, 51), 0.16f));
        AddQuad(vertices, f, b, c, g, Color.Lerp(color, Rgb(160, 190, 188), 0.14f));
        AddQuad(vertices, d, h, g, c, Color.Lerp(color, Rgb(160, 190, 188), 0.2f));
        AddQuad(vertices, a, b, f, e, Color.Lerp(color, Rgb(31, 44, 51), 0.12f));
    }

    private static void AddMountainTriangle(
        List<TerrainVertex> vertices, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        if (normal.Y < 0)
            normal = -normal;
        vertices.Add(new TerrainVertex(a, color, normal,
            new Vector2(a.X / TerrainTextureTileSize, a.Z / TerrainTextureTileSize)));
        vertices.Add(new TerrainVertex(b, color, normal,
            new Vector2(b.X / TerrainTextureTileSize, b.Z / TerrainTextureTileSize)));
        vertices.Add(new TerrainVertex(c, color, normal,
            new Vector2(c.X / TerrainTextureTileSize, c.Z / TerrainTextureTileSize)));
    }

    private static float TerrainHash2D(int x, int z)
    {
        uint h = unchecked((uint)(x * 374761393 + z * 668265263 + 1442695041));
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777215f;
    }

    private static float TerrainValueNoise(float x, float z)
    {
        int x0 = (int)MathF.Floor(x);
        int z0 = (int)MathF.Floor(z);
        float tx = x - x0;
        float tz = z - z0;
        tx = tx * tx * (3f - 2f * tx);
        tz = tz * tz * (3f - 2f * tz);
        float a = TerrainHash2D(x0, z0);
        float b = TerrainHash2D(x0 + 1, z0);
        float c = TerrainHash2D(x0, z0 + 1);
        float d = TerrainHash2D(x0 + 1, z0 + 1);
        return MathHelper.Lerp(MathHelper.Lerp(a, b, tx), MathHelper.Lerp(c, d, tx), tz);
    }

    private static float TerrainFbm(float x, float z, int octaves)
    {
        float sum = 0f;
        float amplitude = 0.5f;
        float weight = 0f;
        float px = x;
        float pz = z;
        for (int i = 0; i < octaves; i++)
        {
            sum += TerrainValueNoise(px, pz) * amplitude;
            weight += amplitude;
            // Rotate slightly each octave to eliminate grid-aligned ridges.
            float nx = px * 1.64f - pz * 1.18f + 13.7f;
            float nz = px * 1.18f + pz * 1.64f - 9.2f;
            px = nx;
            pz = nz;
            amplitude *= 0.5f;
        }
        return sum / weight;
    }

    private static float TerrainRidged(float x, float z, int octaves)
    {
        float sum = 0f;
        float amplitude = 0.55f;
        float weight = 0f;
        float px = x;
        float pz = z;
        for (int i = 0; i < octaves; i++)
        {
            float n = 1f - MathF.Abs(TerrainValueNoise(px, pz) * 2f - 1f);
            n *= n;
            sum += n * amplitude;
            weight += amplitude;
            float nx = px * 1.72f - pz * 1.12f - 7.4f;
            float nz = px * 1.12f + pz * 1.72f + 19.3f;
            px = nx;
            pz = nz;
            amplitude *= 0.48f;
        }
        return sum / weight;
    }

    private static (Vector3 Position, Color Color) TerrainPoint(float x, float z)
    {
        const float outerRadius = MountainEndRadius;
        float radius = MathF.Sqrt(x * x + z * z);

        // Domain warp twists mountain chains and valleys into organic curves
        // instead of repetitive sinusoidal waves or circular rings.
        float warpX = (TerrainFbm(x * 0.00052f + 4.2f, z * 0.00052f - 2.7f, 3) - 0.5f) * 520f;
        float warpZ = (TerrainFbm(x * 0.00052f - 11.4f, z * 0.00052f + 8.9f, 3) - 0.5f) * 520f;
        float wx = x + warpX;
        float wz = z + warpZ;

        // Perturb basin and outer range edges so the valley boundary winds naturally,
        // while keeping the central landmark & player spawn (r < 370) flat and safe.
        float edgeWarp = (TerrainFbm(x * 0.00068f + 23.1f, z * 0.00068f + 14.5f, 2) - 0.5f) * 340f;
        float safeRadius = Math.Max(0f, radius - 375f);
        float warpedStart = MountainStartRadius + edgeWarp * SmoothRange(radius, 375f, 650f);
        float rise = SmoothRange(radius, Math.Max(380f, warpedStart), Math.Max(680f, warpedStart + 360f));
        float warpedOuter = outerRadius + edgeWarp * 1.3f;
        float falloff = 1f - SmoothRange(radius, warpedOuter - 950f, warpedOuter + 350f);

        float broadHills = TerrainFbm(wx * 0.00072f, wz * 0.00072f, 4);
        float ridges = TerrainRidged(wx * 0.00095f + 5.7f, wz * 0.00095f - 4.3f, 4);
        float detailUndulation = TerrainFbm(wx * 0.0023f - 8.1f, wz * 0.0023f + 6.4f, 3);
        float ridgeWeight = SmoothRange(radius, 760f, 1750f) * 0.58f;
        float combined = MathHelper.Lerp(broadHills, ridges, ridgeWeight) * 0.84f
            + detailUndulation * 0.16f;

        // Soft organic shaping + gentle foothills outside the main ring.
        float mountainHeight = rise * falloff * (12f + MathF.Pow(MathHelper.Clamp(combined, 0f, 1f), 1.24f) * 295f);
        float outerRolling = (1f - falloff) * SmoothRange(safeRadius, 40f, 300f)
            * (TerrainFbm(wx * 0.00085f + 19f, wz * 0.00085f - 12f, 3) * 34f);
        float height = mountainHeight + outerRolling;

        float streamStrength = 0f;
        float angle = MathF.Atan2(z, x);
        float streamStart = SmoothRange(radius, 1320f, 1580f);
        float streamEnd = 1f - SmoothRange(radius, 3270f, 3620f);
        for (int stream = 0; stream < MountainStreamCount; stream++)
        {
            float distance = Math.Abs(MathHelper.WrapAngle(
                angle - GetMountainStreamAngle(stream, radius))) * Math.Max(radius, 1f);
            float channel = 1f - SmoothRange(distance, 13f, 92f);
            streamStrength = Math.Max(streamStrength, streamStart * streamEnd * channel);
        }
        height -= streamStrength * Math.Min(16f, height * 0.62f);

        // Biome & elevation palette
        float biomeNoise = TerrainFbm(x * 0.0011f - 5.2f, z * 0.0011f + 9.4f, 3);
        Color lushMeadow = Color.Lerp(Rgb(44, 106, 46), Rgb(84, 146, 58), broadHills);
        Color warmAlpine = Color.Lerp(Rgb(98, 136, 62), Rgb(134, 142, 82), biomeNoise);
        Color dryEarth = Rgb(128, 114, 82);
        Color land = Color.Lerp(lushMeadow, warmAlpine, SmoothRange(height, 22f, 102f) * 0.78f);
        land = Color.Lerp(land, dryEarth, SmoothRange(detailUndulation, 0.58f, 0.85f) * 0.34f);
        land = Color.Lerp(land, Rgb(62, 102, 54), streamStrength * (1f - streamStrength) * 0.55f);

        float rockBlend = SmoothRange(height, 88f, 168f) * 0.62f
            + SmoothRange(ridges, 0.56f, 0.85f) * SmoothRange(height, 55f, 120f) * 0.32f;
        Color mountainStone = Color.Lerp(Rgb(126, 118, 98), Rgb(152, 144, 124), detailUndulation);
        Color color = Color.Lerp(land, mountainStone, MathHelper.Clamp(rockBlend, 0f, 0.86f));

        float summitBlend = SmoothRange(height, 175f, 228f) * 0.62f;
        color = Color.Lerp(color, Rgb(206, 204, 192), summitBlend);

        if (radius > outerRadius)
        {
            float plainBlend = SmoothRange(radius, outerRadius, outerRadius + 1100f);
            Color plain = Color.Lerp(Rgb(68, 122, 62), Rgb(94, 140, 74), biomeNoise * 0.65f);
            color = Color.Lerp(color, plain, plainBlend * 0.75f);
        }

        if (radius < MountainStartRadius * 0.55f)
        {
            float valleyBlend = 1f - SmoothRange(radius, 0f, MountainStartRadius * 0.55f);
            color = Color.Lerp(color, Rgb(84, 142, 74), valleyBlend * 0.25f);
        }

        return (new Vector3(x, height, z), color);
    }

    private static readonly Lazy<float[,]> TerrainHeights = new(BuildTerrainHeights);

    private static float[,] BuildTerrainHeights()
    {
        int sideLength = TerrainGridSegments + 1;
        var heights = new float[sideLength, sideLength];
        float gridStep = TerrainHalfExtent * 2f / TerrainGridSegments;
        for (int xIndex = 0; xIndex < sideLength; xIndex++)
        {
            float x = -TerrainHalfExtent + xIndex * gridStep;
            for (int zIndex = 0; zIndex < sideLength; zIndex++)
            {
                float z = -TerrainHalfExtent + zIndex * gridStep;
                heights[xIndex, zIndex] = TerrainPoint(x, z).Position.Y;
            }
        }
        return heights;
    }

    private static float GetTerrainSurfaceHeight(float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z))
            return 0f;
        float gridStep = TerrainHalfExtent * 2f / TerrainGridSegments;
        float gridX = MathHelper.Clamp(
            (x + TerrainHalfExtent) / gridStep, 0f, TerrainGridSegments - 0.001f);
        float gridZ = MathHelper.Clamp(
            (z + TerrainHalfExtent) / gridStep, 0f, TerrainGridSegments - 0.001f);
        int xIndex = Math.Clamp((int)gridX, 0, TerrainGridSegments - 1);
        int zIndex = Math.Clamp((int)gridZ, 0, TerrainGridSegments - 1);
        float fractionX = gridX - xIndex;
        float fractionZ = gridZ - zIndex;
        float[,] heights = TerrainHeights.Value;
        float heightA = heights[xIndex, zIndex];
        float heightB = heights[xIndex + 1, zIndex];
        float heightC = heights[xIndex + 1, zIndex + 1];
        float heightD = heights[xIndex, zIndex + 1];

        return fractionZ <= fractionX
            ? heightA + fractionX * (heightB - heightA) + fractionZ * (heightC - heightB)
            : heightA + fractionZ * (heightD - heightA) + fractionX * (heightC - heightD);
    }

    private static float SmoothRange(float value, float start, float end)
    {
        float amount = MathHelper.Clamp((value - start) / (end - start), 0, 1);
        return amount * amount * (3 - 2 * amount);
    }

    private static float Smoothstep(float edge0, float edge1, float x)
    {
        float t = MathHelper.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
