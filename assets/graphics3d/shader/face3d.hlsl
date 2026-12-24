//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Overlay triangles (FaceMesh3D, Faces3D.cs): a mesh editor's face tints (a selected face's
//  orange) over the shaded surface, the corners' colours alpha blended. Depth as the overlay
//  lines and dots (overlay3d.hlsli): tested without writing, pulled toward the eye by the view's
//  depth offset so a face draws over the surface it is, or see-through (Wireframe, X-ray).
//  Draw parameters are OverlayView3D.

#include "../../engine/shader/noz.hlsli"
#include "overlay3d.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 viewport;            // byte 80. xy: the target's size in pixels; w: 1 see-through
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
};

struct VertexInput
{
    float3 position : LOC0;
    int id : LOC1;
    float4 color : LOC2;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float4 color : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    bool see_through = viewport.w > 0.5;
    float3 world = see_through ? input.position : overlay_pull(input.position, view_eye, view_forward, view_depth.x);
    float4 clip = mul(projection, float4(world, 1.0));
    output.position = see_through && clip.z <= clip.w ? overlay_see_through(clip) : clip;
    output.color = input.color;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    return float4(input.color.rgb, overlay_fade(input.color.a, view_depth));
}
