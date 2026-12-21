#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
#endif

float2 TexelSize;
float Threshold;
float2 Direction;
texture SourceTexture;
sampler2D SourceSampler = sampler_state
{
    Texture = <SourceTexture>;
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

VertexOutput QuadVS(VertexInput input)
{
    VertexOutput output;
    output.Position = input.Position;
    output.TexCoord = input.TexCoord;
    return output;
}

float Luma(float3 color)
{
    return dot(color, float3(0.299, 0.587, 0.114));
}

float4 BrightPS(VertexOutput input) : COLOR0
{
    float3 color = tex2D(SourceSampler, input.TexCoord).rgb;
    float luma = Luma(color);
    float contribution = max(0.0, luma - Threshold) / max(luma, 0.0001);
    return float4(color * contribution, 1.0);
}

float4 BlurPS(VertexOutput input) : COLOR0
{
    float2 offset = Direction * TexelSize;
    float3 color = tex2D(SourceSampler, input.TexCoord).rgb * 0.227027;
    color += tex2D(SourceSampler, input.TexCoord + offset * 1.384615).rgb * 0.316216;
    color += tex2D(SourceSampler, input.TexCoord - offset * 1.384615).rgb * 0.316216;
    color += tex2D(SourceSampler, input.TexCoord + offset * 3.230769).rgb * 0.070270;
    color += tex2D(SourceSampler, input.TexCoord - offset * 3.230769).rgb * 0.070270;
    return float4(color, 1.0);
}

technique BrightPass
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL QuadVS();
        PixelShader = compile PS_SHADERMODEL BrightPS();
    }
}

technique Blur
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL QuadVS();
        PixelShader = compile PS_SHADERMODEL BlurPS();
    }
}
