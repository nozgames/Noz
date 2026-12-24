//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

#include "noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D_ARRAY(texture_array, 1)
NOZ_SAMPLER(texture_sampler, 2)
NOZ_TEXTURE2D(bone_texture, 3)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
};

NOZ_BONE_TRANSFORM(bone_texture)

struct VertexInput
{
    float2 position : LOC0;
    float2 uv : LOC1;
    float2 normal : LOC2;
    float4 color : LOC3;
    int bone : LOC4;
    int atlas : LOC5;
    int frame_count : LOC6;
    float frame_width : LOC7;
    float frame_rate : LOC8;
    float frame_time : LOC9;
    float4 overlay_color : LOC10;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : TEXCOORD1;
    nointerpolation int atlas : TEXCOORD2;
    nointerpolation float4 overlay_color : TEXCOORD3;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;

    float2 pos = input.position;
    if (input.bone != 0)
        pos = noz_bone_transform(input.bone, input.position);

    float2 uv = input.uv;
    if (input.frame_count > 1)
    {
        float animTime = time - input.frame_time;
        float totalFrames = (float)input.frame_count;
        float currentFrame = floor(fmod(animTime * input.frame_rate, totalFrames));
        uv.x += currentFrame * input.frame_width;
    }

    output.position = mul(projection, float4(pos, 0.0, 1.0));
    output.uv = uv;
    output.color = input.color;
    output.atlas = input.atlas;
    output.overlay_color = input.overlay_color;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float4 natural = texture_array().Sample(texture_sampler(), float3(input.uv, input.atlas)) * input.color;
    return float4(lerp(natural.rgb, input.overlay_color.rgb, input.overlay_color.a), natural.a);
}
