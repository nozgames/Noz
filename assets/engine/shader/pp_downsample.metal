//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Post-process: 13-tap downsample (Jimenez 2014)
//  Optional brightness threshold on first pass via vertex color.r
//  (Metal twin of pp_downsample.hlsl)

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

// Threshold each tap before averaging: a small bright insert must not disappear
// just because it shares a downsample footprint with a dark lantern frame.
static float4 bloom_sample(texture2d<float> source, sampler source_sampler, float2 uv, float threshold)
{
    float4 sample_color = source.sample(source_sampler, uv);
    if (threshold <= 0.0)
        return sample_color;
    float3 color = max(sample_color.rgb, float3(0, 0, 0));
    // Peak channel treats blue/rose emitters like warm ones.
    float brightness = max(color.r, max(color.g, color.b));
    float knee = max(threshold * 0.25, 0.0001);
    float soft = clamp(brightness - threshold + knee, 0.0, 2.0 * knee);
    float excess = max(brightness - threshold, soft * soft / (4.0 * knee));
    return float4(color * (excess / max(brightness, 0.0001)), sample_color.a);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> source [[texture(1)]],
                        sampler source_sampler [[sampler(2)]])
{
    // color.r = threshold (0 = no threshold), color.g = texel_w, color.b = texel_h
    float2 t = float2(input.color.g, input.color.b);
    float2 uv = input.uv;
    float th = input.color.r;

    float4 a = bloom_sample(source, source_sampler, uv + float2(-1.0, -1.0) * t, th);
    float4 b = bloom_sample(source, source_sampler, uv + float2( 1.0, -1.0) * t, th);
    float4 c = bloom_sample(source, source_sampler, uv + float2(-1.0,  1.0) * t, th);
    float4 d = bloom_sample(source, source_sampler, uv + float2( 1.0,  1.0) * t, th);

    float4 e = bloom_sample(source, source_sampler, uv + float2(-2.0, -2.0) * t, th);
    float4 f = bloom_sample(source, source_sampler, uv + float2( 0.0, -2.0) * t, th);
    float4 g = bloom_sample(source, source_sampler, uv + float2( 2.0, -2.0) * t, th);

    float4 h = bloom_sample(source, source_sampler, uv + float2(-2.0,  0.0) * t, th);
    float4 i = bloom_sample(source, source_sampler, uv, th);
    float4 j = bloom_sample(source, source_sampler, uv + float2( 2.0,  0.0) * t, th);

    float4 k = bloom_sample(source, source_sampler, uv + float2(-2.0,  2.0) * t, th);
    float4 l = bloom_sample(source, source_sampler, uv + float2( 0.0,  2.0) * t, th);
    float4 m = bloom_sample(source, source_sampler, uv + float2( 2.0,  2.0) * t, th);

    float4 color = (a + b + c + d) * 0.125;
    color += (e + g + k + m) * 0.03125;
    color += (f + h + j + l) * 0.0625;
    color += i * 0.125;
    return color;
}
