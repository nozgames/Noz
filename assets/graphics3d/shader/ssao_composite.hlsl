//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Full-resolution SSAO composite. The filtered AO texture is upsampled over
//  the untouched scene color; vertex color.r selects the diagnostic view.
//  Both textures are sampled before the branch so the samples stay in uniform control flow.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(ao_texture, 1)
NOZ_SAMPLER(ao_sampler, 2)
NOZ_TEXTURE2D(scene_texture, 3)
NOZ_SAMPLER(scene_sampler, 4)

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
    float debug_view : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    output.debug_view = input.color.r;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float ao = ao_texture().Sample(ao_sampler(), input.uv).r;
    float4 scene = scene_texture().Sample(scene_sampler(), input.uv);
    if (input.debug_view > 0.5)
        return float4(ao, ao, ao, 1.0);
    return float4(scene.rgb * ao, scene.a);
}
