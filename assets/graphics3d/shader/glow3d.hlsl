//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a surface gives to the glow's picture (Glow3D.cs): its colour by its vertex emission, and
//  black where it has none, so it hides what shines behind it. A dark emissive surface (a portal's
//  black heart) gives nothing. Drawn with lit3d's vertices; the texture is lit3d_textured's, or white.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(base_color_texture, 1)
NOZ_SAMPLER(base_color_sampler, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 surface;     // x: how far down the texture its colours lie (Shapes3D.Mesh's shift: a team's), y: how much of its light it gives (its glow)
};

struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float4 color : LOC4;
    float emission : LOC14;
    float4 uv12 : LOC15;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : TEXCOORD1;
    float emission : TEXCOORD2;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 1.0));
    output.uv = input.uv0 + float2(0.0, surface.x);
    output.color = input.color;
    output.emission = input.emission;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    if (input.emission <= 0.0)
        return float4(0.0, 0.0, 0.0, 1.0);
    float3 rgb = base_color_texture().Sample(base_color_sampler(), input.uv).rgb * input.color.rgb;
    float peak = max(rgb.r, max(rgb.g, rgb.b));
    rgb *= surface.y * saturate(input.emission) * smoothstep(0.3, 0.8, peak);
    return float4(saturate(rgb), input.color.a);
}
