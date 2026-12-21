using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AeroArena3D;

internal readonly struct AircraftVertex : IVertexType
{
    public static readonly VertexDeclaration Declaration = new(
        36,
        new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
        new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
        new VertexElement(24, VertexElementFormat.Color, VertexElementUsage.Color, 0),
        new VertexElement(28, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));

    public readonly Vector3 Position;
    public readonly Vector3 Normal;
    public readonly Color Color;
    public readonly Vector2 TextureCoordinate;
    VertexDeclaration IVertexType.VertexDeclaration => Declaration;

    public AircraftVertex(Vector3 position, Vector3 normal, Color color, Vector2 textureCoordinate)
    {
        Position = position;
        Normal = normal;
        Color = color;
        TextureCoordinate = textureCoordinate;
    }
}

internal sealed class ShipMesh : IDisposable
{
    private static readonly Color[] SourcePalette =
    {
        new Color(93, 113, 127),
        new Color(43, 55, 66),
        new Color(255, 115, 42),
        new Color(112, 220, 247)
    };

    private static readonly float[] FlameFlareCurve =
    {
        0.3f, 0.58f, 0.83f, 0.98f, 1f, 0.92f, 0.81f,
        0.67f, 0.51f, 0.34f, 0.2f, 0.085f, 0.012f
    };

    private static readonly float[] FlameOpacityCurve =
    {
        0.72f, 0.84f, 0.91f, 0.89f, 0.8f, 0.69f, 0.56f,
        0.43f, 0.3f, 0.18f, 0.09f, 0.035f, 0f
    };

    [ThreadStatic] private static Vector3[]? flameRingA;
    [ThreadStatic] private static Vector3[]? flameRingB;

    private AircraftVertex[]? vertices;
    private readonly int primitiveCount;
    private VertexBuffer? vertexBuffer;

    private ShipMesh(AircraftVertex[] vertices)
    {
        this.vertices = vertices;
        primitiveCount = vertices.Length / 3;
    }

    public void Draw(GraphicsDevice graphicsDevice)
    {
        if (primitiveCount == 0)
            return;

        if (vertexBuffer is null || vertexBuffer.IsDisposed)
        {
            if (vertices is null)
                return;

            vertexBuffer = new VertexBuffer(
                graphicsDevice, AircraftVertex.Declaration, vertices.Length, BufferUsage.WriteOnly);
            vertexBuffer.SetData(vertices);
            vertices = null;
        }

        graphicsDevice.SetVertexBuffer(vertexBuffer);
        graphicsDevice.DrawPrimitives(PrimitiveType.TriangleList, 0, primitiveCount);
        graphicsDevice.SetVertexBuffer(null);
    }

    public void Dispose()
    {
        vertexBuffer?.Dispose();
        vertexBuffer = null;
    }

    public static ShipMesh LoadGlb(
        string path,
        Color armor,
        Color darkArmor,
        Color accent,
        Color canopy)
    {
        byte[] file = File.ReadAllBytes(path);
        ReadOnlySpan<byte> header = file;
        if (header.Length < 20
            || BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x46546C67
            || BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != 2
            || BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) != file.Length)
            throw new InvalidDataException($"Invalid GLB header: {path}");

