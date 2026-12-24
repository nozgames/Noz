//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D lines of a constant width in pixels (LineMesh3D, Lines3D.cs): one LineInstance3D a segment
//  (slot 1: its ends, each end's colour and the width) on the corner quad (Overlay3D.Quad: x picks
//  the end, y the side). The vertex stage (overlay_line_corner, overlay3d.hlsli) cuts the segment
//  at the near plane, projects its ends and pushes each corner sideways, and a little past its
//  end, by half the width in pixels, so the width holds at any distance. A pixel of feather each
//  side, alpha blended. The colour blends linearly along the segment from one end's to the
//  other's (interpolated with perspective, so its middle is the segment's middle; a cut end takes
//  the colour where the near plane cut it): Blender's edges in vertex select mode, a selected
//  vertex's end orange and an unselected one black.
//
//  Depth (overlay3d.hlsli): tested, not written; a depth-tested line is pulled toward the eye by
//  the view's depth offset, so it draws over the surface it lies on and hides behind others; a
//  see-through one (Wireframe) shows through everything. Draw parameters are OverlayView3D.
//  Only vs_instanced draws: vs_main is there because every shader has one.

#include "../../engine/shader/noz.hlsli"
#include "overlay3d.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels; z: width in pixels; w: 1 see-through
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
};

struct VertexInput
{
    float2 corner : LOC0;       // x: -1 end a, +1 end b; y: -1 / +1, which side
};

struct Segment
{
    float4 a : LOC5;            // xyz: one end; w: width in pixels (0: the draw's)
    float4 b : LOC6;            // xyz: the other end
    float4 color_a : LOC7;      // end a's colour (RGBA8 unorm)
    float4 color_b : LOC8;      // end b's colour
};

struct VertexOutput
{
    float4 position : SV_Position;
    float4 color : TEXCOORD0;
    float2 across : TEXCOORD1;  // x: pixels from the segment's middle line; y: half the width
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);     // outside the depth range: clipped
    output.color = 0;
    output.across = 0;
    return output;
}

VertexOutput vs_instanced(VertexInput input, Segment segment)
{
    VertexOutput output;
    OverlayLineCorner corner = overlay_line_corner(input.corner, segment.a, segment.b, projection, viewport, view_eye, view_forward, view_depth);
    output.position = corner.position;
    output.color = lerp(segment.color_a, segment.color_b, corner.end);
    output.across = corner.across;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float coverage = saturate(input.across.y + 0.5 - abs(input.across.x));
    return float4(input.color.rgb, overlay_fade(input.color.a * coverage, view_depth));
}
