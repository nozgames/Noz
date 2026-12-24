//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level sky (Sky3D.cs), the Metal twin of sky3d.hlsl: a full-screen triangle drawn first,
//  without depth, colored by the view direction (gradient, sun, haze, cumulus, grade).
//
//  HLSL's float2x2(a, b, c, d) is the rows (a, b), (c, d) and Metal's the columns, so HLSL's
//  mul(m, v) with such a matrix is v * m here.

#include "../../engine/shader/lighting3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4x4 inverse_view_projection;   // byte 80
};

// MeshVertex3D's layout (the mesh is a Sky3D triangle); only the position is used.
struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 ndc;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.ndc = input.position.xy;
    return output;
}

static float hash21(float2 p)
{
    float3 p3 = fract(float3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

static float value_noise(float2 p)
{
    float2 i = floor(p);
    float2 f = fract(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = hash21(i);
    float b = hash21(i + float2(1.0, 0.0));
    float c = hash21(i + float2(0.0, 1.0));
    float d = hash21(i + float2(1.0, 1.0));
    return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

static float2 hash22(float2 p)
{
    float3 p3 = fract(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.xx + p3.yz) * p3.zy);
}

// Cellular noise: distance to the nearest of one jittered point per cell (F1), and the vector
// from that point to p.
static float worley(float2 p, thread float2& delta)
{
    float2 i = floor(p);
    float2 f = fract(p);
    float best = 8.0;
    delta = float2(0.0, 0.0);
    for (int y = -1; y <= 1; y++)
    for (int x = -1; x <= 1; x++)
    {
        float2 g = float2(float(x), float(y));
        float2 o = g + 0.15 + 0.7 * hash22(i + g) - f;
        float d = dot(o, o);
        if (d < best)
        {
            best = d;
            delta = -o;
        }
    }
    return sqrt(best);
}

static float cloud_density(float2 p, thread float2& lobe)
{
    const float2x2 turn = float2x2(0.8, -0.6, 0.6, 0.8);
    float body = value_noise(p * 0.32) * 0.65 + value_noise(p * turn * 0.7 + 31.7) * 0.35;
    float2 d2;
    float puff1 = 1.0 - worley(p * 0.9, lobe);
    float puff2 = 1.0 - worley(p * turn * 2.1 + 17.3, d2);
    float raw = body * 0.6 + puff1 * 0.28 + puff2 * 0.12;
    return saturate(0.5 + (raw - 0.52) * 2.6);
}

static float2 cloud_uv(constant Environment& E, float3 dir)
{
    const float c = 0.32;
    float2 uv = dir.xz / (max(dir.y, 0.0) + c);
    float grow = mix(0.8, 1.0, smoothstep(0.0, 0.6, dir.y));
    return uv * grow * (2.6 / E.env_cloud_shade.w);
}

static float3 apply_clouds(constant Environment& E, float3 sky, float3 dir)
{
    float coverage = E.env_cloud_color.w;
    if (coverage <= 0.0 || dir.y <= -0.02)
        return sky;
    float2 drift = float2(E.env_camera.w * 0.004, E.env_camera.w * 0.0015);
    float2 uv = cloud_uv(E, dir) + drift;
    float2 lobe;
    float n = cloud_density(uv, lobe);
    float low = 1.0 - smoothstep(0.0, 0.5, dir.y);
    float threshold = 1.0 - coverage * (0.85 + 0.3 * low);
    float mask = smoothstep(threshold, threshold + 0.04, n) * smoothstep(-0.02, 0.05, dir.y);
    if (mask <= 0.0)
        return sky;

    float3 to_sun = -E.env_sun_direction.xyz;
    float2 sun_uv = cloud_uv(E, normalize(float3(to_sun.x, max(to_sun.y, 0.05), to_sun.z))) + drift;
    float2 a = sun_uv - uv;
    float2 b = -(uv - drift);
    float2 l = (length(a) > 1e-3 ? normalize(a) : float2(0.0, 0.0)) * 0.5 + (length(b) > 1e-3 ? normalize(b) : float2(0.0, 0.0)) * 0.5;
    l = length(l) > 1e-4 ? normalize(l) : float2(0.0, 1.0);
    float2 unused;
    float ahead = cloud_density(uv + l * 0.35, unused);
    float ball = dot(lobe / 0.75, l * float2x2(0.9, 0.0, 0.0, 1.1));      // -1 shaded side .. 1 lit side
    float lit = saturate(0.5 + ball * 0.55 - (ahead - n) * 1.6);
    lit = smoothstep(0.1, 0.9, lit);
    float rim = 1.0 - smoothstep(0.0, 0.12, n - threshold);                      // 1 at the cloud's edge

    float near_sun = pow(saturate(dot(dir, to_sun)), 4.0);
    float3 lit_color = mix(E.env_cloud_color.rgb, saturate(E.env_sun_color.rgb * 0.8 + 0.12), near_sun * 0.5);
    float3 shade = mix(E.env_cloud_shade.rgb, E.env_sky_horizon.rgb, low * 0.2);
    float3 color = mix(shade, lit_color, saturate(lit + near_sun * 0.3));
    color = mix(color, lit_color * 1.06, rim * lit * 0.5);
    return mix(sky, color, mask * 0.97);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        constant Environment& environment [[buffer(2)]])
{
    constant Environment& E = environment;
    // Reversed-Z: depth 0 is the far plane.
    float4 far_point = globals.inverse_view_projection * float4(input.ndc, 0.0, 1.0);
    float3 dir = normalize(far_point.xyz / far_point.w - E.env_camera.xyz);

    float y = dir.y;
    float3 to_sun = -E.env_sun_direction.xyz;
    float3 sky;
    if (y >= 0.0)
    {
        float3 mid = mix(E.env_sky_zenith.rgb, float3(1.0, 1.0, 1.0), 0.38);
        float mid_luma = dot(mid, float3(0.2126, 0.7152, 0.0722));
        mid = mix(mid, mid_luma * float3(0.92, 0.97, 1.10), E.env_sky_look.x);
        float2 flat_dir = dir.xz;
        float2 flat_sun = to_sun.xz;
        float facing = (length(flat_dir) > 1e-4 && length(flat_sun) > 1e-4)
            ? dot(normalize(flat_dir), normalize(flat_sun)) * 0.5 + 0.5 : 0.5;
        float3 horizon = mix(mix(E.env_sky_horizon.rgb, mid, 0.18), E.env_sky_horizon.rgb, smoothstep(0.1, 0.9, facing));
        float t = pow(saturate(y), E.env_ambient_up.w);
        sky = t < 0.3 ? mix(horizon, mid, smoothstep(0.0, 0.3, t))
                      : mix(mid, E.env_sky_zenith.rgb, smoothstep(0.3, 1.0, t));
        sky = mix(sky, mix(E.env_sky_horizon.rgb, E.env_sky_zenith.rgb, smoothstep(0.0, 1.0, t)), E.env_sky_look.w);
        float wash = pow(saturate(dot(dir, to_sun) * 0.5 + 0.5), 5.0) * (1.0 - t * 0.6);
        sky = mix(sky, saturate(E.env_sky_horizon.rgb * 0.6 + E.env_sun_color.rgb * 0.45), wash * E.env_sky_zenith.w * 0.6);
    }
    else
        sky = mix(E.env_sky_horizon.rgb, E.env_sky_ground.rgb, saturate(-y * 6.0));
    if (any(E.env_sky_low.rgb > 0.0) && length(dir.xz) > 1e-4)
    {
        float side = smoothstep(0.0, 1.0, dot(normalize(dir.xz), env_low_from(E)));
        float high = E.env_sky_low_look.x * mix(0.45, 1.0, side);
        float share = side * (1.0 - smoothstep(0.2 * high, high, y)) * saturate(1.0 + y * 8.0);
        sky = mix(sky, mix(E.env_sky_horizon.rgb * 1.25, E.env_sky_low.rgb, share), smoothstep(0.0, 0.7, share));
    }

    sky = apply_clouds(E, sky, dir);

    float haze_strength = saturate(E.env_fog_color.w * 60.0 + E.env_fog.y * 4.0);
    if (E.env_sun_color.w > 0.5)
    {
        float haze = exp(-abs(y) * 9.0) * haze_strength;
        sky = mix(sky, env_fog_tint(E, dir), haze);
    }

    float d = dot(dir, -E.env_sun_direction.xyz);
    float edge = max(1.0 - E.env_ambient_down.w, 1e-5);
    float disc = smoothstep(E.env_ambient_down.w - edge * 0.3, E.env_ambient_down.w + edge * 0.3, d);
    float3 sun_rgb = saturate(E.env_sun_color.rgb);
    sky += sun_rgb * (pow(saturate(d), 12.0) * E.env_sky_zenith.w * 0.45 + pow(saturate(d), 96.0) * E.env_sky_zenith.w);
    sky = mix(sky, mix(float3(1.25, 1.18, 1.0), saturate(sun_rgb * 1.1 + 0.15), E.env_sky_look.y), disc);

    float3 graded = env_grade_color(E, sky) + (hash21(input.position.xy) - 0.5) * (E.env_sky_low_look.z / 255.0);
    return float4(graded, 1.0);
}
