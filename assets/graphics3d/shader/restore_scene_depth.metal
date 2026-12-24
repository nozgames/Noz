//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Preserve post-processed color while restoring opaque depth for later geometry
//  (Metal twin of restore_scene_depth.hlsl).

#include "../../engine/shader/noz.metali"

// The mesh is MeshVertex; only what is read is declared.
struct VertexInput
{
    float2 position [[attribute(0)]];
    float2 uv [[attribute(1)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
};

struct FragmentOutput
{
    float4 color [[color(0)]];
    float depth [[depth(any)]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    return output;
}

fragment FragmentOutput fs_main(VertexOutput input [[stage_in]],
                                texture2d<float> color_texture [[texture(1)]],
                                sampler color_sampler [[sampler(2)]],
                                depth2d<float> scene_depth [[texture(3)]])
{
    FragmentOutput output;
    output.color = color_texture.sample(color_sampler, input.uv);
    uint w = scene_depth.get_width();
    uint h = scene_depth.get_height();
    int2 pixel = clamp(int2(input.uv * float2(w, h)), int2(0, 0), int2(w, h) - 1);
    output.depth = scene_depth.read(uint2(pixel));
    return output;
}
