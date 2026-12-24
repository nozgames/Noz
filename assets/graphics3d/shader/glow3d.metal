//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a surface gives to the glow's picture, the Metal twin of glow3d.hlsl.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 surface;     // byte 80: x: how far down the texture its colours lie (Shapes3D.Mesh's shift: a team's), y: how much of its light it gives (its glow)
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    float2 uv0 [[attribute(3)]];
    float4 color [[attribute(4)]];
    float emission [[attribute(14)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
    float4 color;
    float emission;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]],
                            constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 1.0);
    output.uv = input.uv0 + float2(0.0, globals.surface.x);
    output.color = input.color;
    output.emission = input.emission;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<float> base_color_texture [[texture(1)]],
                        sampler base_color_sampler [[sampler(2)]])
{
    if (input.emission <= 0.0)
        return float4(0.0, 0.0, 0.0, 1.0);
    float3 rgb = base_color_texture.sample(base_color_sampler, input.uv).rgb * input.color.rgb;
    float peak = max(rgb.r, max(rgb.g, rgb.b));
    rgb *= globals.surface.y * saturate(input.emission) * smoothstep(0.3, 0.8, peak);
    return float4(saturate(rgb), input.color.a);
}
