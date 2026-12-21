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
float SpecularPower;
float SpecularIntensity;
float FresnelIntensity;
float DetailBump;
float TextureTexel;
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

struct VertexInput
{
    float4 Position : POSITION;
    float3 Normal : NORMAL;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD0;
};

struct VertexOutput
{
    float4 Position : SV_POSITION;
    float3 Normal : TEXCOORD0;
    float3 WorldPosition : TEXCOORD1;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD2;
    float Fog : TEXCOORD3;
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
    float distanceToCamera = distance(worldPosition.xyz, CameraPosition);
    output.Fog = saturate((FogEnd - distanceToCamera) / max(0.001, FogEnd - FogStart));
    return output;
}

float3 DetailNormal(float3 normal, float2 texCoord)
{
    // Cheap bump from the panel texture. The UVs are triplanar, so the tangent
    // frame is rebuilt from the dominant normal axis instead of a tangent buffer.
    float left = tex2D(TextureSampler, texCoord - float2(TextureTexel, 0.0)).r;
    float right = tex2D(TextureSampler, texCoord + float2(TextureTexel, 0.0)).r;
    float down = tex2D(TextureSampler, texCoord - float2(0.0, TextureTexel)).r;
    float up = tex2D(TextureSampler, texCoord + float2(0.0, TextureTexel)).r;

    float3 axis = abs(normal);
    float3 tangentU;
    float3 tangentV;
    if (axis.y >= axis.x && axis.y >= axis.z)
    {
        tangentU = float3(1.0, 0.0, 0.0);
        tangentV = float3(0.0, 0.0, 1.0);
    }
    else if (axis.x >= axis.z)
    {
        tangentU = float3(0.0, 0.0, 1.0);
        tangentV = float3(0.0, 1.0, 0.0);
    }
    else
    {
        tangentU = float3(1.0, 0.0, 0.0);
        tangentV = float3(0.0, 1.0, 0.0);
    }

    float2 slope = float2(right - left, up - down);
    return normalize(normal - (tangentU * slope.x + tangentV * slope.y) * DetailBump);
}

float4 MainPS(VertexOutput input) : COLOR0
{
    float4 detail = tex2D(TextureSampler, input.TexCoord);
    float3 albedo = input.Color.rgb * detail.rgb;
    float luma = dot(albedo, float3(0.299, 0.587, 0.114));
    albedo = lerp(albedo, luma.xxx, 0.16);
    float3 viewDirection = normalize(CameraPosition - input.WorldPosition);
    float3 normal = normalize(input.Normal);
    if (dot(normal, viewDirection) < 0.0)
        normal = -normal;
    normal = DetailNormal(normal, input.TexCoord);
    float3 lightDirection = normalize(-SunDirection);
    float3 halfDirection = normalize(lightDirection + viewDirection);

    float diffuseAmount = saturate(dot(normal, lightDirection));
    float wrapDiffuse = saturate((dot(normal, lightDirection) + 0.25) / 1.25);
    float3 ambient = lerp(AmbientGround, AmbientSky, normal.y * 0.5 + 0.5);
    float gloss = lerp(0.55, 1.0, detail.a);

    // Dual-lobe aerospace metallic specular (crisp glint + broad brushed metal sheen)
    float ndh = saturate(dot(normal, halfDirection));
    float specSharp = pow(ndh, SpecularPower * 1.65) * SpecularIntensity * 1.35 * diffuseAmount * gloss;
    float specBroad = pow(ndh, max(6.0, SpecularPower * 0.28)) * SpecularIntensity * 0.45 * wrapDiffuse;

    // Hemispheric sky-ground environment reflection for realistic metal & canopy glass
    float3 refl = reflect(-viewDirection, normal);
    float skyFactor = smoothstep(-0.18, 0.55, refl.y);
    float horizonGlow = pow(1.0 - abs(refl.y), 5.0) * 0.35;
    float3 envRefl = lerp(AmbientGround * 0.9, AmbientSky * 1.35, skyFactor) + SunColor * horizonGlow;

    float ndv = saturate(dot(normal, viewDirection));
    float fresnel = pow(1.0 - ndv, 3.5);
    float rim = fresnel * (FresnelIntensity * 1.55 + 0.14 * saturate(dot(-viewDirection, lightDirection) * 0.5 + 0.5));

    float3 color = albedo * (ambient * 0.92 + SunColor * (diffuseAmount * 0.88 + wrapDiffuse * 0.16));
    color += lerp(SunColor, albedo * 1.2, 0.35) * specBroad;
    color += SunColor * specSharp;
    color += envRefl * (0.14 * gloss + rim * 0.85);
    color = lerp(FogColor, color, input.Fog);
    return float4(color, 1.0);
}

technique AircraftTechnique
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL MainVS();
        PixelShader = compile PS_SHADERMODEL MainPS();
    }
}
