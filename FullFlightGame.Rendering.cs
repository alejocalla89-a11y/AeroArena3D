using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace AeroArena3D;

internal sealed partial class FullFlightGame : Game
{
    private static readonly Vector3 SunDirection =
        Vector3.Normalize(new Vector3(0.50f, -0.55f, 0.67f));
    private static readonly Vector3 SunColor = new(1.00f, 0.96f, 0.88f);
    private static readonly Vector3 AmbientSkyColor = new(0.26f, 0.33f, 0.43f);
    private static readonly Vector3 AmbientGroundColor = new(0.10f, 0.12f, 0.09f);
    private static readonly Vector3 FogColor = new(0.65f, 0.79f, 0.88f);
    private static readonly VertexPositionTexture[] PostQuadVertices =
    {
        new(new Vector3(-1f, -1f, 0f), new Vector2(0f, 1f)),
        new(new Vector3(1f, -1f, 0f), new Vector2(1f, 1f)),
        new(new Vector3(1f, 1f, 0f), new Vector2(1f, 0f)),
        new(new Vector3(-1f, -1f, 0f), new Vector2(0f, 1f)),
        new(new Vector3(1f, 1f, 0f), new Vector2(1f, 0f)),
        new(new Vector3(-1f, 1f, 0f), new Vector2(0f, 0f))
    };

    private string GraphicsQualityName => graphicsQuality switch
    {
        <= 0 => "BAJO",
        1 => "MEDIO",
        _ => "ALTO"
    };

    private void ApplyQualityPreset()
    {
        graphicsQuality = Math.Clamp(graphicsQuality, 0, 2);
        postProcessingEnabled = graphicsQuality >= 1;
        bloomEnabled = graphicsQuality >= 2;
    }

    private void SetCommonEffectParameters(Effect effect)
    {
        effect.Parameters["View"].SetValue(view);
        effect.Parameters["Projection"].SetValue(projection);
        effect.Parameters["CameraPosition"].SetValue(cameraPosition);
        effect.Parameters["SunDirection"].SetValue(SunDirection);
        effect.Parameters["SunColor"].SetValue(SunColor);
        effect.Parameters["AmbientSky"].SetValue(AmbientSkyColor);
        effect.Parameters["AmbientGround"].SetValue(AmbientGroundColor);
        effect.Parameters["FogColor"].SetValue(FogColor);
    }

    private void ConfigureAircraftEffect()
    {
        SetCommonEffectParameters(aircraftEffect);
        aircraftEffect.Parameters["AmbientSky"].SetValue(new Vector3(0.58f, 0.64f, 0.72f));
        aircraftEffect.Parameters["AmbientGround"].SetValue(new Vector3(0.32f, 0.36f, 0.40f));
        aircraftEffect.Parameters["SunColor"].SetValue(new Vector3(0.92f, 0.90f, 0.86f));
        if (IsSpaceMap)
        {
            aircraftEffect.Parameters["FogColor"].SetValue(new Vector3(0.02f, 0.03f, 0.06f));
            aircraftEffect.Parameters["FogStart"].SetValue(50000f);
            aircraftEffect.Parameters["FogEnd"].SetValue(60000f);
        }
        else
        {
            aircraftEffect.Parameters["FogStart"].SetValue(1400f);
            aircraftEffect.Parameters["FogEnd"].SetValue(6800f);
        }
        aircraftEffect.Parameters["SpecularPower"].SetValue(42f);
        aircraftEffect.Parameters["SpecularIntensity"].SetValue(0.28f);
        aircraftEffect.Parameters["FresnelIntensity"].SetValue(0.16f);
        aircraftEffect.Parameters["DetailBump"].SetValue(0.45f);
        aircraftEffect.Parameters["TextureTexel"].SetValue(
            1f / ShipMesh.AircraftTextureSize);
        aircraftEffect.Parameters["Texture"].SetValue(aircraftTexture);
    }

