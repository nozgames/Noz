//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  MSDF text shader with per-vertex outline support

#include "noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(font_texture, 1)
NOZ_SAMPLER(font_sampler, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
};

struct VertexInput
{
    float2 position : LOC0;
    float2 uv : LOC1;
    float4 color : LOC2;
    float4 outline_color : LOC3;
    float outline_width : LOC4;
    float outline_softness : LOC5;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : TEXCOORD1;
    float4 outline_color : TEXCOORD2;
    float outline_width : TEXCOORD3;
    float outline_softness : TEXCOORD4;
};

float median(float r, float g, float b)
{
    return max(min(r, g), min(max(r, g), b));
}

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 0.0, 1.0));
    output.uv = input.uv;
    output.color = input.color;
    output.outline_color = input.outline_color;
    output.outline_width = input.outline_width;
    output.outline_softness = input.outline_softness;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float4 msd = font_texture().Sample(font_sampler(), input.uv);
    float dist = median(msd.r, msd.g, msd.b);

    float dx = ddx(dist);
    float dy = ddy(dist);
    float edgeWidth = 0.7 * length(float2(dx, dy));

    float threshold = 0.49;
    float textAlpha = smoothstep(threshold - edgeWidth, threshold + edgeWidth, dist);

    float4 color = input.color;
    float alpha = textAlpha;

    if (input.outline_width > 0.0)
    {
        float softEdge = edgeWidth + input.outline_softness;
        float outlineThreshold = threshold - input.outline_width;
        float outlineAlpha = smoothstep(outlineThreshold - softEdge, outlineThreshold + softEdge, dist);

        color = lerp(input.outline_color, input.color, textAlpha);
        alpha = outlineAlpha;
    }

    return float4(color.rgb, color.a * alpha);
}
