//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Separable, depth-aware SSAO blur (Metal twin of ssao_blur.hlsl).

#include "../../engine/shader/noz.metali"

struct SsaoBlurParams
{
    float4x4 inverse_projection;
    float4 tuning;
};

// The mesh is MeshVertex; only what is read is declared.
struct VertexInput
{
    float2 position [[attribute(0)]];
    float2 uv [[attribute(1)]];
    float4 color [[attribute(3)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
    float4 mode;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    output.mode = input.color;
    return output;
}

static float depth_at(depth2d<float> scene_depth, float2 uv)
{
    float2 size = float2(scene_depth.get_width(), scene_depth.get_height());
    int2 max_pixel = int2(size) - 1;
    int2 pixel = clamp(int2(uv * size), int2(0, 0), max_pixel);
    return scene_depth.read(uint2(pixel));
}

static float view_depth(constant SsaoBlurParams& P, float2 uv, float depth)
{
    float4 clip = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, depth, 1.0);
    float4 view = P.inverse_projection * clip;
    return -(view.z / max(abs(view.w), 0.000001));
}

static float gaussian_weight(int offset)
{
    int distance = abs(offset);
    if (distance == 1) return 56.0;
    if (distance == 2) return 28.0;
    if (distance == 3) return 8.0;
    return 1.0;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant SsaoBlurParams& ssao_blur_params [[buffer(2)]],
                        texture2d<float> source [[texture(1)]],
                        sampler source_sampler [[sampler(2)]],
                        depth2d<float> scene_depth [[texture(3)]])
{
    constant SsaoBlurParams& P = ssao_blur_params;
    float4 center = source.sample(source_sampler, input.uv, level(0));
    float center_depth = depth_at(scene_depth, input.uv);

    if (center_depth <= 0.000001)     // the sky (reversed-Z: far is 0)
        return float4(1.0, 1.0, 1.0, 1.0);

    float2 texture_size = float2(source.get_width(), source.get_height());
    float center_view_depth = view_depth(P, input.uv, center_depth);
    float radius = P.tuning.x;
    float projected_radius_pixels = min(
        P.tuning.y * radius * texture_size.x / max(center_view_depth, 0.001),
        P.tuning.z * radius * texture_size.y / max(center_view_depth, 0.001));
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
            float sample_depth = depth_at(scene_depth, sample_uv);
            if (sample_depth > 0.000001)
            {
                float4 sample_value = source.sample(source_sampler, sample_uv, level(0));
                float delta = abs(view_depth(P, sample_uv, sample_depth) - center_view_depth);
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
