//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which thing a pixel is (Ids3D.cs, tooling): a static mesh (MeshVertex3D) into an R32UInt
//  target with its own depth, each pixel the draw's id in the top 8 bits and in the low 24 its
//  number, or the triangle's. Draw parameters are Ids3D.IdParams; the skinned twin is
//  id_mask3d_skinned.hlsl, the Metal twin id_mask3d.metal.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;        // the draw's model folded in
    float time;
    float3 globals_pad;
    float4 thing;               // byte 80. x: the id; y: joint palette row; z: the draw; w: 1 the triangle instead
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

float4 vs_main(VertexInput input) : SV_Position
{
    return mul(projection, float4(input.position, 1.0));
}

uint fs_main(float4 position : SV_Position, uint triangle_id : SV_PrimitiveID) : SV_Target
{
    uint n = thing.w > 0.5 ? triangle_id : (uint)thing.z;
    return ((uint)thing.x << 24) | (n & 0xFFFFFFu);
}
