//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D points as round dots of a constant size in pixels (PointMesh3D, Points3D.cs): one
//  PointInstance3D a dot (slot 1: its position, diameter and colour) on the corner quad
//  (Overlay3D.Quad), centred on the projected point and a pixel of feather wider, alpha blended.
//  For mesh editors' vertices. Depth as line3d (overlay3d.hlsli): tested without writing and
//  pulled toward the eye, or see-through. Draw parameters are OverlayView3D. Only vs_instanced
//  draws: vs_main is there because every shader has one.

#include "../../engine/shader/noz.hlsli"
#include "overlay3d.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels; z: diameter in pixels; w: 1 see-through
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
};

struct VertexInput
{
    float2 corner : LOC0;       // -1..1
};

struct Point
{
    float4 position : LOC5;     // xyz: where; w: diameter in pixels (0: the draw's)
    float4 color : LOC6;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float4 color : TEXCOORD0;
    float3 local : TEXCOORD1;   // xy: pixels from the centre; z: the radius
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);     // outside the depth range: clipped
    output.color = 0;
    output.local = 0;
    return output;
}

VertexOutput vs_instanced(VertexInput input, Point p)
{
    VertexOutput output;
    OverlayPointCorner corner = overlay_point_corner(input.corner, p.position, projection, viewport, view_eye, view_forward, view_depth);
    output.position = corner.position;
    output.color = p.color;
    output.local = corner.local;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float coverage = saturate(input.local.z + 0.5 - length(input.local.xy));
    return float4(input.color.rgb, overlay_fade(input.color.a * coverage, view_depth));
}
