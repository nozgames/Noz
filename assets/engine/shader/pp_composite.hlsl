//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Post-process: bloom composite (additive blend of bloom onto original)

#include "noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(bloom_texture, 1)
NOZ_SAMPLER(bloom_sampler, 2)
NOZ_TEXTURE2D(bone_texture, 3)
NOZ_TEXTURE2D(original_texture, 5)
NOZ_SAMPLER(original_sampler, 6)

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
    float intensity : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 0.0, 1.0));
    output.uv = input.uv;
    output.intensity = input.color.r;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float4 original = original_texture().Sample(original_sampler(), input.uv);
    float4 bloom = bloom_texture().Sample(bloom_sampler(), input.uv);
    return float4(original.rgb + bloom.rgb * input.intensity, original.a);
}
