//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D's debug view (Ssao3D.cs, `Debug` / `DebugDepth`), drawn over the scene with no blend.
//  The occlusion itself is not laid over the scene: the lit shaders read it and scale only the
//  ambient by it (lighting3d.hlsli env_ssao). Mode 1: the occlusion in grey (an occluder's own
//  open pixels tinted blue). Mode 2: the depth of every draw in bands a metre wide, the
//  occluders' in red over it.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(ao_texture, 1)
NOZ_TEXTURE_DEPTH(ao_depth, 2)
NOZ_TEXTURE_DEPTH(occ_depth, 3)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 apply_depth;     // byte 80: xy: z_w = x / (z - y); zw: the occlusion's size
    float4 apply_mode;      // x: 1 the occlusion, 2 the depths; y: its texels a pixel of the scene
};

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

struct VertexOutput
{
    float4 position : SV_Position;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    return output;
}

float to_distance(float z)
{
    return apply_depth.x / max(z - apply_depth.y, 1.0e-7);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 pixel = clamp(int2(input.position.xy * apply_mode.y), int2(0, 0), int2(apply_depth.zw) - 1);
    if (apply_mode.x > 1.5)
    {
        float z = ao_depth().Load(int3(pixel, 0));
        float band = z <= 0.000001 ? 0.0 : frac(to_distance(z));
        float zo = occ_depth().Load(int3(pixel, 0));
        return zo > 0.000001 ? float4(0.5 + 0.5 * frac(to_distance(zo)), 0.0, 0.0, 1.0) : float4(band, band, band, 1.0);
    }
    float2 ao = ao_texture().Load(int3(pixel, 0)).rg;
    return ao.y > 0.5 ? float4(0.75, 0.8, 1.0, 1.0) : float4(ao.x, ao.x, ao.x, 1.0);
}
