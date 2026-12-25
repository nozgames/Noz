//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D's occlusion, the Metal twin of ssao3d.hlsl: the occluders' depth (characters, corpses,
//  kegs) darkens what every draw's depth shows round them; the level never occludes itself.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 ao_projection;   // byte 80: x: P11, y: P22, zw: a depth z is at the distance z_w = x / (z - y)
    float4 ao_tuning;       // x: radius (m), y: strength, z: bias, w: max darkening
    float4 ao_options;      // x: samples, y: thickness (m), zw: the depths' size
    float4 ao_fade;         // x, y: full from x to y metres from the eye, z, w: none past w
    float4 ao_mode;         // x: 1 = an occluder's own pixels get it too
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    float2 uv0 [[attribute(3)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 range [[flat]];          // metres from the eye: what lies outside it no occluder reaches
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.range = input.uv0;
    return output;
}

// The view-space point at a pixel of a depth (looking down -z); w: 0 where nothing was drawn.
static float4 point_at(constant Globals& G, float z, int2 pixel, int2 size)
{
    if (z <= 0.000001)
        return float4(0.0, 0.0, -1.0e6, 0.0);
    float d = G.ao_projection.z / max(z - G.ao_projection.w, 1.0e-7);
    float2 ndc = float2((pixel.x + 0.5) / size.x * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / size.y * 2.0);
    return float4(ndc.x * d / G.ao_projection.x, ndc.y * d / G.ao_projection.y, -d, 1.0);
}

static float4 depth_point(constant Globals& G, depth2d<float> depth, int2 pixel)
{
    int2 size = int2(G.ao_options.zw);
    pixel = clamp(pixel, int2(0, 0), size - 1);
    return point_at(G, depth.read(uint2(pixel)), pixel, size);
}

// What a pixel shows: the nearer of what occludes and all else.
static float4 surface_point(constant Globals& G, depth2d<float> ao_depth, depth2d<float> occ_depth, int2 pixel)
{
    int2 size = int2(G.ao_options.zw);
    pixel = clamp(pixel, int2(0, 0), size - 1);
    return point_at(G, max(ao_depth.read(uint2(pixel)), occ_depth.read(uint2(pixel))), pixel, size);
}

static float bayer4(uint2 p)
{
    uint x = p.x & 3u;
    uint y = p.y & 3u;
    uint xy = x ^ y;
    return float(((xy & 1u) << 3) | ((y & 1u) << 2) | (((xy >> 1) & 1u) << 1) | ((y >> 1) & 1u));
}

static float3 nearer(float3 c, float3 a, float3 b)
{
    float3 da = c - a;
    float3 db = b - c;
    return abs(da.z) < abs(db.z) ? da : db;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        depth2d<float> ao_depth [[texture(1)]],
                        depth2d<float> occ_depth [[texture(2)]])
{
    constant Globals& G = globals;
    int2 pixel = int2(input.position.xy);
    float4 c = surface_point(G, ao_depth, occ_depth, pixel);
    if (c.w < 0.5)
        return float4(1.0, 0.0, 0.0, 1.0);
    float3 center = c.xyz;
    float d = -center.z;
    if (d < input.range.x || d > input.range.y)
        return float4(1.0, 0.0, 0.0, 1.0);

    // The pixel shows an occluder (its own depth is the occluders' here): none unless asked.
    float4 own = depth_point(G, occ_depth, pixel);
    if (G.ao_mode.x < 0.5 && own.w > 0.5 && -own.z <= d * 1.002 + 0.002)
        return float4(1.0, 1.0, 0.0, 1.0);

    float fade = smoothstep(G.ao_fade.x, G.ao_fade.y, d) * (1.0 - smoothstep(G.ao_fade.z, G.ao_fade.w, d));
    if (fade <= 0.0)
        return float4(1.0, 0.0, 0.0, 1.0);

    float3 dx = nearer(center, surface_point(G, ao_depth, occ_depth, pixel - int2(1, 0)).xyz, surface_point(G, ao_depth, occ_depth, pixel + int2(1, 0)).xyz);
    float3 dy = nearer(center, surface_point(G, ao_depth, occ_depth, pixel - int2(0, 1)).xyz, surface_point(G, ao_depth, occ_depth, pixel + int2(0, 1)).xyz);
    float3 normal = normalize(cross(dx, dy));
    if (dot(normal, -center) < 0.0)
        normal = -normal;

    float radius = G.ao_tuning.x;
    float bias = G.ao_tuning.z;
    float thickness = G.ao_options.y;
    int count = int(G.ao_options.x);
    float2 reach = float2(G.ao_projection.x, G.ao_projection.y) * radius / d * 0.5 * G.ao_options.zw;
    if (max(reach.x, reach.y) < 1.0)
        return float4(1.0, 0.0, 0.0, 1.0);
    reach *= min(1.0, G.ao_options.w / 12.0 / max(reach.y, 1.0));
    float noise = bayer4(uint2(pixel)) / 16.0 + 1.0 / 32.0;
    float turn = noise * 0.78539816;

    const int directions = 8;
    int steps = max(count / directions, 1);
    float jitter = bayer4(uint2(pixel) + uint2(1, 2)) / 16.0 + 1.0 / 32.0;
    float occlusion = 0.0;
    for (int dI = 0; dI < directions; dI++)
    {
        float angle = turn + float(dI) * 0.78539816;
        float2 dir = float2(cos(angle), -sin(angle));
        float best = 0.0;
        for (int sI = 0; sI < steps; sI++)
        {
            float k = (float(sI) + jitter) / float(steps);
            float2 offset = dir * max(k * reach, float2(float(sI + 1), float(sI + 1)));
            float4 s = depth_point(G, occ_depth, pixel + int2(round(offset)));
            if (s.w < 0.5)
                continue;
            float3 v = s.xyz - center;
            float len = length(v);
            if (len < 0.0001 || len > radius)
                continue;
            float rise = (dot(normal, v) - thickness) / len - bias;
            float fall = 1.0 - (len * len) / (radius * radius);
            best = max(best, rise * fall);
        }
        occlusion += best;
    }
    float ao = 1.0 - min(occlusion / float(directions) * G.ao_tuning.y, G.ao_tuning.w) * fade;
    return float4(ao, 0.0, 0.0, 1.0);
}
