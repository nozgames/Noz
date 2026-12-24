//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's meshes (SelectBuffer3D, Select3D.cs; View3D.DrawSelectMesh): MeshVertex3D
//  triangles moved by the draw's model matrix (folded into projection), writing their depth and
//  one id for the whole draw (an object's: the level editor's placed pieces), or 0 when the draw
//  only hides what is behind it. Draw parameters are SelectView3D, as select_face3d's.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 viewport;
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
    float4 select;              // x: the draw's id (its bits); y: 1 writes it, 0 writes 0
};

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

struct VertexOutput
{
    float4 position : SV_Position;
    nointerpolation uint id : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 1.0));
    output.id = select.y > 0.5 ? asuint(select.x) : 0u;
    return output;
}

uint fs_main(VertexOutput input) : SV_Target
{
    return input.id;
}
