//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Post-process: 9-tap tent upsample + blend with mip at target resolution

#include "noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(source, 1)
NOZ_SAMPLER(source_sampler, 2)
NOZ_TEXTURE2D(bone_texture, 3)
NOZ_TEXTURE2D(mip_texture, 5)
NOZ_SAMPLER(mip_sampler, 6)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
};

struct VertexInput
{
    float2 position : LOC0;
    float2 uv : LOC1;
    float2 normal : LOC2;
    float4 color : LOC3;
    int bone : LOC4;
    int atlas : LOC5;
    int frame_count : LOC6;
    float frame_width : LOC7;
    float frame_rate : LOC8;
    float frame_time : LOC9;
    float4 overlay_color : LOC10;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 0.0, 1.0));
    output.uv = input.uv;
    output.color = input.color;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    // color.g = texel_w, color.b = texel_h
    float2 t = float2(input.color.g, input.color.b);
    float2 uv = input.uv;
    Texture2D<float4> src = source();
    SamplerState s = source_sampler();

    float4 result = src.Sample(s, uv + float2(-1.0, -1.0) * t) * 1.0;
    result += src.Sample(s, uv + float2( 0.0, -1.0) * t) * 2.0;
    result += src.Sample(s, uv + float2( 1.0, -1.0) * t) * 1.0;
    result += src.Sample(s, uv + float2(-1.0,  0.0) * t) * 2.0;
    result += src.Sample(s, uv) * 4.0;
    result += src.Sample(s, uv + float2( 1.0,  0.0) * t) * 2.0;
    result += src.Sample(s, uv + float2(-1.0,  1.0) * t) * 1.0;
    result += src.Sample(s, uv + float2( 0.0,  1.0) * t) * 2.0;
    result += src.Sample(s, uv + float2( 1.0,  1.0) * t) * 1.0;
    result /= 16.0;

    float4 mip = mip_texture().Sample(mip_sampler(), uv);
    return result + mip;
}
