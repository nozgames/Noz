//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Post-process: bloom composite (additive blend of bloom onto original)
//  (Metal twin of pp_composite.hlsl)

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
    float intensity;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 0.0, 1.0);
    output.uv = input.uv;
    output.intensity = input.color.r;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> bloom_texture [[texture(1)]],
                        sampler bloom_sampler [[sampler(2)]],
                        texture2d<float> original_texture [[texture(5)]],
                        sampler original_sampler [[sampler(6)]])
{
    float4 original = original_texture.sample(original_sampler, input.uv);
    float4 bloom = bloom_texture.sample(bloom_sampler, input.uv);
    return float4(original.rgb + bloom.rgb * input.intensity, original.a);
}
