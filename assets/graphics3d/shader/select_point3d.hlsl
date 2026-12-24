//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's dots (SelectBuffer3D, Select3D.cs; PointMesh3D.DrawSelect): each dot drawn
//  as point3d draws it (overlay_point_corner, overlay3d.hlsli: the same diameter, the same depth
//  offset), its id (the id base plus the instance's index) on the pixels inside its circle. Depth
//  tested against the pass's faces, not written. Draw parameters are SelectView3D.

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
    float4 select;              // x: the id base (its bits)
};

struct VertexInput
{
    float2 corner : LOC0;
};

struct Point
{
    float4 position : LOC5;
    float4 color : LOC6;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float3 local : TEXCOORD0;
    nointerpolation uint id : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);     // outside the depth range: clipped
    output.local = 0;
    output.id = 0;
    return output;
}

VertexOutput vs_instanced(VertexInput input, Point p, uint instance : SV_InstanceID)
{
    VertexOutput output;
    OverlayPointCorner corner = overlay_point_corner(input.corner, p.position, projection, viewport, view_eye, view_forward, view_depth);
    output.position = corner.position;
    output.local = corner.local;
    output.id = asuint(select.x) + instance;
    return output;
}

uint fs_main(VertexOutput input) : SV_Target
{
    if (length(input.local.xy) > input.local.z) discard;
    return input.id;
}
