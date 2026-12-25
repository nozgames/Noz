//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  id_mask3d for skinned meshes (SkinnedVertex3D): the vertices moved by the joint palette row
//  their visible draw used (Shapes3D.SkinnedMesh, as lit3d_skinned.hlsl reads it), so the pixels
//  are the body's as drawn this frame. Draw parameters are Ids3D.IdParams.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(joint_palette, 1)

cbuffer globals : register(b0)
{
    float4x4 projection;        // the draw's model folded in
    float time;
    float3 globals_pad;
    float4 thing;               // byte 80. x: the id; y: joint palette row; z: the draw; w: unused
};

// SkinnedVertex3D's whole layout (the pipeline matches it).
struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float2 uv0 : LOC3;
    float4 color : LOC4;
    int4 joints : LOC5;         // the joint in each one's lowest byte (SkinnedVertex3D)
    float4 weights : LOC6;
};

float3 joint_position(int row, int joint, float weight, float4 p)
{
    if (weight <= 0.0)
        return float3(0.0, 0.0, 0.0);
    Texture2D<float4> palette = joint_palette();
    return weight * float3(
        dot(palette.Load(int3(joint * 3 + 0, row, 0)), p),
        dot(palette.Load(int3(joint * 3 + 1, row, 0)), p),
        dot(palette.Load(int3(joint * 3 + 2, row, 0)), p));
}

float4 vs_main(VertexInput input) : SV_Position
{
    int row = (int)thing.y;
    float4 p = float4(input.position, 1.0);
    float3 position = joint_position(row, input.joints.x & 255, input.weights.x, p);
    position += joint_position(row, input.joints.y & 255, input.weights.y, p);
    position += joint_position(row, input.joints.z & 255, input.weights.z, p);
    position += joint_position(row, input.joints.w & 255, input.weights.w, p);
    return mul(projection, float4(position, 1.0));
}

uint fs_main(float4 position : SV_Position) : SV_Target
{
    return ((uint)thing.x << 24) | ((uint)thing.z & 0xFFFFFFu);
}
