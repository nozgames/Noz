//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D points as round dots of a constant size in pixels, the Metal twin of point3d.hlsl: one
//  PointInstance3D a dot (the instance stream, attributes 5..6) on the corner quad; depth-tested
//  and pulled toward the eye, or see-through (overlay3d.metali). Only vs_instanced draws.

#include "overlay3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels; z: diameter in pixels; w: 1 see-through
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
};

struct VertexInput
{
    float2 corner [[attribute(0)]];
};

struct InstancedInput
{
    float2 corner [[attribute(0)]];     // -1..1
    float4 position [[attribute(5)]];   // xyz: where; w: diameter in pixels (0: the draw's)
    float4 color [[attribute(6)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float4 color;
    float3 local;               // xy: pixels from the centre; z: the radius
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);
    output.color = float4(0.0);
    output.local = float3(0.0);
    return output;
}

vertex VertexOutput vs_instanced(InstancedInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    constant Globals& G = globals;
    VertexOutput output;
    OverlayPointCorner corner = overlay_point_corner(input.corner, input.position, G.projection, G.viewport, G.view_eye, G.view_forward, G.view_depth);
    output.position = corner.position;
    output.color = input.color;
    output.local = corner.local;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    float coverage = saturate(input.local.z + 0.5 - length(input.local.xy));
    return float4(input.color.rgb, overlay_fade(input.color.a * coverage, globals.view_depth));
}
