//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mask of a hidden outline (HiddenOutline3D.cs): a static mesh (MeshVertex3D) into an
//  R32UInt target with its own depth, each pixel the thing's id and how near the scene has to
//  be to count as in front of it (hidden3d.hlsli). Draw parameters are HiddenMask3DParams; the
//  skinned twin is hidden_mask3d_skinned.hlsl.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;        // the draw's model folded in
    float time;
    float3 globals_pad;
    float4x4 model;             // byte 80
    float4 eye;                 // xyz: the camera; w: the height of the ground the thing stands on
    float4 margin;              // x: m, y: m per m of distance, z: the ground's slack (m), w: unused
    float4 thing;               // x: the id (1..255); y: joint palette row
};

#include "hidden3d.hlsli"

// MeshVertex3D's whole layout (the pipeline matches it); only the position is read.
struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float4 color : LOC4;
    float emission : LOC14;
    float4 uv12 : LOC15;
};

HiddenVarying vs_main(VertexInput input)
{
    return hidden_vertex(input.position, projection, model);
}

uint fs_main(HiddenVarying input) : SV_Target
{
    return hidden_texel(input, eye, margin, thing.x);
}
