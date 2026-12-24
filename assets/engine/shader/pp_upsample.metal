//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Post-process: 9-tap tent upsample + blend with mip at target resolution
//  (Metal twin of pp_upsample.hlsl)

#include "noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
};

// The mesh is MeshVertex; only what is read is declared.
struct VertexInput
{
    float2 position [[attribute(0)]];
    float2 uv [[attribute(1)]];
    float4 color [[attribute(3)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
    float4 color;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 0.0, 1.0);
    output.uv = input.uv;
    output.color = input.color;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> source [[texture(1)]],
                        sampler source_sampler [[sampler(2)]],
                        texture2d<float> mip_texture [[texture(5)]],
                        sampler mip_sampler [[sampler(6)]])
{
    // color.g = texel_w, color.b = texel_h
    float2 t = float2(input.color.g, input.color.b);
    float2 uv = input.uv;
    texture2d<float> src = source;
    sampler s = source_sampler;

    float4 result = src.sample(s, uv + float2(-1.0, -1.0) * t) * 1.0;
    result += src.sample(s, uv + float2( 0.0, -1.0) * t) * 2.0;
    result += src.sample(s, uv + float2( 1.0, -1.0) * t) * 1.0;
    result += src.sample(s, uv + float2(-1.0,  0.0) * t) * 2.0;
    result += src.sample(s, uv) * 4.0;
    result += src.sample(s, uv + float2( 1.0,  0.0) * t) * 2.0;
    result += src.sample(s, uv + float2(-1.0,  1.0) * t) * 1.0;
    result += src.sample(s, uv + float2( 0.0,  1.0) * t) * 2.0;
    result += src.sample(s, uv + float2( 1.0,  1.0) * t) * 1.0;
    result /= 16.0;

    float4 mip = mip_texture.sample(mip_sampler, uv);
    return result + mip;
}
