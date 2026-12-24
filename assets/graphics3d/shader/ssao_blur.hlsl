//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Separable, depth-aware SSAO blur. AO is generated at half resolution and
//  filtered with a radius proportional to its projected world-space radius.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(source, 1)
NOZ_SAMPLER(source_sampler, 2)
NOZ_TEXTURE_DEPTH(scene_depth, 3)
NOZ_UNIFORM(ssao_blur_params, 4)

cbuffer ssao_blur_params : register(b2)
{
    float4x4 inverse_projection;
    float4 tuning;
};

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
    float4 mode : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    output.mode = input.color;
    return output;
}

float depth_at(float2 uv)
{
    uint w, h;
    scene_depth().GetDimensions(w, h);
    float2 size = float2(w, h);
    int2 max_pixel = int2(size) - 1;
    int2 pixel = clamp(int2(uv * size), int2(0, 0), max_pixel);
    return scene_depth().Load(int3(pixel, 0));
}

float view_depth(float2 uv, float depth)
{
    float4 clip = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, depth, 1.0);
    float4 view = mul(inverse_projection, clip);
    return -(view.z / max(abs(view.w), 0.000001));
}

float gaussian_weight(int offset)
{
    int distance = abs(offset);
    if (distance == 1) return 56.0;
    if (distance == 2) return 28.0;
    if (distance == 3) return 8.0;
    return 1.0;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float4 center = source().SampleLevel(source_sampler(), input.uv, 0);
    float center_depth = depth_at(input.uv);

    if (center_depth <= 0.000001)     // the sky (reversed-Z: far is 0)
        return float4(1.0, 1.0, 1.0, 1.0);

    uint sw, sh;
    source().GetDimensions(sw, sh);
    float2 texture_size = float2(sw, sh);
    float center_view_depth = view_depth(input.uv, center_depth);
    float radius = tuning.x;
    float projected_radius_pixels = min(
        tuning.y * radius * texture_size.x / max(center_view_depth, 0.001),
        tuning.z * radius * texture_size.y / max(center_view_depth, 0.001));
    float filter_step = clamp(projected_radius_pixels / 32.0, 1.0, 4.0);
    float2 texel_direction = input.mode.xy * filter_step / texture_size;

    // Nine-tap Gaussian weights [1 8 28 56 70 56 28 8 1], gated by
    // view-space depth so the wider filter cannot cross silhouettes.
    float ao_sum = center.r * 70.0;
    float weight_sum = 70.0;
    for (int i = -4; i <= 4; i++)
    {
        if (i == 0)
            continue;

        float2 sample_uv = input.uv + texel_direction * float(i);
        if (all(sample_uv > 0.0) && all(sample_uv < 1.0))
        {
            float sample_depth = depth_at(sample_uv);
            if (sample_depth > 0.000001)
            {
                // A single-mip target: an explicit level keeps the tap valid in divergent flow.
                float4 sample_value = source().SampleLevel(source_sampler(), sample_uv, 0);
                float delta = abs(view_depth(sample_uv, sample_depth) - center_view_depth);
                float depth_weight = 1.0 - smoothstep(radius * 0.02, radius * 0.20, delta);
                float spatial_weight = gaussian_weight(i);
                float weight = spatial_weight * depth_weight;
                ao_sum += sample_value.r * weight;
                weight_sum += weight;
            }
        }
    }

    float ao = ao_sum / max(weight_sum, 0.0001);
    return float4(ao, ao, ao, 1.0);
}
