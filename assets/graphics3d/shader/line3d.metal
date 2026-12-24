//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D lines of a constant width in pixels, the Metal twin of line3d.hlsl: one LineInstance3D a
//  segment (the instance stream, attributes 5..8: its ends and each end's colour, blended along
//  it) on the corner quad; depth-tested and pulled toward the eye, or see-through
//  (overlay3d.metali). Only vs_instanced draws.

#include "overlay3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels; z: width in pixels; w: 1 see-through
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
    float2 corner [[attribute(0)]];     // x: -1 end a, +1 end b; y: -1 / +1, which side
    float4 a [[attribute(5)]];          // xyz: one end; w: width in pixels (0: the draw's)
    float4 b [[attribute(6)]];
    float4 color_a [[attribute(7)]];    // end a's colour (RGBA8 unorm)
    float4 color_b [[attribute(8)]];    // end b's colour
};

struct VertexOutput
{
    float4 position [[position]];
    float4 color;
    float2 across;              // x: pixels from the segment's middle line; y: half the width
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);
    output.color = float4(0.0);
    output.across = float2(0.0);
    return output;
}

vertex VertexOutput vs_instanced(InstancedInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    constant Globals& G = globals;
    VertexOutput output;
    OverlayLineCorner corner = overlay_line_corner(input.corner, input.a, input.b, G.projection, G.viewport, G.view_eye, G.view_forward, G.view_depth);
    output.position = corner.position;
    output.color = mix(input.color_a, input.color_b, corner.end);
    output.across = corner.across;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    float coverage = saturate(input.across.y + 0.5 - abs(input.across.x));
    return float4(input.color.rgb, overlay_fade(input.color.a * coverage, globals.view_depth));
}
