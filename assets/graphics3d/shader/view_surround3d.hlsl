//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The world round a scope, softened (SceneView3D's surround: the frame's world drawn again,
//  small, with the scene's own camera). Two steps, a full-screen triangle each:
//    surround.z 0: the small picture (source) blurred into a second small target: 13 taps in
//                  overlapping boxes, surround.w texels apart;
//    surround.z 1: that, laid over the scene through a cubic B-spline (4 bilinear taps: smooth,
//                  no blocks from the small picture), at depth mask.w under a depth test the
//                  caller sets (SceneView3D.DrawSurround: only behind a view model drawn in front
//                  of that depth), its alpha surround.w, nothing within the glass (mask: a circle
//                  on the screen, pixels), full from edge.y of its radius out (from edge.x).
//  Unlit, no environment: the picture is already lit and graded.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(source, 1)
NOZ_SAMPLER(source_sampler, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 surround;    // xy: the source's texel; z: 0 blur, 1 onto the scene; w: blur: the taps' spacing (texels), onto the scene: the alpha
    float4 mask;        // xy: the glass's centre (pixels of the scene); z: its radius (pixels); w: the depth drawn at
    float4 edge;        // x: the softening starts at this share of the glass's radius, y: is whole from this share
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
    output.position = float4(input.position.xy, mask.w, 1.0);
    output.uv = float2(input.position.x * 0.5 + 0.5, 0.5 - input.position.y * 0.5);
    return output;
}

float3 tap(float2 uv, float x, float y)
{
    return source().SampleLevel(source_sampler(), uv + float2(x, y) * surround.xy * surround.w, 0.0).rgb;
}

float3 smooth_at(float2 uv)
{
    float2 p = uv / surround.xy - 0.5;
    float2 i = floor(p);
    float2 f = p - i;
    float2 f2 = f * f, f3 = f2 * f;
    float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
    float2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    float2 w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0;
    float2 w3 = f3 / 6.0;
    float2 g0 = w0 + w1, g1 = w2 + w3;
    float2 h0 = (i - 0.5 + w1 / g0) * surround.xy;
    float2 h1 = (i + 1.5 + w3 / g1) * surround.xy;
    float3 a = source().SampleLevel(source_sampler(), float2(h0.x, h0.y), 0.0).rgb;
    float3 b = source().SampleLevel(source_sampler(), float2(h1.x, h0.y), 0.0).rgb;
    float3 c = source().SampleLevel(source_sampler(), float2(h0.x, h1.y), 0.0).rgb;
    float3 e = source().SampleLevel(source_sampler(), float2(h1.x, h1.y), 0.0).rgb;
    return g0.y * (g0.x * a + g1.x * b) + g1.y * (g0.x * c + g1.x * e);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float2 uv = input.uv;
    if (surround.z < 0.5)
    {
        float3 c = tap(uv, 0, 0) * 0.125;
        c += (tap(uv, -1, -1) + tap(uv, 1, -1) + tap(uv, -1, 1) + tap(uv, 1, 1)) * 0.125;
        c += (tap(uv, -2, -2) + tap(uv, 2, -2) + tap(uv, -2, 2) + tap(uv, 2, 2)) * 0.03125;
        c += (tap(uv, 0, -2) + tap(uv, -2, 0) + tap(uv, 2, 0) + tap(uv, 0, 2)) * 0.0625;
        return float4(c, 1.0);
    }
    float out_of_glass = smoothstep(edge.x * mask.z, edge.y * mask.z, length(input.position.xy - mask.xy));
    return float4(smooth_at(uv), saturate(surround.w * out_of_glass));
}
