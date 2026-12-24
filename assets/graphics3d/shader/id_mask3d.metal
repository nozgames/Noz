//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which thing a pixel is, a static mesh: the Metal twin of id_mask3d.hlsl.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;        // the draw's model folded in
    float time;
    packed_float3 globals_pad;
    float4 thing;               // byte 80. x: the id; y: joint palette row; z: the draw; w: 1 the triangle instead
};

struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct IdVarying
{
    float4 position [[position]];
};

vertex IdVarying vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    IdVarying output;
    output.position = globals.projection * float4(input.position, 1.0);
    return output;
}

fragment uint fs_main(IdVarying input [[stage_in]], uint triangle_id [[primitive_id]], constant Globals& globals [[buffer(0)]])
{
    uint n = globals.thing.w > 0.5 ? triangle_id : uint(globals.thing.z);
    return (uint(globals.thing.x) << 24) | (n & 0xFFFFFFu);
}