    private void ConfigureTerrainEffect()
    {
        SetCommonEffectParameters(terrainEffect);
        if (bossWorldDarken > 0.01f && !IsSpaceMap)
        {
            Vector3 stormTint = new(
                bossWorldTint.R / 255f,
                bossWorldTint.G / 255f,
                bossWorldTint.B / 255f);
            float d = bossWorldDarken;
            terrainEffect.Parameters["SunColor"].SetValue(
                Vector3.Lerp(SunColor, stormTint * 1.15f + new Vector3(0.18f, 0.16f, 0.18f), d * 0.78f));
            terrainEffect.Parameters["AmbientSky"].SetValue(
                Vector3.Lerp(AmbientSkyColor, stormTint * 0.9f, d * 0.75f));
            terrainEffect.Parameters["AmbientGround"].SetValue(
                Vector3.Lerp(AmbientGroundColor, stormTint * 0.35f, d * 0.75f));
            terrainEffect.Parameters["FogColor"].SetValue(
                Vector3.Lerp(FogColor, stormTint * 1.25f, d * 0.85f));
        }
        terrainEffect.Parameters["SnowAmount"].SetValue(IsSnowMap ? 1f : 0f);
        if (IsSnowMap)
        {
            // Dense Arctic Blizzard Mist & Alpine Snow Lighting!
            Vector3 snowFog = new(0.79f, 0.86f, 0.94f);
            Vector3 snowSun = new(0.90f, 0.95f, 1.00f);
            Vector3 snowSky = new(0.46f, 0.55f, 0.66f);
            if (bossWorldDarken > 0.01f)
            {
                Vector3 stormTint = new(bossWorldTint.R / 255f, bossWorldTint.G / 255f, bossWorldTint.B / 255f);
                snowFog = Vector3.Lerp(snowFog, stormTint * 1.15f + new Vector3(0.18f, 0.14f, 0.16f), bossWorldDarken * 0.72f);
                snowSun = Vector3.Lerp(snowSun, stormTint * 1.2f + new Vector3(0.22f, 0.16f, 0.18f), bossWorldDarken * 0.72f);
                snowSky = Vector3.Lerp(snowSky, stormTint * 0.95f, bossWorldDarken * 0.68f);
            }
            terrainEffect.Parameters["FogColor"].SetValue(snowFog);
            terrainEffect.Parameters["SunColor"].SetValue(snowSun);
            terrainEffect.Parameters["AmbientSky"].SetValue(snowSky);
            terrainEffect.Parameters["FogStart"].SetValue(240f);
            terrainEffect.Parameters["FogEnd"].SetValue(2150f);
            terrainEffect.Parameters["FogDensity"].SetValue(0.00095f);
            terrainEffect.Parameters["HeightFogBase"].SetValue(45f);
            terrainEffect.Parameters["HeightFogFalloff"].SetValue(0.0065f);
            terrainEffect.Parameters["HeightFogStrength"].SetValue(0.86f);
        }
        else
        {
            terrainEffect.Parameters["FogStart"].SetValue(700f);
            terrainEffect.Parameters["FogEnd"].SetValue(4900f);
            terrainEffect.Parameters["FogDensity"].SetValue(0.00042f);
            terrainEffect.Parameters["HeightFogBase"].SetValue(6f);
            terrainEffect.Parameters["HeightFogFalloff"].SetValue(0.0115f);
            terrainEffect.Parameters["HeightFogStrength"].SetValue(0.62f);
        }
        terrainEffect.Parameters["SpecularPower"].SetValue(10f);
        terrainEffect.Parameters["SpecularIntensity"].SetValue(0.05f);
        terrainEffect.Parameters["DetailStrength"].SetValue(0.85f);
        terrainEffect.Parameters["MacroStrength"].SetValue(0.50f);
        terrainEffect.Parameters["MacroScale"].SetValue(0.07f);
        terrainEffect.Parameters["PatchStrength"].SetValue(0.85f);
        terrainEffect.Parameters["PatchScale"].SetValue(1f / 420f);
        terrainEffect.Parameters["FineStrength"].SetValue(graphicsQuality >= 2 ? 1.6f : 0f);
        terrainEffect.Parameters["FineScale"].SetValue(1f / 9f);
        terrainEffect.Parameters["PatchTexture"].SetValue(terrainPatchTexture);
        terrainEffect.Parameters["Texture"].SetValue(terrainTexture);
    }

    private void EnsureSceneTarget()
    {
        PresentationParameters presentation = GraphicsDevice.PresentationParameters;
        int samples = graphicsQuality >= 2 ? 4 : 0;
        if (sceneTarget is not null
            && sceneTarget.Width == presentation.BackBufferWidth
            && sceneTarget.Height == presentation.BackBufferHeight
            && sceneTarget.MultiSampleCount == samples)
            return;

        sceneTarget?.Dispose();
        sceneTarget = new RenderTarget2D(GraphicsDevice,
            presentation.BackBufferWidth, presentation.BackBufferHeight,
            false, SurfaceFormat.Color, DepthFormat.Depth24,
            samples, RenderTargetUsage.DiscardContents);
    }

