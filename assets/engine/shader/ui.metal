//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  UI shader - Rounded rectangle with per-corner radius support and texture sampling
//  (Metal twin of ui.hlsl)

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
    float2 rect_size [[attribute(2)]];
    float4 color [[attribute(3)]];
    float border_width [[attribute(4)]];
    float4 border_color [[attribute(5)]];
    float4 corner_radii [[attribute(6)]];  // TL, TR, BL, BR
    float4 overlay_color [[attribute(7)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
    float4 color;
    float2 rect_size [[flat]];
    float border_width [[flat]];
    float4 border_color [[flat]];
    float4 corner_radii [[flat]];
    float4 overlay_color [[flat]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 0.0, 1.0);
    output.uv = input.uv;
    output.color = input.color;
    output.rect_size = input.rect_size;
    output.border_width = input.border_width;
    output.border_color = input.border_color;
    output.corner_radii = input.corner_radii;
    output.overlay_color = input.overlay_color;
    return output;
}

// Branchless rounded rect SDF with per-corner radii (x=TL, y=TR, z=BL, w=BR)
static float sdf_rounded_rect(float2 p, float2 size, float4 radii)
{
    float2 half_size = size * 0.5;
    float is_right = step(half_size.x, p.x);
    float is_bottom = step(half_size.y, p.y);
    float r = mix(
        mix(radii.x, radii.y, is_right),
        mix(radii.z, radii.w, is_right),
        is_bottom);

    float2 q = abs(p - half_size) - half_size + r;
    return length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - r;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> ui_texture [[texture(1)]],
                        sampler ui_sampler [[sampler(2)]])
{
    float4 tex_color = ui_texture.sample(ui_sampler, input.uv);

    float2 p = input.uv * input.rect_size;
    float dist = sdf_rounded_rect(p, input.rect_size, input.corner_radii);
    float edge = fwidth(dist);

    float alpha = 1.0 - smoothstep(-0.5 * edge, 0.5 * edge, dist);

    float border_blend = smoothstep(-0.5 * edge, 0.5 * edge, dist + input.border_width);
    float has_border = step(0.001, input.border_width) * step(0.001, input.border_color.a);
    float4 natural = input.color * tex_color;
    float4 base_color = float4(mix(natural.rgb, input.overlay_color.rgb, input.overlay_color.a), natural.a);
    float4 final_color = mix(base_color, input.border_color, border_blend * has_border);

    float out_alpha = final_color.a * alpha;
    if (out_alpha < 0.001)
        discard_fragment();

    return float4(final_color.rgb, out_alpha);
}
