//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level sky (Sky3D.cs): a full-screen triangle drawn first, without depth, colored by
//  the view direction: a zenith / horizon / ground gradient, a sun disc with a glow, haze
//  toward the horizon in the fog's color (so distant fogged geometry meets the sky), stylized
//  cumulus (thresholded billowed noise on a flattened dome, bigger toward the horizon, lit on
//  the side toward the sun and the zenith, shaded at the base), then the environment's grade. Colors and sun come from the environment constants
//  (lighting3d.hlsli); the draw parameters hold the camera's inverse view-projection.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)

#include "../../engine/shader/lighting3d.hlsli"

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 inverse_view_projection;   // byte 80
};

// MeshVertex3D's layout (the mesh is a Sky3D triangle); only the position is used.
struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float4 color : LOC4;
    float emission : LOC14;
    float4 uv12 : LOC15;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 ndc : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.ndc = input.position.xy;
    return output;
}

float hash21(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float value_noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = hash21(i);
    float b = hash21(i + float2(1.0, 0.0));
    float c = hash21(i + float2(0.0, 1.0));
    float d = hash21(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float2 hash22(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

// Cellular noise: distance to the nearest of one jittered point per cell (F1), and the vector
// from that point to p. 1 - F1 is a field of round bumps: cumulus lobes.
float worley(float2 p, out float2 delta)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float best = 8.0;
    delta = float2(0.0, 0.0);
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
    {
        float2 g = float2(x, y);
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

// Cumulus: a low-frequency body says where the clusters are; two octaves of round lobes give
// the cauliflower edge once thresholded. lobe: the big lobe's offset from its center (for the
// per-lobe shading). Remapped to about 0..1 so coverage reads as a sky fraction.
float cloud_density(float2 p, out float2 lobe)
{
    const float2x2 turn = float2x2(0.8, -0.6, 0.6, 0.8);
    float body = value_noise(p * 0.32) * 0.65 + value_noise(mul(turn, p) * 0.7 + 31.7) * 0.35;
    float2 d2;
    float puff1 = 1.0 - worley(p * 0.9, lobe);
    float puff2 = 1.0 - worley(mul(turn, p) * 2.1 + 17.3, d2);
    float raw = body * 0.6 + puff1 * 0.28 + puff2 * 0.12;
    return saturate(0.5 + (raw - 0.52) * 2.6);
}

// The cloud layer's coordinates for a view direction: a flattened dome (c keeps the horizon
// from squashing clouds into streaks); the coverage (apply_clouds) rather than the scale
// makes the clusters gather into banks low in the sky (ch1_arena_1, ch1_mood_1).
float2 cloud_uv(float3 dir)
{
    const float c = 0.32;
    float2 uv = dir.xz / (max(dir.y, 0.0) + c);
    // Only a gentle falloff: a strong one compresses the layer radially and stretches the
    // clouds into vertical tongues.
    float grow = lerp(0.8, 1.0, smoothstep(0.0, 0.6, dir.y));
    return uv * grow * (2.6 / env_cloud_shade.w);
}

// Clouds over the sky color. Shape: density over a coverage threshold with a narrow smoothstep
// (defined edges, a soft rim). Light, in the layer's plane toward the sun's spot on it and
// toward the zenith (the uv origin, so tops light and bases shade): each round lobe is shaded
// like a ball on the side facing the light, and a second density sample offset toward the
// light darkens where the cloud thickens ahead (the lavender base). Coverage grows toward the
// horizon: clear sky between clusters overhead, banks gathering low.
float3 apply_clouds(float3 sky, float3 dir)
{
    float coverage = env_cloud_color.w;
    if (coverage <= 0.0 || dir.y <= -0.02)
        return sky;
    float2 drift = float2(env_camera.w * 0.004, env_camera.w * 0.0015);
    float2 uv = cloud_uv(dir) + drift;
    float2 lobe;
    float n = cloud_density(uv, lobe);
    float low = 1.0 - smoothstep(0.0, 0.5, dir.y);
    float threshold = 1.0 - coverage * (0.85 + 0.3 * low);
    float mask = smoothstep(threshold, threshold + 0.04, n) * smoothstep(-0.02, 0.05, dir.y);
    if (mask <= 0.0)
        return sky;

    float3 to_sun = -env_sun_direction.xyz;
    float2 sun_uv = cloud_uv(normalize(float3(to_sun.x, max(to_sun.y, 0.05), to_sun.z))) + drift;
    float2 a = sun_uv - uv;
    float2 b = -(uv - drift);
    float2 l = (length(a) > 1e-3 ? normalize(a) : float2(0.0, 0.0)) * 0.5 + (length(b) > 1e-3 ? normalize(b) : float2(0.0, 0.0)) * 0.5;
    l = length(l) > 1e-4 ? normalize(l) : float2(0.0, 1.0);
    float2 unused;
    float ahead = cloud_density(uv + l * 0.35, unused);
    float ball = dot(lobe / 0.75, mul(float2x2(0.9, 0.0, 0.0, 1.1), l));      // -1 shaded side .. 1 lit side
    float lit = saturate(0.5 + ball * 0.55 - (ahead - n) * 1.6);
    lit = smoothstep(0.1, 0.9, lit);
    float rim = 1.0 - smoothstep(0.0, 0.12, n - threshold);                      // 1 at the cloud's edge

    // Sunlit color: gold near the sun, pink-peach (cloud_color) away from it; shade:
    // cloud_shade (lavender), lifted toward the horizon haze low down.
    float near_sun = pow(saturate(dot(dir, to_sun)), 4.0);
    float3 lit_color = lerp(env_cloud_color.rgb, saturate(env_sun_color.rgb * 0.8 + 0.12), near_sun * 0.5);
    float3 shade = lerp(env_cloud_shade.rgb, env_sky_horizon.rgb, low * 0.2);
    float3 color = lerp(shade, lit_color, saturate(lit + near_sun * 0.3));
    color = lerp(color, lit_color * 1.06, rim * lit * 0.5);
    return lerp(sky, color, mask * 0.97);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    // Reversed-Z: depth 0 is the far plane.
    float4 far_point = mul(inverse_view_projection, float4(input.ndc, 0.0, 1.0));
    float3 dir = normalize(far_point.xyz / far_point.w - env_camera.xyz);

    float y = dir.y;
    float3 to_sun = -env_sun_direction.xyz;
    float3 sky;
    if (y >= 0.0)
    {
        // Horizon -> a light clear blue -> the zenith, so the gradient never passes through
        // the grey-teal a straight peach-to-blue blend gives. Away from the sun the horizon
        // cools toward that light blue; toward the sun it stays warm.
        float3 mid = lerp(env_sky_zenith.rgb, float3(1.0, 1.0, 1.0), 0.38);
        // Sky mid desaturation: a muted grey-lilac mid sky instead of a clear light blue.
        float mid_luma = dot(mid, float3(0.2126, 0.7152, 0.0722));
        mid = lerp(mid, mid_luma * float3(0.92, 0.97, 1.10), env_sky_look.x);
        float2 flat_dir = dir.xz;
        float2 flat_sun = to_sun.xz;
        float facing = (length(flat_dir) > 1e-4 && length(flat_sun) > 1e-4)
            ? dot(normalize(flat_dir), normalize(flat_sun)) * 0.5 + 0.5 : 0.5;
        float3 horizon = lerp(lerp(env_sky_horizon.rgb, mid, 0.18), env_sky_horizon.rgb, smoothstep(0.1, 0.9, facing));
        float t = pow(saturate(y), env_ambient_up.w);
        sky = t < 0.3 ? lerp(horizon, mid, smoothstep(0.0, 0.3, t))
                      : lerp(mid, env_sky_zenith.rgb, smoothstep(0.3, 1.0, t));
        // A night's: straight from the one to the other.
        sky = lerp(sky, lerp(env_sky_horizon.rgb, env_sky_zenith.rgb, smoothstep(0.0, 1.0, t)), env_sky_look.w);
        // A wide warm wash on the sun's side of the sky.
        float wash = pow(saturate(dot(dir, to_sun) * 0.5 + 0.5), 5.0) * (1.0 - t * 0.6);
        sky = lerp(sky, saturate(env_sky_horizon.rgb * 0.6 + env_sun_color.rgb * 0.45), wash * env_sky_zenith.w * 0.6);
    }
    else
        sky = lerp(env_sky_horizon.rgb, env_sky_ground.rgb, saturate(-y * 6.0));
    // The last light of the day, along the horizon on one side of the sky: highest in its middle, gone a quarter turn to
    // both sides, and the ground takes none.
    if (any(env_sky_low.rgb > 0.0) && length(dir.xz) > 1e-4)
    {
        float side = smoothstep(0.0, 1.0, dot(normalize(dir.xz), env_low_from()));
        float high = env_sky_low_look.x * lerp(0.45, 1.0, side);
        float share = side * (1.0 - smoothstep(0.2 * high, high, y)) * saturate(1.0 + y * 8.0);
        // By way of the horizon's own colour: straight from a dark blue to a warm tone would pass through grey.
        sky = lerp(sky, lerp(env_sky_horizon.rgb * 1.25, env_sky_low.rgb, share), smoothstep(0.0, 0.7, share));
    }

    sky = apply_clouds(sky, dir);

    // Haze: the fog's color hugs the horizon, more where the fog is thicker.
    float haze_strength = saturate(env_fog_color.w * 60.0 + env_fog.y * 4.0);
    if (env_sun_color.w > 0.5)
    {
        float haze = exp(-abs(y) * 9.0) * haze_strength;
        sky = lerp(sky, env_fog_tint(dir), haze);
    }

    // Sun: a soft-edged disc and a wide glow around it.
    float d = dot(dir, -env_sun_direction.xyz);
    float edge = max(1.0 - env_ambient_down.w, 1e-5);
    float disc = smoothstep(env_ambient_down.w - edge * 0.3, env_ambient_down.w + edge * 0.3, d);
    float3 sun_rgb = saturate(env_sun_color.rgb);
    sky += sun_rgb * (pow(saturate(d), 12.0) * env_sky_zenith.w * 0.45 + pow(saturate(d), 96.0) * env_sky_zenith.w);
    sky = lerp(sky, lerp(float3(1.25, 1.18, 1.0), saturate(sun_rgb * 1.1 + 0.15), env_sky_look.y), disc);

    // Half a step of grain, so that a dark gradient has no bands.
    float3 graded = env_grade_color(sky) + (hash21(input.position.xy) - 0.5) * (env_sky_low_look.z / 255.0);
    return float4(graded, 1.0);
}
