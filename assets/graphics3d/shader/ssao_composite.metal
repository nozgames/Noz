//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Full-resolution SSAO composite (Metal twin of ssao_composite.hlsl).

#include "../../engine/shader/noz.metali"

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
    float debug_view;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    output.debug_view = input.color.r;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> ao_texture [[texture(1)]],
                        sampler ao_sampler [[sampler(2)]],
                        texture2d<float> scene_texture [[texture(3)]],
                        sampler scene_sampler [[sampler(4)]])
{
    float ao = ao_texture.sample(ao_sampler, input.uv).r;
    float4 scene = scene_texture.sample(scene_sampler, input.uv);
    if (input.debug_view > 0.5)
        return float4(ao, ao, ao, 1.0);
    return float4(scene.rgb * ao, scene.a);
}
