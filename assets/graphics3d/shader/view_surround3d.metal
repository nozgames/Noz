//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The world round a scope, softened: the Metal twin of view_surround3d.hlsl (the small picture
//  blurred, then laid over the scene through a cubic B-spline, clear of the glass).

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 surround;    // xy: the source's texel; z: 0 blur, 1 onto the scene; w: blur: the taps' spacing (texels), onto the scene: the alpha
    float4 mask;        // xy: the glass's centre (pixels of the scene); z: its radius (pixels); w: the depth drawn at
    float4 edge;        // x: the softening starts at this share of the glass's radius, y: is whole from this share
};

struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, globals.mask.w, 1.0);
    output.uv = float2(input.position.x * 0.5 + 0.5, 0.5 - input.position.y * 0.5);
    return output;
}

static float3 tap(float2 uv, float x, float y, float2 step, texture2d<float> source, sampler source_sampler)
{
    return source.sample(source_sampler, uv + float2(x, y) * step, level(0.0)).rgb;
}

static float3 smooth_at(float2 uv, float2 texel, texture2d<float> source, sampler source_sampler)
{
    float2 p = uv / texel - 0.5;
    float2 i = floor(p);
    float2 f = p - i;
    float2 f2 = f * f, f3 = f2 * f;
    float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
    float2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    float2 w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0;
    float2 w3 = f3 / 6.0;
    float2 g0 = w0 + w1, g1 = w2 + w3;
    float2 h0 = (i - 0.5 + w1 / g0) * texel;
    float2 h1 = (i + 1.5 + w3 / g1) * texel;
    float3 a = source.sample(source_sampler, float2(h0.x, h0.y), level(0.0)).rgb;
    float3 b = source.sample(source_sampler, float2(h1.x, h0.y), level(0.0)).rgb;
    float3 c = source.sample(source_sampler, float2(h0.x, h1.y), level(0.0)).rgb;
    float3 e = source.sample(source_sampler, float2(h1.x, h1.y), level(0.0)).rgb;
    return g0.y * (g0.x * a + g1.x * b) + g1.y * (g0.x * c + g1.x * e);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<float> source [[texture(1)]],
                        sampler source_sampler [[sampler(2)]])
{
    float2 uv = input.uv;
    float4 surround = globals.surround;
    if (surround.z < 0.5)
    {
        float2 s = surround.xy * surround.w;
        float3 c = tap(uv, 0, 0, s, source, source_sampler) * 0.125;
        c += (tap(uv, -1, -1, s, source, source_sampler) + tap(uv, 1, -1, s, source, source_sampler) + tap(uv, -1, 1, s, source, source_sampler) + tap(uv, 1, 1, s, source, source_sampler)) * 0.125;
        c += (tap(uv, -2, -2, s, source, source_sampler) + tap(uv, 2, -2, s, source, source_sampler) + tap(uv, -2, 2, s, source, source_sampler) + tap(uv, 2, 2, s, source, source_sampler)) * 0.03125;
        c += (tap(uv, 0, -2, s, source, source_sampler) + tap(uv, -2, 0, s, source, source_sampler) + tap(uv, 2, 0, s, source, source_sampler) + tap(uv, 0, 2, s, source, source_sampler)) * 0.0625;
        return float4(c, 1.0);
    }
    float4 mask = globals.mask;
    float out_of_glass = smoothstep(globals.edge.x * mask.z, globals.edge.y * mask.z, length(input.position.xy - mask.xy));
    return float4(smooth_at(uv, surround.xy, source, source_sampler), saturate(surround.w * out_of_glass));
}
