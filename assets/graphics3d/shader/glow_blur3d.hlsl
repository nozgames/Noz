//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The glow's blur (Glow3D.cs): a picture halved (13 taps in overlapping boxes: a point that moves
//  by less than a texel doesn't flicker), widened by a tent and added to the next finer one, and at
//  last laid over the scene.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(source, 1)
NOZ_SAMPLER(source_sampler, 2)
NOZ_TEXTURE2D(add_texture, 3)
NOZ_SAMPLER(add_sampler, 4)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 blur;        // byte 80: xy: the source's texel, z: 0 halve, 1 widen and add, 2 onto the scene (source widened already), w: strength (1: how much of add_texture)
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
    float2 uv : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.uv = float2(input.position.x * 0.5 + 0.5, 0.5 - input.position.y * 0.5);
    return output;
}

float3 tap(float2 uv, float x, float y)
{
    return source().SampleLevel(source_sampler(), uv + float2(x, y) * blur.xy, 0.0).rgb;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float2 uv = input.uv;
    if (blur.z < 0.5)
    {
        float3 c = tap(uv, 0, 0) * 0.125;
        c += (tap(uv, -1, -1) + tap(uv, 1, -1) + tap(uv, -1, 1) + tap(uv, 1, 1)) * 0.125;
        c += (tap(uv, -2, -2) + tap(uv, 2, -2) + tap(uv, -2, 2) + tap(uv, 2, 2)) * 0.03125;
        c += (tap(uv, 0, -2) + tap(uv, -2, 0) + tap(uv, 2, 0) + tap(uv, 0, 2)) * 0.0625;
        return float4(c, 1.0);
    }
    if (blur.z > 1.5)       // every pixel of the picture: the tent is in source already
    {
        float3 light = tap(uv, 0, 0) * blur.w;
        if (max(light.r, max(light.g, light.b)) <= 0.0)     // most of the picture: nothing to add
            discard;
        // Keep the interior's colour. Fade the mask in over the lit side of the softened edge.
        float3 own = add_texture().SampleLevel(add_sampler(), uv, 0.0).rgb;
        float there = max(own.r, max(own.g, own.b));
        // A large light (a portal filling the view) rolls off instead of flooding the picture.
        light /= 1.0 + 0.9 * max(light.r, max(light.g, light.b));
        return float4(light * (1.0 - 0.8 * there), 1.0);
    }
    float3 sum = tap(uv, 0, 0) * 4.0;
    sum += (tap(uv, 0, -1) + tap(uv, -1, 0) + tap(uv, 1, 0) + tap(uv, 0, 1)) * 2.0;
    sum += tap(uv, -1, -1) + tap(uv, 1, -1) + tap(uv, -1, 1) + tap(uv, 1, 1);
    sum /= 16.0;
    return float4(sum + add_texture().SampleLevel(add_sampler(), uv, 0.0).rgb * blur.w, 1.0);
}
