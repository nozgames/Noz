//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Overlay triangles, the Metal twin of face3d.hlsl: the corners' colours alpha blended, tested
//  without writing depth and pulled toward the eye, or see-through (overlay3d.metali).

#include "overlay3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels; w: 1 see-through
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    int id [[attribute(1)]];
    float4 color [[attribute(2)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float4 color;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    constant Globals& G = globals;
    VertexOutput output;
    bool see_through = G.viewport.w > 0.5;
    float3 world = see_through ? input.position : overlay_pull(input.position, G.view_eye, G.view_forward, G.view_depth.x);
    float4 clip = G.projection * float4(world, 1.0);
    output.position = see_through && clip.z <= clip.w ? overlay_see_through(clip) : clip;
    output.color = input.color;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return float4(input.color.rgb, overlay_fade(input.color.a, globals.view_depth));
}
