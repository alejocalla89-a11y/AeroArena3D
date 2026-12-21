#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
#endif

float4x4 World;
float4x4 WorldInverseTranspose;
float4x4 View;
float4x4 Projection;
float3 CameraPosition;
float3 SunDirection;
float3 SunColor;
float3 AmbientSky;
float3 AmbientGround;
float3 FogColor;
float FogStart;
float FogEnd;
float FogDensity;
float HeightFogBase;
float HeightFogFalloff;
float HeightFogStrength;
float SpecularPower;
float SpecularIntensity;
float DetailStrength;
float MacroStrength;
float MacroScale;
float PatchStrength;
float PatchScale;
float FineStrength;
float FineScale;
float SnowAmount;
texture Texture;
sampler2D TextureSampler = sampler_state
{
    Texture = <Texture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Wrap;
    AddressV = Wrap;
};
texture PatchTexture;
sampler2D PatchSampler = sampler_state
{
    Texture = <PatchTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Wrap;
    AddressV = Wrap;
};

struct VertexInput
{
    float4 Position : POSITION;
    float4 Color : COLOR0;
    float3 Normal : NORMAL;
    float2 TexCoord : TEXCOORD0;
};

struct VertexOutput
{
    float4 Position : SV_POSITION;
    float3 Normal : TEXCOORD0;
    float3 WorldPosition : TEXCOORD1;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD2;
    float Distance : TEXCOORD3;
};

VertexOutput MainVS(VertexInput input)
{
    VertexOutput output;
    float4 worldPosition = mul(input.Position, World);
    output.Position = mul(mul(worldPosition, View), Projection);
    output.Normal = mul(input.Normal, (float3x3)WorldInverseTranspose);
    output.WorldPosition = worldPosition.xyz;
    output.Color = input.Color;
    output.TexCoord = input.TexCoord;
    output.Distance = distance(worldPosition.xyz, CameraPosition);
    return output;
}

float4 MainPS(VertexOutput input) : COLOR0
{
    float4 detail = tex2D(TextureSampler, input.TexCoord);
    float4 macro = tex2D(TextureSampler, input.TexCoord * MacroScale
        + float2(0.37, 0.11));
    float3 textureColor = lerp(1.0, detail.rgb, DetailStrength);
    textureColor *= lerp(1.0, macro.rgb, MacroStrength);
    float3 patch = tex2D(PatchSampler, input.WorldPosition.xz * PatchScale).rgb;
    textureColor *= lerp(1.0, patch, PatchStrength);
    float3 fine = tex2D(TextureSampler, input.WorldPosition.xz * FineScale).rgb;
    textureColor *= 1.0 + (fine.r - 0.90) * FineStrength;

    float3 normal = normalize(input.Normal);
    float3 albedo = input.Color.rgb * textureColor;

    // Slope-based cliff rock & horizontal rock strata on steep terrain faces.
    // Vertex alpha acts as the cliff-rock mask (1 = terrain, 0 = trees/props)
    // so pine foliage keeps its true green instead of turning gray stone.
    float cliffMask = saturate((0.86 - normal.y) * 3.8) * input.Color.a;
    float strata = 0.88 + 0.12 * sin(input.WorldPosition.y * 0.24
        + macro.r * 5.2 + patch.g * 3.1);
    float3 cliffRock = float3(0.47, 0.45, 0.40) * strata * lerp(0.84, 1.12, detail.r);
    albedo = lerp(albedo, cliffRock, cliffMask * 0.72);

    // Mission 2: Snowy Alpine Mountains transformation (crisp snow caps & slate granite cliffs!)
    if (SnowAmount > 0.01)
    {
        float snowSlope = saturate((normal.y - 0.48) * 3.6);
        float snowNoise = 0.92 + 0.08 * detail.r;
        float3 alpineSnow = float3(0.90, 0.94, 0.99) * snowNoise;
        float3 darkGranite = float3(0.28, 0.32, 0.39) * strata * lerp(0.82, 1.12, detail.r);
        float3 pineFrost = lerp(albedo * float3(0.55, 0.68, 0.64), alpineSnow, snowSlope * 0.85);
        float3 snowyTerrain = lerp(darkGranite, alpineSnow, snowSlope);
        float3 snowyTarget = lerp(pineFrost, snowyTerrain, input.Color.a);
        albedo = lerp(albedo, snowyTarget, SnowAmount);
    }

    float luma = dot(albedo, float3(0.299, 0.587, 0.114));
    albedo = lerp(albedo, luma.xxx, 0.16);

    float3 lightDirection = normalize(-SunDirection);
    float3 viewDirection = normalize(CameraPosition - input.WorldPosition);
    float3 halfDirection = normalize(lightDirection + viewDirection);

    float diffuseAmount = saturate(dot(normal, lightDirection));
    float3 ambient = lerp(AmbientGround, AmbientSky, normal.y * 0.5 + 0.5);
    float specular = pow(saturate(dot(normal, halfDirection)), SpecularPower)
        * SpecularIntensity * diffuseAmount;

    float3 color = albedo * (ambient + SunColor * diffuseAmount);
    color += SunColor * specular;

    // Volumetric-style atmospheric distance + valley height mist with soft
    // directional sun scattering toward the horizon.
    float dist = input.Distance;
    float distLinear = saturate((dist - FogStart) / max(0.001, FogEnd - FogStart));
    float distExp = 1.0 - exp(-max(0.0, dist - FogStart * 0.45) * FogDensity);
    float distanceFog = saturate(max(distExp, distLinear * distLinear));

    float heightAboveBase = max(0.0, input.WorldPosition.y - HeightFogBase);
    float valleyDensity = exp(-heightAboveBase * HeightFogFalloff);
    float valleyDist = 1.0 - exp(-dist * 0.00062);
    float heightFog = saturate(valleyDensity * valleyDist * HeightFogStrength);

    float totalFog = saturate(1.0 - (1.0 - distanceFog) * (1.0 - heightFog));

    float sunAlign = saturate(dot(-viewDirection, lightDirection));
    float sunScatter = pow(sunAlign, 5.0);
    float3 valleyTint = lerp(FogColor * float3(0.95, 1.00, 1.04), FogColor, 1.0 - heightFog * 0.5);
    float3 scatteredFog = lerp(valleyTint, SunColor * 0.96, sunScatter * 0.34);

    color = lerp(color, scatteredFog, totalFog);
    return float4(color, 1.0);
}

technique TerrainTechnique
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL MainVS();
        PixelShader = compile PS_SHADERMODEL MainPS();
    }
}
