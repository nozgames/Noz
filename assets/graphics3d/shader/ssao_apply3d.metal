//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D's debug view, the Metal twin of ssao_apply3d.hlsl.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 apply_depth;     // byte 80: xy: z_w = x / (z - y); zw: the occlusion's size
    float4 apply_mode;      // x: 1 the occlusion, 2 the depths; y: its texels a pixel of the scene
};

struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    return output;
}

static float to_distance(constant Globals& G, float z)
{
    return G.apply_depth.x / max(z - G.apply_depth.y, 1.0e-7);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<float> ao_texture [[texture(1)]],
                        depth2d<float> ao_depth [[texture(2)]],
                        depth2d<float> occ_depth [[texture(3)]])
{
    constant Globals& G = globals;
    uint2 pixel = uint2(clamp(int2(input.position.xy * G.apply_mode.y), int2(0, 0), int2(G.apply_depth.zw) - 1));
    if (G.apply_mode.x > 1.5)
    {
        float z = ao_depth.read(pixel);
        float band = z <= 0.000001 ? 0.0 : fract(to_distance(G, z));
        float zo = occ_depth.read(pixel);
        return zo > 0.000001 ? float4(0.5 + 0.5 * fract(to_distance(G, zo)), 0.0, 0.0, 1.0) : float4(band, band, band, 1.0);
    }
    float2 ao = ao_texture.read(pixel).rg;
    return ao.y > 0.5 ? float4(0.75, 0.8, 1.0, 1.0) : float4(ao.x, ao.x, ao.x, 1.0);
}
