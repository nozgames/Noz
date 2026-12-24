//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's meshes, the Metal twin of select_mesh3d.hlsl: MeshVertex3D triangles by
//  the draw's projection (model folded in), depth written, the draw's id (or 0) into the
//  integer target.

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
    float4 select;              // x: the draw's id (its bits); y: 1 writes it, 0 writes 0
};

struct VertexInput
{
    float3 position [[attribute(0)]];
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
    output.id = G.select.y > 0.5 ? as_type<uint>(G.select.x) : 0u;
    return output;
}

fragment uint fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    return input.id;
}
