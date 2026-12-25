//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  id_mask3d for skinned meshes, the Metal twin of id_mask3d_skinned.hlsl: the vertices
//  moved by the joint palette row their visible draw used.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;        // the draw's model folded in
    float time;
    packed_float3 globals_pad;
    float4 thing;               // byte 80. x: the id; y: joint palette row; z: the draw; w: unused
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    int4 joints [[attribute(5)]];   // the joint in each one's lowest byte (SkinnedVertex3D)
    float4 weights [[attribute(6)]];
};

struct IdVarying
{
    float4 position [[position]];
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

vertex IdVarying vs_main(VertexInput input [[stage_in]],
                             constant Globals& globals [[buffer(0)]],
                             texture2d<float> joint_palette [[texture(1)]])
{
    int row = int(globals.thing.y);
    float4 p = float4(input.position, 1.0);
    float3 position = joint_position(joint_palette, row, input.joints.x & 255, input.weights.x, p);
    position += joint_position(joint_palette, row, input.joints.y & 255, input.weights.y, p);
    position += joint_position(joint_palette, row, input.joints.z & 255, input.weights.z, p);
    position += joint_position(joint_palette, row, input.joints.w & 255, input.weights.w, p);
    IdVarying output;
    output.position = globals.projection * float4(position, 1.0);
    return output;
}

fragment uint fs_main(IdVarying input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return (uint(globals.thing.x) << 24) | (uint(globals.thing.z) & 0xFFFFFFu);
}
