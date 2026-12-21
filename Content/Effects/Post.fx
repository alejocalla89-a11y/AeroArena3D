#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
#endif

float2 TexelSize;
float Exposure;
float Contrast;
float Saturation;
float VignetteStrength;
float EdgeThreshold;
float FxaaAmount;
float BloomIntensity;
texture SceneTexture;
sampler2D SceneSampler = sampler_state
{
    Texture = <SceneTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};
texture BloomTexture;
sampler2D BloomSampler = sampler_state
{
    Texture = <BloomTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

struct VertexInput
{
    float4 Position : POSITION;
    float2 TexCoord : TEXCOORD0;
};

struct VertexOutput
{
    float4 Position : SV_POSITION;
    float2 TexCoord : TEXCOORD0;
};

VertexOutput MainVS(VertexInput input)
{
    VertexOutput output;
    output.Position = input.Position;
    output.TexCoord = input.TexCoord;
    return output;
}

float3 SampleScene(float2 uv)
{
    return tex2D(SceneSampler, uv).rgb;
}

float Luma(float3 color)
{
    return dot(color, float3(0.299, 0.587, 0.114));
}

float4 MainPS(VertexOutput input) : COLOR0
{
    float2 uv = input.TexCoord;
    float3 color = SampleScene(uv);

    float3 north = SampleScene(uv + float2(0.0, -TexelSize.y));
    float3 south = SampleScene(uv + float2(0.0, TexelSize.y));
    float3 east = SampleScene(uv + float2(TexelSize.x, 0.0));
    float3 west = SampleScene(uv + float2(-TexelSize.x, 0.0));

    float lumaCenter = Luma(color);
    float lumaNorth = Luma(north);
    float lumaSouth = Luma(south);
    float lumaEast = Luma(east);
    float lumaWest = Luma(west);
    float lumaMin = min(min(lumaNorth, lumaSouth), min(lumaEast, lumaWest));
    float lumaMax = max(max(lumaNorth, lumaSouth), max(lumaEast, lumaWest));
    float edge = max(lumaMax, lumaCenter) - min(lumaMin, lumaCenter);
    if (edge > EdgeThreshold)
    {
        // Only soften real silhouettes: the centre sample must sit outside the
        // neighbourhood range. Interior texture (panel lines, rivets) stays sharp.
        float outside = max(max(lumaCenter - lumaMax, lumaMin - lumaCenter), 0.0);
        if (outside > 0.0)
        {
            float3 average = (north + south + east + west) * 0.25;
            float blend = saturate(outside / edge * 1.6) * FxaaAmount;
            color = lerp(color, average, blend);
        }
    }

    // Filmic ACES Tone Mapping: prevents harsh white clipping on explosions, portals & snow!
    color = color * Exposure + tex2D(BloomSampler, uv).rgb * (BloomIntensity * 1.15);
    float3 aces = (color * (2.51 * color + 0.03)) / (color * (2.43 * color + 0.59) + 0.14);
    color = saturate(lerp(saturate(color), saturate(aces), 0.78));

    float3 curved = color * color * (3.0 - 2.0 * color);
    color = lerp(color, curved, Contrast * 0.65);

    float luma = Luma(color);
    color = lerp(luma.xxx, color, Saturation);

    // Subtle filmic highlight warmth & cool shadow depth
    color += float3(0.012, 0.006, -0.009) * luma;
    color *= float3(0.99, 0.996, 1.015);

    float2 centered = uv - 0.5;
    color *= saturate(1.0 - dot(centered, centered) * VignetteStrength);
    return float4(color, 1.0);
}

technique PostTechnique
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL MainVS();
        PixelShader = compile PS_SHADERMODEL MainPS();
    }
}
