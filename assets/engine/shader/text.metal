//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  MSDF text shader with per-vertex outline support (Metal twin of text.hlsl)

#include "noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
};

struct VertexInput
{
    float2 position [[attribute(0)]];
    float2 uv [[attribute(1)]];
    float4 color [[attribute(2)]];
    float4 outline_color [[attribute(3)]];
    float outline_width [[attribute(4)]];
    float outline_softness [[attribute(5)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
    float4 color;
    float4 outline_color;
    float outline_width;
    float outline_softness;
};

static float median(float r, float g, float b)
{
    return max(min(r, g), min(max(r, g), b));
}

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 0.0, 1.0);
    output.uv = input.uv;
    output.color = input.color;
    output.outline_color = input.outline_color;
    output.outline_width = input.outline_width;
    output.outline_softness = input.outline_softness;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> font_texture [[texture(1)]],
                        sampler font_sampler [[sampler(2)]])
{
    float4 msd = font_texture.sample(font_sampler, input.uv);
    float dist = median(msd.r, msd.g, msd.b);

    float dx = dfdx(dist);
    float dy = dfdy(dist);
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

        color = mix(input.outline_color, input.color, textAlpha);
        alpha = outlineAlpha;
    }

    return float4(color.rgb, color.a * alpha);
}