        int jsonLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header[12..]));
        if (BinaryPrimitives.ReadUInt32LittleEndian(header[16..]) != 0x4E4F534A
            || jsonLength < 2
            || jsonLength > file.Length - 20)
            throw new InvalidDataException($"Invalid GLB JSON chunk: {path}");

        using JsonDocument document = JsonDocument.Parse(file.AsMemory(20, jsonLength));
        JsonElement root = document.RootElement;
        JsonElement buffers = root.GetProperty("buffers");
        JsonElement bufferViews = root.GetProperty("bufferViews");
        JsonElement accessors = root.GetProperty("accessors");
        int binaryHeaderOffset = checked(20 + jsonLength);
        if (file.Length - binaryHeaderOffset < 8)
            throw new InvalidDataException($"GLB is missing its binary chunk: {path}");
        int binaryLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(binaryHeaderOffset, 4)));
        int binaryOffset = checked(binaryHeaderOffset + 8);
        if (BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(binaryHeaderOffset + 4, 4)) != 0x004E4942
            || binaryLength > file.Length - binaryOffset
            || buffers[0].GetProperty("byteLength").GetInt32() > binaryLength)
            throw new InvalidDataException($"Invalid GLB binary chunk: {path}");
        byte[] binary = file.AsSpan(binaryOffset, binaryLength).ToArray();

        float[] ReadFloats(int accessorIndex, int requiredComponents)
        {
            JsonElement accessor = accessors[accessorIndex];
            string type = accessor.GetProperty("type").GetString()
                ?? throw new InvalidDataException("GLB accessor is missing its type.");
            int componentCount = type switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                _ => throw new InvalidDataException($"Unsupported GLB accessor type: {type}")
            };
            if (componentCount != requiredComponents
                || accessor.GetProperty("componentType").GetInt32() != 5126)
                throw new InvalidDataException("GLB aircraft attributes must use float vectors.");

            int count = accessor.GetProperty("count").GetInt32();
            int viewIndex = accessor.GetProperty("bufferView").GetInt32();
            JsonElement view = bufferViews[viewIndex];
            int viewOffset = view.TryGetProperty("byteOffset", out JsonElement offsetValue)
                ? offsetValue.GetInt32()
                : 0;
            int accessorOffset = accessor.TryGetProperty("byteOffset", out offsetValue)
                ? offsetValue.GetInt32()
                : 0;
            int stride = view.TryGetProperty("byteStride", out JsonElement strideValue)
                ? strideValue.GetInt32()
                : componentCount * sizeof(float);
            if (stride < componentCount * sizeof(float))
                throw new InvalidDataException("GLB vertex attribute stride is too small.");
            int start = checked(viewOffset + accessorOffset);
            int lastByte = checked(start + Math.Max(0, count - 1) * stride + componentCount * sizeof(float));
            if (start < 0 || lastByte > binary.Length)
                throw new InvalidDataException("GLB vertex attribute exceeds its binary buffer.");

            var values = new float[count * componentCount];
            for (int item = 0; item < count; item++)
            for (int component = 0; component < componentCount; component++)
            {
                int byteOffset = start + item * stride + component * sizeof(float);
                values[item * componentCount + component] =
                    BitConverter.Int32BitsToSingle(
                        BinaryPrimitives.ReadInt32LittleEndian(binary.AsSpan(byteOffset, sizeof(float))));
            }
            return values;
        }

        uint[] ReadIndices(int accessorIndex)
        {
            JsonElement accessor = accessors[accessorIndex];
            if (accessor.GetProperty("type").GetString() != "SCALAR")
                throw new InvalidDataException("GLB mesh indices must be scalar.");

            int componentType = accessor.GetProperty("componentType").GetInt32();
            int elementSize = componentType switch
            {
                5121 => 1,
                5123 => 2,
                5125 => 4,
                _ => throw new InvalidDataException($"Unsupported GLB index type: {componentType}")
            };
            int count = accessor.GetProperty("count").GetInt32();
            int viewIndex = accessor.GetProperty("bufferView").GetInt32();
            JsonElement view = bufferViews[viewIndex];
            int viewOffset = view.TryGetProperty("byteOffset", out JsonElement offsetValue)
                ? offsetValue.GetInt32()
                : 0;
            int accessorOffset = accessor.TryGetProperty("byteOffset", out offsetValue)
                ? offsetValue.GetInt32()
                : 0;
            int start = checked(viewOffset + accessorOffset);
            int byteLength = checked(count * elementSize);
            if (start < 0 || byteLength > binary.Length - start)
                throw new InvalidDataException("GLB indices exceed their binary buffer.");

            var indices = new uint[count];
            for (int index = 0; index < count; index++)
            {
                int byteOffset = start + index * elementSize;
                indices[index] = componentType switch
                {
                    5121 => binary[byteOffset],
                    5123 => BinaryPrimitives.ReadUInt16LittleEndian(binary.AsSpan(byteOffset, 2)),
                    _ => BinaryPrimitives.ReadUInt32LittleEndian(binary.AsSpan(byteOffset, 4))
                };
            }
            return indices;
        }

        var vertices = new List<AircraftVertex>();
        foreach (JsonElement mesh in root.GetProperty("meshes").EnumerateArray())
        foreach (JsonElement primitive in mesh.GetProperty("primitives").EnumerateArray())
        {
            if (primitive.TryGetProperty("mode", out JsonElement mode) && mode.GetInt32() != 4)
                throw new InvalidDataException("GLB aircraft mesh must use triangle primitives.");

            JsonElement attributes = primitive.GetProperty("attributes");
            float[] positions = ReadFloats(attributes.GetProperty("POSITION").GetInt32(), 3);
            int vertexCount = positions.Length / 3;
            float[] normals = attributes.TryGetProperty("NORMAL", out JsonElement normalAccessor)
                ? ReadFloats(normalAccessor.GetInt32(), 3)
                : Array.Empty<float>();
            float[] colors = attributes.TryGetProperty("COLOR_0", out JsonElement colorAccessor)
                ? ReadFloats(colorAccessor.GetInt32(), 4)
                : Array.Empty<float>();
            float[] textureCoordinates = attributes.TryGetProperty("TEXCOORD_0", out JsonElement uvAccessor)
                ? ReadFloats(uvAccessor.GetInt32(), 2)
                : Array.Empty<float>();
            if (normals.Length != 0 && normals.Length != vertexCount * 3
                || colors.Length != 0 && colors.Length != vertexCount * 4
                || textureCoordinates.Length != 0 && textureCoordinates.Length != vertexCount * 2)
                throw new InvalidDataException("GLB aircraft vertex attributes have inconsistent lengths.");

            uint[] indices = primitive.TryGetProperty("indices", out JsonElement indexAccessor)
                ? ReadIndices(indexAccessor.GetInt32())
                : Enumerable.Range(0, vertexCount).Select(index => (uint)index).ToArray();
            if (indices.Length % 3 != 0)
                throw new InvalidDataException("GLB aircraft index count is not a triangle list.");

            foreach (uint index in indices)
            {
                if (index >= vertexCount)
                    throw new InvalidDataException("GLB aircraft index references a missing vertex.");

                int vertexIndex = checked((int)index);
                Vector3 position = new(
                    positions[vertexIndex * 3],
                    positions[vertexIndex * 3 + 1],
                    positions[vertexIndex * 3 + 2]);
                Vector3 normal = normals.Length == 0
                    ? Vector3.Up
                    : new Vector3(normals[vertexIndex * 3],
                        normals[vertexIndex * 3 + 1], normals[vertexIndex * 3 + 2]);
                if (normal.LengthSquared() < 0.0001f)
                    normal = Vector3.Up;
                else
                    normal.Normalize();

                Color sourceColor = colors.Length == 0
                    ? Color.White
                    : new Color(
                        MathHelper.Clamp(colors[vertexIndex * 4], 0, 1),
                        MathHelper.Clamp(colors[vertexIndex * 4 + 1], 0, 1),
                        MathHelper.Clamp(colors[vertexIndex * 4 + 2], 0, 1),
                        MathHelper.Clamp(colors[vertexIndex * 4 + 3], 0, 1));
                Color vertexColor = RecolorAircraft(sourceColor, armor, darkArmor, accent, canopy);
                Vector2 textureCoordinate = textureCoordinates.Length == 0
                    ? Vector2.Zero
                    : new Vector2(textureCoordinates[vertexIndex * 2],
                        textureCoordinates[vertexIndex * 2 + 1]);
                vertices.Add(new AircraftVertex(position, normal, vertexColor, textureCoordinate));
            }
        }

        if (vertices.Count == 0)
            throw new InvalidDataException($"GLB contains no drawable aircraft triangles: {path}");
        return new ShipMesh(vertices.ToArray());
    }

    private static Color RecolorAircraft(
        Color source,
        Color armor,
        Color darkArmor,
        Color accent,
        Color canopy)
    {
        static int DistanceSquared(Color first, Color second)
        {
            int red = first.R - second.R;
            int green = first.G - second.G;
            int blue = first.B - second.B;
            return red * red + green * green + blue * blue;
        }

        int closest = 0;
        int closestDistance = DistanceSquared(source, SourcePalette[0]);
        for (int paletteIndex = 1; paletteIndex < SourcePalette.Length; paletteIndex++)
        {
            int distance = DistanceSquared(source, SourcePalette[paletteIndex]);
            if (distance < closestDistance)
            {
                closest = paletteIndex;
                closestDistance = distance;
            }
        }
        return closest switch
        {
            0 => armor,
            1 => darkArmor,
            2 => accent,
            _ => canopy
        };
    }

    public static void ConfigureTexturedLighting(BasicEffect effect, Texture2D texture)
    {
        effect.VertexColorEnabled = true;
        effect.LightingEnabled = true;
        effect.AmbientLightColor = new Vector3(0.47f, 0.50f, 0.54f);
        effect.DirectionalLight0.Enabled = true;
        effect.DirectionalLight0.Direction =
            Vector3.Normalize(new Vector3(-0.45f, -1f, -0.3f));
        effect.DirectionalLight0.DiffuseColor = new Vector3(0.64f, 0.65f, 0.68f);
        effect.DirectionalLight0.SpecularColor = new Vector3(0.22f, 0.24f, 0.28f);
        effect.SpecularPower = 28f;
        effect.DirectionalLight1.Enabled = false;
        effect.DirectionalLight2.Enabled = false;
        effect.TextureEnabled = true;
        effect.Texture = texture;
    }

    public const int AircraftTextureSize = 1024;

    public static Texture2D CreateAircraftTexture(GraphicsDevice graphicsDevice)
    {
        const int size = AircraftTextureSize;
        var texture = new Texture2D(graphicsDevice, size, size, true, SurfaceFormat.Color);
        var pixels = new Color[size * size];

        static uint Hash(uint x, uint y)
        {
            uint value = x * 374761393u + y * 668265263u + 1442695041u;
            value = (value ^ (value >> 13)) * 1274126177u;
            return value ^ (value >> 16);
        }

        // Staggered plating: every row has its own height and horizontal offset,
        // so the seams never line up into the square grid that read as "scales".
        // Panel sizes vary too, which breaks the repetition at distance.
        var panels = new List<(int X, int Y, int Width, int Height, uint Seed)>();
        int rowY = 0;
        int rowIndex = 0;
        while (rowY < size)
        {
            uint rowHash = Hash((uint)rowIndex, 733u);
            int rowHeight = 40 + (int)(rowHash % 46);
            int rowEnd = Math.Min(size, rowY + rowHeight);
            int offset = (int)((rowHash >> 9) % 157u);
            int panelX = -offset;
            int columnIndex = 0;
            while (panelX < size)
            {
                uint hash = Hash((uint)(rowIndex * 131 + columnIndex), 977u);
                int panelWidth = 56 + (int)(hash % 4) * 26;
                int panelEnd = Math.Min(size, panelX + panelWidth);

                int panelShade = (int)((hash >> 13) % 11) - 5;
                if (hash % 29 == 0)
                    panelShade -= 7;
                else if (hash % 37 == 0)
                    panelShade += 6;

                for (int py = rowY; py < rowEnd; py++)
                {
                    int localY = py - rowY;
                    int edgeY = Math.Min(localY, rowHeight - 1 - localY);
                    int rowStart = py * size;
                    for (int px = Math.Max(0, panelX); px < panelEnd; px++)
                    {
                        int localX = px - panelX;
                        int edgeX = Math.Min(localX, panelWidth - 1 - localX);
                        int seam = Math.Min(edgeX, edgeY);
                        uint noise = Hash((uint)px, (uint)py);
                        int shade = 223 + panelShade + (int)(noise % 9) - 4;
                        byte alpha = 208;

                        if (seam == 0)
                        {
                            shade = 202 + (int)(noise % 5);
                            alpha = 168;
                        }
                        else if (seam == 1)
                        {
                            shade += 5;
                        }

                        uint blotch = Hash((uint)(px >> 5), (uint)(py >> 5));
                        if (blotch % 19 == 0)
                            shade -= 4;
                        else if (blotch % 23 == 0)
                            shade += 3;

                        byte value = (byte)Math.Clamp(shade, 0, 255);
                        pixels[rowStart + px] = new Color(value, value, value, alpha);
                    }
                }

                if (panelEnd - panelX > 20 && rowEnd - rowY > 20)
                    panels.Add((panelX, rowY, panelWidth, rowHeight, hash));
                panelX += panelWidth;
                columnIndex++;
            }

            rowY = rowEnd;
            rowIndex++;
        }

        // Rivets sit just inside the seams; drawing them in a second pass keeps
        // the per-pixel loop cheap.
        foreach ((int panelX, int panelY0, int panelWidth, int panelHeight, uint seed) in panels)
        {
            const int inset = 6;
            int step = 22 + (int)(seed % 8);
            int startX = panelX + inset + (int)((seed >> 5) % (uint)step);
            int endX = panelX + panelWidth - inset;
            int startY = panelY0 + inset + (int)((seed >> 9) % (uint)step);
            int endY = panelY0 + panelHeight - inset;
            for (int px = startX; px < endX; px += step)
                SetRivet(pixels, size, px, panelY0 + inset);
            for (int py = startY; py < endY; py += step)
                SetRivet(pixels, size, panelX + inset, py);
        }

        static void SetRivet(Color[] target, int width, int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= width)
                return;
            int index = y * width + x;
            Color current = target[index];
            target[index] = new Color(
                (byte)(current.R * 82 / 100),
                (byte)(current.G * 82 / 100),
                (byte)(current.B * 82 / 100), current.A);
            if (x + 1 < width)
            {
                Color next = target[index + 1];
                target[index + 1] = new Color(
                    (byte)Math.Min(255, next.R + 18),
                    (byte)Math.Min(255, next.G + 18),
                    (byte)Math.Min(255, next.B + 18), next.A);
            }
        }

        Color[] mipPixels = pixels;
        int mipSize = size;
        int mipLevel = 1;
        texture.SetData(mipPixels);
        while (mipSize > 1)
        {
            int nextSize = Math.Max(1, mipSize / 2);
            var nextMip = new Color[nextSize * nextSize];
            for (int y = 0; y < nextSize; y++)
            for (int x = 0; x < nextSize; x++)
            {
                int sourceX = x * 2;
                int sourceY = y * 2;
                Color a = mipPixels[sourceY * mipSize + sourceX];
                Color b = mipPixels[sourceY * mipSize + Math.Min(sourceX + 1, mipSize - 1)];
                Color c = mipPixels[Math.Min(sourceY + 1, mipSize - 1) * mipSize + sourceX];
                Color d = mipPixels[Math.Min(sourceY + 1, mipSize - 1) * mipSize
                    + Math.Min(sourceX + 1, mipSize - 1)];
                nextMip[y * nextSize + x] = new Color(
                    (a.R + b.R + c.R + d.R) / 4,
                    (a.G + b.G + c.G + d.G) / 4,
                    (a.B + b.B + c.B + d.B) / 4,
                    (a.A + b.A + c.A + d.A) / 4);
            }

            texture.SetData(mipLevel, null, nextMip, 0, nextMip.Length);
            mipPixels = nextMip;
            mipSize = nextSize;
            mipLevel++;
        }

        return texture;
    }

    private static float SampleCurve(float[] curve, float t)
    {
        float scaled = MathHelper.Clamp(t, 0f, 1f) * (curve.Length - 1);
        int index = (int)scaled;
        if (index >= curve.Length - 1)
            return curve[^1];
        return MathHelper.Lerp(curve[index], curve[index + 1], scaled - index);
    }

    public static void AddFlameShell(
        List<VertexPositionColor> vertices,
        Vector3 origin,
        Vector3 direction,
        Vector3 right,
        Vector3 up,
        float length,
        float radius,
        Color color,
        float phase,
        int radialSegments = 12,
        int lengthSegments = 6)
    {
        if (flameRingA is null || flameRingA.Length < radialSegments)
        {
            flameRingA = new Vector3[radialSegments];
            flameRingB = new Vector3[radialSegments];
        }

        Vector3[] prevRing = flameRingA;
        Vector3[] currRing = flameRingB!;
        Color prevColor = default;

        for (int slice = 0; slice <= lengthSegments; slice++)
        {
            float along = slice / (float)lengthSegments;
            float envelope = SampleCurve(FlameFlareCurve, along) * radius;
            int alpha = (int)(SampleCurve(FlameOpacityCurve, along) * color.A);
            float premultiply = alpha / 255f;
            Color currColor = new(
                (int)(color.R * premultiply),
                (int)(color.G * premultiply),
                (int)(color.B * premultiply),
                alpha);
            Vector3 center = origin + direction * (length * along);
            float shockDiamond = 1f + 0.075f * MathF.Cos(along * MathHelper.TwoPi * 5f + phase * 2f);
            float angleStep = MathHelper.TwoPi / radialSegments;
            for (int segment = 0; segment < radialSegments; segment++)
            {
                float angle = angleStep * segment;
                float turbulence = shockDiamond
                    + 0.035f * MathF.Sin(angle * 3f + phase * 7f + along * 11f);
                float ringRadius = envelope * turbulence;
                currRing[segment] = center
                    + right * (MathF.Cos(angle) * ringRadius)
                    + up * (MathF.Sin(angle) * ringRadius);
            }

            if (slice > 0)
            {
                for (int segment = 0; segment < radialSegments; segment++)
                {
                    int next = (segment + 1) % radialSegments;
                    AddVertexColorQuad(vertices,
                        prevRing[segment], prevRing[next],
                        currRing[next], currRing[segment],
                        prevColor, prevColor, currColor, currColor);
                }
            }

            (prevRing, currRing) = (currRing, prevRing);
            prevColor = currColor;
        }
    }

    private static void AddVertexColorQuad(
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

    public static ShipMesh Create(Color armor, Color darkArmor, Color accent, Color canopy)
    {
        var mesh = new List<AircraftVertex>();

        AddFacetedFuselage(mesh, armor, darkArmor, accent);

        AddSweptWing(mesh, -1, armor, darkArmor, accent);
        AddSweptWing(mesh, 1, armor, darkArmor, accent);
        AddWingSurfaceDetails(mesh, -1, darkArmor, accent);
        AddWingSurfaceDetails(mesh, 1, darkArmor, accent);

        AddEngineNacelle(mesh, -1.2f, 0.08f, armor, darkArmor, accent);
        AddEngineNacelle(mesh, 1.2f, 0.08f, armor, darkArmor, accent);
        AddPrism(mesh, new[]
        {
            new Vector2(0, -2.25f), new Vector2(-0.55f, -1.2f), new Vector2(-0.43f, 0.05f),
            new Vector2(0, 0.48f), new Vector2(0.43f, 0.05f), new Vector2(0.55f, -1.2f)
        }, 0.95f, 1.34f, canopy, Darken(canopy));
        AddPrism(mesh, new[]
        {
            new Vector2(0, -2.12f), new Vector2(-0.34f, -1.18f), new Vector2(-0.29f, -0.08f),
            new Vector2(0, 0.29f), new Vector2(0.29f, -0.08f), new Vector2(0.34f, -1.18f)
        }, 1.345f, 1.39f, Color.Lerp(canopy, darkArmor, 0.48f), darkArmor);
        AddBox(mesh, new Vector3(0, 1.43f, -0.58f), new Vector3(0.07f, 0.06f, 0.12f),
            new Color(205, 231, 236), darkArmor);
        AddBox(mesh, new Vector3(-0.24f, 1.42f, -1.47f), new Vector3(0.055f, 0.05f, 0.48f),
            new Color(162, 204, 216), darkArmor);
        AddBox(mesh, new Vector3(0.24f, 1.42f, -1.47f), new Vector3(0.055f, 0.05f, 0.48f),
            new Color(162, 204, 216), darkArmor);
        AddBox(mesh, new Vector3(0, 1.02f, -1.63f), new Vector3(0.08f, 0.08f, 0.82f),
            new Color(213, 237, 244), darkArmor);

        AddPrism(mesh, new[]
        {
            new Vector2(-1.55f, 0.14f), new Vector2(-4.22f, 1.24f),
            new Vector2(-4.24f, 1.43f), new Vector2(-1.55f, 0.42f)
        }, 0.47f, 0.52f, accent, darkArmor);
        AddPrism(mesh, new[]
        {
            new Vector2(1.55f, 0.14f), new Vector2(4.22f, 1.24f),
            new Vector2(4.24f, 1.43f), new Vector2(1.55f, 0.42f)
        }, 0.47f, 0.52f, accent, darkArmor);
        AddPrism(mesh, new[]
        {
            new Vector2(-3.2f, 1.62f), new Vector2(-4.34f, 1.77f),
            new Vector2(-4.28f, 1.94f), new Vector2(-3.2f, 1.88f)
        }, 0.47f, 0.50f, Color.Lerp(armor, Color.White, 0.5f), darkArmor);
        AddPrism(mesh, new[]
        {
            new Vector2(3.2f, 1.62f), new Vector2(4.34f, 1.77f),
            new Vector2(4.28f, 1.94f), new Vector2(3.2f, 1.88f)
        }, 0.47f, 0.50f, Color.Lerp(armor, Color.White, 0.5f), darkArmor);

        AddBox(mesh, new Vector3(-0.78f, 0.94f, 0.35f), new Vector3(0.28f, 0.22f, 1.1f), armor, darkArmor);
        AddBox(mesh, new Vector3(0.78f, 0.94f, 0.35f), new Vector3(0.28f, 0.22f, 1.1f), armor, darkArmor);
        AddBox(mesh, new Vector3(-0.48f, 0.72f, 1.4f), new Vector3(0.16f, 0.12f, 0.8f), accent, darkArmor);
        AddBox(mesh, new Vector3(0.48f, 0.72f, 1.4f), new Vector3(0.16f, 0.12f, 0.8f), accent, darkArmor);
        AddMissile(mesh, -3.4f, -0.38f, 1.35f, 1.65f, 0.19f, armor, accent);
        AddMissile(mesh, 3.4f, -0.38f, 1.35f, 1.65f, 0.19f, armor, accent);

        AddBox(mesh, new Vector3(-2.8f, 0.2f, 0.65f), new Vector3(1.5f, 0.12f, 0.24f), accent, darkArmor);
        AddBox(mesh, new Vector3(2.8f, 0.2f, 0.65f), new Vector3(1.5f, 0.12f, 0.24f), accent, darkArmor);
        AddBox(mesh, new Vector3(-2.65f, 0.22f, 1.55f), new Vector3(0.72f, 0.16f, 0.42f), darkArmor, darkArmor);
        AddBox(mesh, new Vector3(2.65f, 0.22f, 1.55f), new Vector3(0.72f, 0.16f, 0.42f), darkArmor, darkArmor);
        AddBox(mesh, new Vector3(-3.55f, 0.48f, 1.05f), new Vector3(1.45f, 0.12f, 0.48f), armor, darkArmor);
        AddBox(mesh, new Vector3(3.55f, 0.48f, 1.05f), new Vector3(1.45f, 0.12f, 0.48f), armor, darkArmor);
        AddBox(mesh, new Vector3(-1.72f, -0.02f, -1.15f), new Vector3(0.52f, 0.24f, 2.45f), darkArmor, darkArmor);
        AddBox(mesh, new Vector3(1.72f, -0.02f, -1.15f), new Vector3(0.52f, 0.24f, 2.45f), darkArmor, darkArmor);
        AddBox(mesh, new Vector3(-0.74f, 0.29f, -3.05f), new Vector3(0.18f, 0.18f, 1.65f), darkArmor, darkArmor);
        AddBox(mesh, new Vector3(0.74f, 0.29f, -3.05f), new Vector3(0.18f, 0.18f, 1.65f), darkArmor, darkArmor);
        AddBox(mesh, new Vector3(-0.74f, 0.29f, -3.9f), new Vector3(0.24f, 0.21f, 0.16f), accent, darkArmor);
        AddBox(mesh, new Vector3(0.74f, 0.29f, -3.9f), new Vector3(0.24f, 0.21f, 0.16f), accent, darkArmor);
        AddBox(mesh, new Vector3(-1.78f, 0.33f, -0.35f), new Vector3(0.48f, 0.12f, 0.3f), accent, darkArmor);
        AddBox(mesh, new Vector3(1.78f, 0.33f, -0.35f), new Vector3(0.48f, 0.12f, 0.3f), accent, darkArmor);
        AddFin(mesh, -2.35f, 0.26f, armor, darkArmor);
        AddFin(mesh, 2.35f, 0.26f, armor, darkArmor);
        AddBox(mesh, new Vector3(0, 0.45f, -2.55f), new Vector3(0.15f, 0.12f, 1.15f), accent, darkArmor);
        AddBox(mesh, new Vector3(0, 0.1f, 3.18f), new Vector3(1.9f, 0.16f, 0.16f), accent, darkArmor);
        AddEngineNozzle(mesh, -1.2f, 0.12f, 2.75f, 0.53f, 1.2f, darkArmor, accent, canopy);
        AddEngineNozzle(mesh, 1.2f, 0.12f, 2.75f, 0.53f, 1.2f, darkArmor, accent, canopy);

        AddBox(mesh, new Vector3(-0.82f, 0.02f, -3.1f), new Vector3(0.16f, 0.16f, 1.5f), accent, darkArmor);
        AddBox(mesh, new Vector3(0.82f, 0.02f, -3.1f), new Vector3(0.16f, 0.16f, 1.5f), accent, darkArmor);

        AddBox(mesh, new Vector3(-0.46f, 0.48f, -2.55f), new Vector3(0.12f, 0.1f, 1.5f), canopy, darkArmor);
        AddBox(mesh, new Vector3(0.46f, 0.48f, -2.55f), new Vector3(0.12f, 0.1f, 1.5f), canopy, darkArmor);
        AddBox(mesh, new Vector3(-0.35f, 0.78f, -1.72f), new Vector3(0.12f, 0.1f, 0.56f), accent, darkArmor);
        AddBox(mesh, new Vector3(0.35f, 0.78f, -1.72f), new Vector3(0.12f, 0.1f, 0.56f), accent, darkArmor);
        AddBox(mesh, new Vector3(-4.35f, 0.55f, 1.68f), new Vector3(0.12f, 0.12f, 0.24f),
            new Color(238, 72, 64), darkArmor);
        AddBox(mesh, new Vector3(4.35f, 0.55f, 1.68f), new Vector3(0.12f, 0.12f, 0.24f),
            new Color(85, 235, 176), darkArmor);
        AddBox(mesh, new Vector3(-0.53f, 0.12f, -3.6f), new Vector3(0.11f, 0.12f, 1.05f),
            darkArmor, darkArmor);
        AddBox(mesh, new Vector3(0.53f, 0.12f, -3.6f), new Vector3(0.11f, 0.12f, 1.05f),
            darkArmor, darkArmor);

        return new ShipMesh(mesh.ToArray());
    }

    private static void AddSweptWing(
        List<AircraftVertex> mesh, int side, Color armor, Color darkArmor, Color accent)
    {
        (float Span, float LeadingZ, float Chord, float Thickness)[] stations =
        {
            (0f, -1.35f, 3.65f, 0.25f),
            (0.32f, -0.75f, 3.3f, 0.22f),
            (0.68f, 0.08f, 2.45f, 0.17f),
            (1f, 0.88f, 1.36f, 0.1f)
        };
        (float Chord, float Camber)[] profile =
        {
            (0.025f, 0f), (0.14f, 0.72f), (0.38f, 1f), (0.68f, 0.68f),
            (0.96f, 0f), (0.96f, 0f), (0.68f, -0.48f), (0.38f, -0.66f),
            (0.14f, -0.42f), (0.025f, 0f)
        };
        Vector3[,] sections = new Vector3[stations.Length, profile.Length];

        for (int station = 0; station < stations.Length; station++)
        {
            var wing = stations[station];
            float spanX = side * (0.52f + wing.Span * 4.38f);
            for (int point = 0; point < profile.Length; point++)
            {
                var airfoil = profile[point];
                float thickness = wing.Thickness
                    * MathF.Pow(MathF.Max(0, MathF.Sin(MathHelper.Pi * airfoil.Chord)), 0.72f);
                sections[station, point] = new Vector3(
                    spanX,
                    0.24f + airfoil.Camber * thickness,
                    wing.LeadingZ + wing.Chord * airfoil.Chord);
            }
        }

        for (int station = 0; station < stations.Length - 1; station++)
        for (int point = 0; point < profile.Length - 1; point++)
        {
            Color surface = point < 4
                ? (point == 0 ? Darken(armor) : armor)
                : Color.Lerp(armor, darkArmor, 0.46f);
            if (point is 2 or 3)
                surface = Color.Lerp(surface, accent, 0.18f);
            AddWingQuad(mesh,
                sections[station, point],
                sections[station + 1, point],
                sections[station + 1, point + 1],
                sections[station, point + 1],
                surface,
                point < 4 ? Vector3.Up : -Vector3.Up);
        }

        AddTri(mesh,
            sections[0, 0], sections[0, 4], sections[0, 5], Darken(armor));
        AddTri(mesh,
            sections[0, 0], sections[0, 5], sections[0, 9], darkArmor);

        Vector3 tip = new(side * 4.92f, 0.28f, 1.58f);
        for (int point = 0; point < profile.Length - 1; point++)
            AddTri(mesh, sections[stations.Length - 1, point], tip,
                sections[stations.Length - 1, point + 1],
                point < 4 ? armor : darkArmor);
    }

    private static void AddMissile(
        List<AircraftVertex> mesh,
        float x,
        float y,
        float tailZ,
        float length,
        float radius,
        Color body,
        Color accent)
    {
        const int sides = 10;
        (float Position, float Radius)[] profile =
        {
            (0f, 0.7f), (0.12f, 1f), (0.72f, 0.92f), (0.88f, 0.7f)
        };
        Vector3[][] rings = profile.Select(section =>
            Enumerable.Range(0, sides).Select(index =>
            {
                float angle = MathHelper.TwoPi * index / sides;
                float z = tailZ - section.Position * length;
                return new Vector3(
                    x + MathF.Cos(angle) * radius * section.Radius,
                    y + MathF.Sin(angle) * radius * section.Radius,
                    z);
            }).ToArray()).ToArray();

        for (int section = 0; section < rings.Length - 1; section++)
        for (int index = 0; index < sides; index++)
        {
            int next = (index + 1) % sides;
            Color band = section == 1 && index % 3 == 0 ? accent : body;
            AddQuad(mesh,
                rings[section][index], rings[section][next],
                rings[section + 1][next], rings[section + 1][index], band);
        }

        Vector3 nose = new(x, y, tailZ - length);
        for (int index = 0; index < sides; index++)
            AddTri(mesh, nose, rings[^1][index], rings[^1][(index + 1) % sides], accent);
    }

    private static void AddEngineNacelle(
        List<AircraftVertex> mesh,
        float x,
        float y,
        Color armor,
        Color darkArmor,
        Color accent)
    {
        const int sides = 12;
        (float Z, float Width, float Height)[] stations =
        {
            (0.32f, 0.27f, 0.28f),
            (0.52f, 0.4f, 0.38f),
            (1.05f, 0.47f, 0.43f),
            (2.65f, 0.43f, 0.4f),
            (3.15f, 0.36f, 0.34f)
        };
        Vector3[][] rings = stations.Select(station =>
            Enumerable.Range(0, sides).Select(index =>
            {
                float angle = MathHelper.TwoPi * index / sides;
                return new Vector3(
                    x + MathF.Cos(angle) * station.Width,
                    y + MathF.Sin(angle) * station.Height,
                    station.Z);
            }).ToArray()).ToArray();

        for (int station = 0; station < rings.Length - 1; station++)
        for (int index = 0; index < sides; index++)
        {
            int next = (index + 1) % sides;
            Color panel = index % 4 == 0 ? Darken(armor) : armor;
            if (station == rings.Length - 2)
                panel = Color.Lerp(panel, accent, 0.22f);
            AddQuad(mesh,
                rings[station][index], rings[station][next],
                rings[station + 1][next], rings[station + 1][index], panel);
        }

        Vector3 intake = new(x, y, stations[0].Z - 0.015f);
        for (int index = 0; index < sides; index++)
            AddTri(mesh, intake, rings[0][index], rings[0][(index + 1) % sides], darkArmor);

        Vector3 exhaust = new(x, y, stations[^1].Z + 0.015f);
        for (int index = 0; index < sides; index++)
            AddTri(mesh, exhaust, rings[^1][index], rings[^1][(index + 1) % sides], accent);
    }

    private static void AddWingSurfaceDetails(
        List<AircraftVertex> mesh, int side, Color darkArmor, Color accent)
    {
        Vector3 hingeStart = new(side * 1.75f, 0.39f, 1.95f);
        Vector3 hingeEnd = new(side * 4.72f, 0.32f, 1.83f);
        AddSurfaceStripe(mesh, hingeStart, hingeEnd, 0.025f, Darken(darkArmor));

        foreach (float position in new[] { 0.52f, 0.73f, 0.88f })
        {
            float x = side * (0.52f + position * 4.38f);
            float leadingZ = MathHelper.Lerp(-0.75f, 0.88f, position);
            float chord = MathHelper.Lerp(3.3f, 1.36f, position);
            float y = MathHelper.Lerp(0.39f, 0.32f, position);
            Vector3 leading = new(x, y, leadingZ + chord * 0.24f);
            Vector3 trailing = new(x, y - 0.018f, leadingZ + chord * 0.84f);
            AddSurfaceStripe(mesh, leading, trailing, 0.018f, Color.Lerp(accent, darkArmor, 0.48f));
        }
    }

    private static void AddSurfaceStripe(
        List<AircraftVertex> mesh, Vector3 start, Vector3 end, float halfWidth, Color color)
    {
        Vector2 direction = Vector2.Normalize(new Vector2(end.X - start.X, end.Z - start.Z));
        Vector2 side = new(-direction.Y, direction.X);
        Vector3 offset = new(side.X * halfWidth, 0, side.Y * halfWidth);
        AddQuad(mesh, start - offset, start + offset, end + offset, end - offset, color);
    }

    private static void AddWingQuad(
        List<AircraftVertex> mesh,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Color color,
        Vector3 preferredNormal)
    {
        AddWingTriangle(mesh, a, b, c, color, preferredNormal);
        AddWingTriangle(mesh, a, c, d, color, preferredNormal);
    }

    private static void AddWingTriangle(
        List<AircraftVertex> mesh,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Color color,
        Vector3 preferredNormal)
    {
        Vector3 normal = preferredNormal;
        Color shadedColor = ShadeAircraftColor(color, normal);
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0)
            (b, c) = (c, b);

        mesh.Add(new AircraftVertex(a, normal, shadedColor, TextureCoordinate(a)));
        mesh.Add(new AircraftVertex(b, normal, shadedColor, TextureCoordinate(b)));
        mesh.Add(new AircraftVertex(c, normal, shadedColor, TextureCoordinate(c)));
    }

    private static void AddFacetedFuselage(
        List<AircraftVertex> mesh,
        Color armor,
        Color darkArmor,
        Color accent)
    {
        const int sides = 10;
        (float Z, float CenterY, float Width, float Height)[] sections =
        {
            (-4.65f, 0.48f, 0.16f, 0.16f),
            (-4.05f, 0.48f, 0.29f, 0.24f),
            (-3.35f, 0.48f, 0.48f, 0.36f),
            (-2.45f, 0.48f, 0.72f, 0.51f),
            (-1.65f, 0.48f, 0.88f, 0.62f),
            (0.25f, 0.45f, 1.08f, 0.72f),
            (1.85f, 0.38f, 0.88f, 0.60f),
            (2.55f, 0.33f, 0.72f, 0.51f),
            (3.15f, 0.28f, 0.58f, 0.42f),
            (3.85f, 0.22f, 0.42f, 0.34f)
        };
        Vector2[] profile =
        {
            new(-0.5f, 0.5f), new(0.5f, 0.5f),
            new(0.88f, 0.24f), new(1f, -0.12f),
            new(0.86f, -0.38f), new(0.45f, -0.5f),
            new(-0.45f, -0.5f), new(-0.86f, -0.38f),
            new(-1f, -0.12f), new(-0.88f, 0.24f)
        };
        Vector3[][] rings = sections.Select(section =>
            profile.Select(point => new Vector3(
                point.X * section.Width,
                section.CenterY + point.Y * section.Height,
                section.Z)).ToArray()).ToArray();

        for (int section = 0; section < rings.Length - 1; section++)
        for (int side = 0; side < sides; side++)
        {
            int next = (side + 1) % sides;
            Color facetColor = side switch
            {
                0 or 1 => armor,
                2 or 9 => Darken(armor),
                3 or 8 => darkArmor,
                _ => Darken(armor)
            };
            if (section == 2 && side is 0 or 1)
                facetColor = accent;

            AddQuad(mesh,
                rings[section][side],
                rings[section][next],
                rings[section + 1][next],
                rings[section + 1][side],
                facetColor);
        }

        Vector3 nose = new(0, 0.48f, -5.2f);
        for (int side = 0; side < sides; side++)
            AddTri(mesh, nose, rings[0][side], rings[0][(side + 1) % sides],
                side is 0 or 1 ? armor : Darken(armor));

        AddTriFan(mesh, new Vector3(0, 0.22f, 3.85f), rings[^1], darkArmor);
    }

    private static void AddEngineNozzle(
        List<AircraftVertex> mesh,
        float x,
        float y,
        float startZ,
        float radius,
        float length,
        Color armor,
        Color accent,
        Color glow)
    {
        const int segments = 10;
        Vector3[] frontRing = new Vector3[segments];
        Vector3[] rearRing = new Vector3[segments];

        for (int i = 0; i < segments; i++)
        {
            float angle = MathHelper.TwoPi * i / segments;
            float xOffset = MathF.Cos(angle);
            float yOffset = MathF.Sin(angle);
            frontRing[i] = new Vector3(x + xOffset * radius * 0.82f, y + yOffset * radius * 0.82f, startZ);
            rearRing[i] = new Vector3(x + xOffset * radius, y + yOffset * radius, startZ + length);
        }

        Vector3 frontCenter = new(x, y, startZ);
        Vector3 rearCenter = new(x, y, startZ + length);
        for (int i = 0; i < segments; i++)
        {
            int next = (i + 1) % segments;
            AddQuad(mesh, frontRing[i], frontRing[next], rearRing[next], rearRing[i],
                i % 2 == 0 ? armor : Darken(armor));
            AddQuad(mesh, rearRing[i], rearRing[next],
                rearCenter + (rearRing[next] - rearCenter) * 0.58f,
                rearCenter + (rearRing[i] - rearCenter) * 0.58f, accent);
        }

        AddTriFan(mesh, rearCenter, rearRing.Select(point => rearCenter + (point - rearCenter) * 0.58f).ToArray(), glow);
        AddRingStruts(mesh, frontRing, rearRing, accent);
        AddTriFan(mesh, frontCenter, frontRing, Darken(armor));
    }

    private static void AddRingStruts(
        List<AircraftVertex> mesh,
        Vector3[] frontRing,
        Vector3[] rearRing,
        Color color)
    {
        for (int i = 0; i < frontRing.Length; i += 2)
        {
            int next = (i + 1) % frontRing.Length;
            AddQuad(mesh, frontRing[i], frontRing[next], rearRing[next], rearRing[i], color);
        }
    }

    private static void AddTriFan(List<AircraftVertex> mesh, Vector3 center, Vector3[] ring, Color color)
    {
        for (int i = 0; i < ring.Length; i++)
            AddTri(mesh, center, ring[i], ring[(i + 1) % ring.Length], color);
    }

    private static void AddBox(List<AircraftVertex> mesh, Vector3 center, Vector3 size, Color top, Color side)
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
        AddQuad(mesh, p010, p110, p111, p011, top);
        AddQuad(mesh, p000, p001, p101, p100, new Color(25, 30, 36));
        AddQuad(mesh, p000, p010, p011, p001, side);
        AddQuad(mesh, p100, p101, p111, p110, Darken(side));
        AddQuad(mesh, p001, p011, p111, p101, Darken(side));
        AddQuad(mesh, p000, p100, p110, p010, Darken(side));
    }

    private static void AddPrism(List<AircraftVertex> mesh, Vector2[] outline, float bottom, float top, Color topColor, Color sideColor)
    {
        Vector3[] lower = outline.Select(point => new Vector3(point.X, bottom, point.Y)).ToArray();
        Vector3[] upper = outline.Select(point => new Vector3(point.X, top, point.Y)).ToArray();
        for (int i = 1; i < outline.Length - 1; i++)
            AddTri(mesh, upper[0], upper[i], upper[i + 1], topColor);
        for (int i = 1; i < outline.Length - 1; i++)
            AddTri(mesh, lower[0], lower[i + 1], lower[i], new Color(30, 36, 41));
        for (int i = 0; i < outline.Length; i++)
        {
            int next = (i + 1) % outline.Length;
            AddQuad(mesh, lower[i], lower[next], upper[next], upper[i], sideColor);
        }
    }

    private static void AddFin(List<AircraftVertex> mesh, float x, float thickness, Color top, Color side)
    {
        Vector3 a = new(x, 0.55f, -0.1f);
        Vector3 b = new(x, 2.1f, 2.0f);
        Vector3 c = new(x, 0.55f, 2.55f);
        Vector3 offset = new(thickness, 0, 0);
        AddTri(mesh, a, b, c, top);
        AddTri(mesh, a + offset, c + offset, b + offset, side);
        AddQuad(mesh, a, a + offset, b + offset, b, side);
        AddQuad(mesh, b, b + offset, c + offset, c, top);
        AddQuad(mesh, c, c + offset, a + offset, a, Darken(side));
    }

    private static void AddQuad(List<AircraftVertex> mesh, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
    {
        AddTri(mesh, a, b, c, color);
        AddTri(mesh, a, c, d, color);
    }

    private static void AddTri(List<AircraftVertex> mesh, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 0.0001f)
            normal = Vector3.Up;
        else
            normal.Normalize();

        Vector3 center = (a + b + c) / 3f;
        Vector3 outward = new(center.X, center.Y - 0.35f, center.Z);
        if (Vector3.Dot(normal, outward) < 0)
            normal = -normal;

        Color shadedColor = ShadeAircraftColor(color, normal);
        mesh.Add(new AircraftVertex(a, normal, shadedColor, TextureCoordinate(a)));
        mesh.Add(new AircraftVertex(b, normal, shadedColor, TextureCoordinate(b)));
        mesh.Add(new AircraftVertex(c, normal, shadedColor, TextureCoordinate(c)));
    }

    private static Color ShadeAircraftColor(Color color, Vector3 normal)
    {
        float shade = 0.62f
            + Math.Max(0, normal.Y) * 0.24f
            + (Math.Abs(normal.X) + Math.Abs(normal.Z)) * 0.07f;
        shade = MathHelper.Clamp(shade, 0.48f, 0.95f);
        return new Color(
            (byte)(color.R * shade),
            (byte)(color.G * shade),
            (byte)(color.B * shade),
            color.A);
    }

    private static Vector2 TextureCoordinate(Vector3 position) =>
        new((position.X + 5.25f) / 10.5f, (position.Z + 5.25f) / 10.5f);

    private static Color Darken(Color color)
    {
        return new Color((byte)(color.R * 0.68f), (byte)(color.G * 0.68f), (byte)(color.B * 0.68f));
    }
}