    private void EnsureBloomTargets()
    {
        int width = Math.Max(8, GraphicsDevice.PresentationParameters.BackBufferWidth / 4);
        int height = Math.Max(8, GraphicsDevice.PresentationParameters.BackBufferHeight / 4);
        if (bloomTargetA is not null
            && bloomTargetA.Width == width
            && bloomTargetA.Height == height)
            return;

        bloomTargetA?.Dispose();
        bloomTargetB?.Dispose();
        bloomTargetA = new RenderTarget2D(GraphicsDevice, width, height,
            false, SurfaceFormat.Color, DepthFormat.None);
        bloomTargetB = new RenderTarget2D(GraphicsDevice, width, height,
            false, SurfaceFormat.Color, DepthFormat.None);
    }

    private void DrawFullscreenQuad()
    {
        foreach (EffectPass pass in bloomEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(
                PrimitiveType.TriangleList, PostQuadVertices, 0, 2);
        }
    }

    private void DrawBloom()
    {
        EnsureBloomTargets();
        if (!bloomEnabled)
        {
            GraphicsDevice.SetRenderTarget(bloomTargetA);
            GraphicsDevice.Clear(Color.Black);
            return;
        }

        bloomEffect.Parameters["TexelSize"].SetValue(new Vector2(
            1f / Math.Max(1, bloomTargetA!.Width),
            1f / Math.Max(1, bloomTargetA.Height)));
        bloomEffect.Parameters["Threshold"].SetValue(0.82f);

        bloomEffect.CurrentTechnique = bloomEffect.Techniques["BrightPass"];
        bloomEffect.Parameters["SourceTexture"].SetValue(sceneTarget);
        GraphicsDevice.SetRenderTarget(bloomTargetA);
        GraphicsDevice.Clear(Color.Black);
        DrawFullscreenQuad();

        bloomEffect.CurrentTechnique = bloomEffect.Techniques["Blur"];
        bloomEffect.Parameters["Direction"].SetValue(new Vector2(1f, 0f));
        bloomEffect.Parameters["SourceTexture"].SetValue(bloomTargetA);
        GraphicsDevice.SetRenderTarget(bloomTargetB);
        GraphicsDevice.Clear(Color.Black);
        DrawFullscreenQuad();

        bloomEffect.Parameters["Direction"].SetValue(new Vector2(0f, 1f));
        bloomEffect.Parameters["SourceTexture"].SetValue(bloomTargetB);
        GraphicsDevice.SetRenderTarget(bloomTargetA);
        GraphicsDevice.Clear(Color.Black);
        DrawFullscreenQuad();
    }

    private void DrawScenePostProcess()
    {
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        DrawBloom();

        GraphicsDevice.SetRenderTarget(null);
        GraphicsDevice.Clear(Color.Black);

        postEffect.Parameters["SceneTexture"].SetValue(sceneTarget);
        postEffect.Parameters["BloomTexture"].SetValue(bloomTargetA);
        postEffect.Parameters["BloomIntensity"].SetValue(0.45f);
        postEffect.Parameters["TexelSize"].SetValue(new Vector2(
            1f / Math.Max(1, sceneTarget!.Width),
            1f / Math.Max(1, sceneTarget.Height)));
        postEffect.Parameters["Exposure"].SetValue(0.97f);
        postEffect.Parameters["Contrast"].SetValue(0.22f);
        postEffect.Parameters["Saturation"].SetValue(1.12f);
        postEffect.Parameters["VignetteStrength"].SetValue(0.26f);
        postEffect.Parameters["EdgeThreshold"].SetValue(0.075f);
        // MSAA already resolves geometry edges; FXAA on top would only smear the
        // texture. Keep it only for the presets that render without MSAA.
        int sceneSamples = sceneTarget?.MultiSampleCount ?? 0;
        postEffect.Parameters["FxaaAmount"].SetValue(sceneSamples > 0 ? 0f : 0.75f);

        foreach (EffectPass pass in postEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserPrimitives(
                PrimitiveType.TriangleList, PostQuadVertices, 0, 2);
        }

        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
    }
}

