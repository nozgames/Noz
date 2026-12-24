//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Depth-only, stylized SSAO (Metal twin of ssao.hlsl). View-space normals are reconstructed
//  from neighboring depth samples so the scene does not need a normal target.

#include "../../engine/shader/noz.metali"

struct SsaoParams
{
    float4x4 inverse_projection;
    float4 projection_scale;
    float4 tuning;
};

// The mesh is MeshVertex; only what is read is declared.
struct VertexInput
{
    float2 position [[attribute(0)]];
    float2 uv [[attribute(1)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    // Fullscreen pass: UVs define clip space independently of the scene's
    // projection or the resolution of preceding render targets.
    output.position = float4(input.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    output.uv = input.uv;
    return output;
}

static float2 depth_size(depth2d<float> scene_depth)
{
    return float2(scene_depth.get_width(), scene_depth.get_height());
}

static float depth_at(depth2d<float> scene_depth, float2 uv)
{
    float2 size = depth_size(scene_depth);
    int2 max_pixel = int2(size) - 1;
    int2 pixel = clamp(int2(uv * size), int2(0, 0), max_pixel);
    return scene_depth.read(uint2(pixel));
}

static float3 view_position(depth2d<float> scene_depth, constant SsaoParams& P, float2 uv)
{
    float depth = depth_at(scene_depth, uv);
    float4 clip = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, depth, 1.0);
    float4 view = P.inverse_projection * clip;
    return view.xyz / max(abs(view.w), 0.000001);
}

static float3 reconstructed_normal(depth2d<float> scene_depth, constant SsaoParams& P, float2 uv, float3 center)
{
    float2 texel = 8.0 / depth_size(scene_depth);
    float3 left = view_position(scene_depth, P, uv - float2(texel.x, 0.0));
    float3 right = view_position(scene_depth, P, uv + float2(texel.x, 0.0));
    float3 up = view_position(scene_depth, P, uv - float2(0.0, texel.y));
    float3 down = view_position(scene_depth, P, uv + float2(0.0, texel.y));

    float3 dx_forward = right - center;
    float3 dx_backward = center - left;
    float3 dy_forward = up - center;
    float3 dy_backward = center - down;
    float3 dx = abs(dx_forward.z) < abs(dx_backward.z) ? dx_forward : dx_backward;
    float3 dy = abs(dy_forward.z) < abs(dy_backward.z) ? dy_forward : dy_backward;

    float3 normal = normalize(cross(dx, dy));
    if (dot(normal, -center) < 0.0)
        normal = -normal;
    return normal;
}

static uint hash_u32(uint value)
{
    uint x = value;
    x = (x ^ 61u) ^ (x >> 16u);
    x = x + (x << 3u);
    x = x ^ (x >> 4u);
    x = x * 0x27d4eb2du;
    return x ^ (x >> 15u);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant SsaoParams& ssao_params [[buffer(2)]],
                        texture2d<float> source [[texture(1)]],
                        sampler source_sampler [[sampler(2)]],
                        depth2d<float> scene_depth [[texture(3)]])
{
    constant SsaoParams& P = ssao_params;
    float4 color = source.sample(source_sampler, input.uv);
    float center_depth = depth_at(scene_depth, input.uv);
    if (center_depth <= 0.000001)     // the sky (reversed-Z: far is 0)
        return float4(color.rgb, 1.0);

    float3 center = view_position(scene_depth, P, input.uv);
    float3 normal = reconstructed_normal(scene_depth, P, input.uv, center);
    float radius = P.tuning.x;
    float strength = P.tuning.y;
    float bias = P.tuning.z;
    float max_darkening = P.tuning.w;
    float surface_thickness = P.projection_scale.z;
    float noise_floor = P.projection_scale.w;

    float occlusion = 0.0;
    float2 projected_radius = P.projection_scale.xy * radius / max(-center.z, 0.001);
    uint2 pixel = uint2(input.position.xy);
    uint random_bits = hash_u32(pixel.x ^ hash_u32(pixel.y));
    float rotation = float(random_bits & 0x00ffffffu) * (6.2831853 / 16777216.0);
    for (uint i = 0u; i < 32u; i++)
    {
        float sample_index = float(i) + 0.5;
        float disk_radius = sqrt(sample_index / 32.0);
        float angle = rotation + sample_index * 2.39996323;
        float2 disk_offset = float2(cos(angle), sin(angle)) * disk_radius;
        float2 sample_uv = input.uv + disk_offset * projected_radius;

        if (all(sample_uv > 0.0) && all(sample_uv < 1.0))
        {
            float3 sample_position = view_position(scene_depth, P, sample_uv);
            float3 delta = sample_position - center;
            float distance_to_sample = length(delta);
            if (distance_to_sample > 0.0001 && distance_to_sample < radius)
            {
                float elevation = dot(normal, delta) - surface_thickness;
                float facing = max(elevation / distance_to_sample - bias, 0.0);
                float range_weight = 1.0 - smoothstep(radius * 0.1, radius, distance_to_sample);
                occlusion += facing * range_weight;
            }
        }
    }

    float raw_occlusion = (occlusion / 32.0) * strength;
    float stable_occlusion = max(raw_occlusion - noise_floor, 0.0);
    float ao = 1.0 - min(stable_occlusion, max_darkening);
    return float4(ao, ao, ao, 1.0);
}
