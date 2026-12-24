//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Preserve post-processed color while restoring opaque depth for later geometry.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(color_texture, 1)
NOZ_SAMPLER(color_sampler, 2)
NOZ_TEXTURE_DEPTH(scene_depth, 3)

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
};

struct FragmentOutput
{
    float4 color : SV_Target;
    float depth : SV_Depth;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    return output;
}

FragmentOutput fs_main(VertexOutput input)
{
    FragmentOutput output;
    output.color = color_texture().Sample(color_sampler(), input.uv);
    uint w, h;
    scene_depth().GetDimensions(w, h);
    int2 pixel = clamp(int2(input.uv * float2(w, h)), int2(0, 0), int2(w, h) - 1);
    output.depth = scene_depth().Load(int3(pixel, 0));
    return output;
}
