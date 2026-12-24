//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's faces, the Metal twin of select_face3d.hlsl: depth written, the id base
//  plus the corner's id (or 0) into the integer target.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 viewport;
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
    float4 select;              // x: the id base (its bits); y: 1 writes ids, 0 writes 0
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    int id [[attribute(1)]];
    float4 color [[attribute(2)]];
};

struct VertexOutput
{
    float4 position [[position]];
    uint id [[flat]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    constant Globals& G = globals;
    VertexOutput output;
    output.position = G.projection * float4(input.position, 1.0);
    output.id = G.select.y > 0.5 ? as_type<uint>(G.select.x) + as_type<uint>(input.id) : 0u;
    return output;
}

fragment uint fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return input.id;
}
