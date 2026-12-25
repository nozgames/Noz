//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  hidden_mask3d for skinned meshes (SkinnedVertex3D): the vertices moved by the joint palette
//  row their visible draw used (Shapes3D.SkinnedMesh, as lit3d_skinned.hlsl reads it), so the
//  mask is the body as drawn this frame. Draw parameters are HiddenMask3DParams.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(joint_palette, 1)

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

HiddenVarying vs_main(VertexInput input)
{
    int row = (int)thing.y;
    float4 p = float4(input.position, 1.0);
    float3 position = joint_position(row, input.joints.x & 255, input.weights.x, p);
    position += joint_position(row, input.joints.y & 255, input.weights.y, p);
    position += joint_position(row, input.joints.z & 255, input.weights.z, p);
    position += joint_position(row, input.joints.w & 255, input.weights.w, p);
    return hidden_vertex(position, projection, model);
}

uint fs_main(HiddenVarying input) : SV_Target
{
    return hidden_texel(input, eye, margin, thing.x);
}
