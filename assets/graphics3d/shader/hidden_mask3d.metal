//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mask of a hidden outline, a static mesh: the Metal twin of hidden_mask3d.hlsl.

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
};

vertex HiddenVarying vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return hidden_vertex(input.position, globals.projection, globals.model);
}

fragment uint fs_main(HiddenVarying input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return hidden_texel(input, globals.eye, globals.margin, globals.thing.x);
}
