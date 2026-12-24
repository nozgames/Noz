//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's segments (SelectBuffer3D, Select3D.cs; LineMesh3D.DrawSelect): each
//  segment drawn as line3d draws it (overlay_line_corner, overlay3d.hlsli: the same width in
//  pixels, the same depth offset), writing its id (the id base plus the instance's index) into
//  the integer target; the feathered edge is drawn where it covers half a pixel or more. Depth
//  tested against the faces the pass drew first, not written. Draw parameters are SelectView3D.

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
    float4 select;              // x: the id base (its bits)
};

struct VertexInput
{
    float2 corner : LOC0;
};

struct Segment
{
    float4 a : LOC5;
    float4 b : LOC6;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 across : TEXCOORD0;
    nointerpolation uint id : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);     // outside the depth range: clipped
    output.across = 0;
    output.id = 0;
    return output;
}

VertexOutput vs_instanced(VertexInput input, Segment segment, uint instance : SV_InstanceID)
{
    VertexOutput output;
    OverlayLineCorner corner = overlay_line_corner(input.corner, segment.a, segment.b, projection, viewport, view_eye, view_forward, view_depth);
    output.position = corner.position;
    output.across = corner.across;
    output.id = asuint(select.x) + instance;
    return output;
}

uint fs_main(VertexOutput input) : SV_Target
{
    if (abs(input.across.x) > input.across.y) discard;
    return input.id;
}
