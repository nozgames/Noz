//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's dots, the Metal twin of select_point3d.hlsl: point3d's corners
//  (overlay_point_corner), the id base plus the instance's index (less the base instance) on the
//  pixels inside the circle.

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
    float4 select;              // x: the id base (its bits)
};

struct VertexInput
{
    float2 corner [[attribute(0)]];
};

struct InstancedInput
{
    float2 corner [[attribute(0)]];
    float4 position [[attribute(5)]];
    float4 color [[attribute(6)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float3 local;
    uint id [[flat]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);
    output.local = float3(0.0);
    output.id = 0;
    return output;
}

vertex VertexOutput vs_instanced(InstancedInput input [[stage_in]], constant Globals& globals [[buffer(0)]],
    uint instance [[instance_id]], uint base_instance [[base_instance]])
{
    constant Globals& G = globals;
    VertexOutput output;
    OverlayPointCorner corner = overlay_point_corner(input.corner, input.position, G.projection, G.viewport, G.view_eye, G.view_forward, G.view_depth);
    output.position = corner.position;
    output.local = corner.local;
    output.id = as_type<uint>(G.select.x) + (instance - base_instance);
    return output;
}

fragment uint fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    if (length(input.local.xy) > input.local.z) discard_fragment();
    return input.id;
}
