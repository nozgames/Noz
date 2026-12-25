//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The glow's blur, the Metal twin of glow_blur3d.hlsl.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 blur;        // byte 80: xy: the source's texel, z: 0 halve, 1 widen and add, 2 onto the scene (source widened already), w: strength (1: how much of add_texture)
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

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.uv = float2(input.position.x * 0.5 + 0.5, 0.5 - input.position.y * 0.5);
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<float> source [[texture(1)]],
                        sampler source_sampler [[sampler(2)]],
                        texture2d<float> add_texture [[texture(3)]],
                        sampler add_sampler [[sampler(4)]])
{
    float2 uv = input.uv;
    float4 blur = globals.blur;
    auto tap = [&](float x, float y) { return source.sample(source_sampler, uv + float2(x, y) * blur.xy, level(0.0)).rgb; };
    if (blur.z < 0.5)
    {
        float3 c = tap(0, 0) * 0.125;
        c += (tap(-1, -1) + tap(1, -1) + tap(-1, 1) + tap(1, 1)) * 0.125;
        c += (tap(-2, -2) + tap(2, -2) + tap(-2, 2) + tap(2, 2)) * 0.03125;
        c += (tap(0, -2) + tap(-2, 0) + tap(2, 0) + tap(0, 2)) * 0.0625;
        return float4(c, 1.0);
    }
    if (blur.z > 1.5)       // every pixel of the picture: the tent is in source already
    {
        float3 light = tap(0, 0) * blur.w;
        if (max(light.r, max(light.g, light.b)) <= 0.0)     // most of the picture: nothing to add
        {
            discard_fragment();
            return float4(0.0);
        }
        // Keep the interior's colour. Fade the mask in over the lit side of the softened edge.
        float3 own = add_texture.sample(add_sampler, uv, level(0.0)).rgb;
        float there = max(own.r, max(own.g, own.b));
        // A large light (a portal filling the view) rolls off instead of flooding the picture.
        light /= 1.0 + 0.9 * max(light.r, max(light.g, light.b));
        return float4(light * (1.0 - 0.8 * there), 1.0);
    }
    float3 sum = tap(0, 0) * 4.0;
    sum += (tap(0, -1) + tap(-1, 0) + tap(1, 0) + tap(0, 1)) * 2.0;
    sum += tap(-1, -1) + tap(1, -1) + tap(-1, 1) + tap(1, 1);
    sum /= 16.0;
    return float4(sum + add_texture.sample(add_sampler, uv, level(0.0)).rgb * blur.w, 1.0);
}
