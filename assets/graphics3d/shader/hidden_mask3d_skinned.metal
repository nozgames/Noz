//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  hidden_mask3d for skinned meshes, the Metal twin of hidden_mask3d_skinned.hlsl: the vertices
//  moved by the joint palette row their visible draw used.

#include "../../engine/shader/noz.metali"
#include "hidden3d.metali"

struct Globals
{
    float4x4 projection;        // the draw's model folded in
    float time;
    packed_float3 globals_pad;
    float4x4 model;             // byte 80
    float4 eye;                 // xyz: the camera; w: the height of the ground the thing stands on
    float4 margin;              // x: m, y: m per m of distance, z: the ground's slack (m), w: unused
    float4 thing;               // x: the id (1..255); y: joint palette row
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    int4 joints [[attribute(5)]];   // the joint in each one's lowest byte (SkinnedVertex3D)
    float4 weights [[attribute(6)]];
};

static float3 joint_position(texture2d<float> palette, int row, int joint, float weight, float4 p)
{
    if (weight <= 0.0)
        return float3(0.0, 0.0, 0.0);
    return weight * float3(
        dot(palette.read(uint2(joint * 3 + 0, row)), p),
        dot(palette.read(uint2(joint * 3 + 1, row)), p),
        dot(palette.read(uint2(joint * 3 + 2, row)), p));
}

vertex HiddenVarying vs_main(VertexInput input [[stage_in]],
                             constant Globals& globals [[buffer(0)]],
                             texture2d<float> joint_palette [[texture(1)]])
{
    int row = int(globals.thing.y);
    float4 p = float4(input.position, 1.0);
    float3 position = joint_position(joint_palette, row, input.joints.x & 255, input.weights.x, p);
    position += joint_position(joint_palette, row, input.joints.y & 255, input.weights.y, p);
    position += joint_position(joint_palette, row, input.joints.z & 255, input.weights.z, p);
    position += joint_position(joint_palette, row, input.joints.w & 255, input.weights.w, p);
    return hidden_vertex(position, globals.projection, globals.model);
}

fragment uint fs_main(HiddenVarying input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return hidden_texel(input, globals.eye, globals.margin, globals.thing.x);
}
