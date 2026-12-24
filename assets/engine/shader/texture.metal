//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Simple texture shader - Texture2D, no texture array (Metal twin of texture.hlsl)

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
    float2 normal [[attribute(2)]];
    float4 color [[attribute(3)]];
    int bone [[attribute(4)]];
    int atlas [[attribute(5)]];
    int frame_count [[attribute(6)]];
    float frame_width [[attribute(7)]];
    float frame_rate [[attribute(8)]];
    float frame_time [[attribute(9)]];
    float4 overlay_color [[attribute(10)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
    float4 color;
    float4 overlay_color [[flat]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]],
                            constant Globals& globals [[buffer(0)]],
                            texture2d<float> bone_texture [[texture(3)]])
{
    VertexOutput output;

    float2 pos = input.position;
    if (input.bone != 0)
        pos = noz_bone_transform(bone_texture, input.bone, input.position);

    output.position = globals.projection * float4(pos, 0.0, 1.0);
    output.uv = input.uv;
    output.color = input.color;
    output.overlay_color = input.overlay_color;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        texture2d<float> texture0 [[texture(1)]],
                        sampler sampler0 [[sampler(2)]])
{
    float4 natural = texture0.sample(sampler0, input.uv) * input.color;
    return float4(mix(natural.rgb, input.overlay_color.rgb, input.overlay_color.a), natural.a);
}
