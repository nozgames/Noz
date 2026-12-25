//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D's occlusion (Ssao3D.cs): how much of each pixel's open half-space within a radius is
//  taken by an occluder, a thing that moves (a character, a corpse, a keg) and is not in the
//  level's own baked occlusion. Two depths of the frame's opaque draws, drawn again at half the scene's
//  size (Ssao3D.HalfSize; or at its own): occ_depth the occluders, ao_depth all else. The nearer of the two is the
//  surface a pixel shows (its position and normal). The samples read occ_depth only, so the level never occludes itself: a
//  wall's corner or a step's edge stays as the level has it, and only the floor and the walls
//  round a foot, a body or a keg's base darken.
//
//  Drawn only over the tiles an occluder reaches, with the distances it does so at (Ssao3D.MarkTiles).
//
//  Normals come from the surface (the nearer side of each pixel, so a silhouette doesn't bend them);
//  eight directions turned per pixel (a 4x4 Bayer pattern, which the blur after it takes out),
//  each the highest rise along it; a sample farther than the radius counts for nothing. A pixel
//  that is itself an occluder's (its depth the same in both) gets none unless ao_mode.x (the
//  bodies receive too), and says so in green for the blur. Faded out near the eye and far away.
//
//  Out: r the light left (1 open), g 1 where the pixel is an occluder's that gets none.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE_DEPTH(ao_depth, 1)
NOZ_TEXTURE_DEPTH(occ_depth, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 ao_projection;   // byte 80: x: P11, y: P22, zw: a depth z is at the distance z_w = x / (z - y)
    float4 ao_tuning;       // x: radius (m), y: strength, z: bias, w: max darkening
    float4 ao_options;      // x: samples, y: thickness (m), zw: the depths' size
    float4 ao_fade;         // x, y: full from x to y metres from the eye (nothing nearer than x), z, w: none past w (full to z)
    float4 ao_mode;         // x: 1 = an occluder's own pixels get it too
};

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
    nointerpolation float2 range : TEXCOORD0;       // metres from the eye: what lies outside it no occluder reaches
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.range = input.uv0;
    return output;
}

// The view-space point at a pixel of a depth (looking down -z); w: 0 where nothing was drawn.
float4 point_at(float z, int2 pixel, int2 size)
{
    if (z <= 0.000001)
        return float4(0.0, 0.0, -1.0e6, 0.0);
    float d = ao_projection.z / max(z - ao_projection.w, 1.0e-7);
    float2 ndc = float2((pixel.x + 0.5) / size.x * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / size.y * 2.0);
    return float4(ndc.x * d / ao_projection.x, ndc.y * d / ao_projection.y, -d, 1.0);
}

float4 surface_at(int2 pixel)
{
    int2 size = int2(ao_options.zw);
    pixel = clamp(pixel, int2(0, 0), size - 1);
    return point_at(max(ao_depth().Load(int3(pixel, 0)), occ_depth().Load(int3(pixel, 0))), pixel, size);
}

float4 occluder_at(int2 pixel)
{
    int2 size = int2(ao_options.zw);
    pixel = clamp(pixel, int2(0, 0), size - 1);
    return point_at(occ_depth().Load(int3(pixel, 0)), pixel, size);
}

float bayer4(uint2 p)
{
    uint x = p.x & 3u;
    uint y = p.y & 3u;
    uint xy = x ^ y;
    return float(((xy & 1u) << 3) | ((y & 1u) << 2) | (((xy >> 1) & 1u) << 1) | ((y >> 1) & 1u));
}

float3 nearer(float3 c, float3 a, float3 b)
{
    // Of the two steps to either side, the one along the same surface (the smaller depth change).
    float3 da = c - a;
    float3 db = b - c;
    return abs(da.z) < abs(db.z) ? da : db;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 pixel = int2(input.position.xy);
    float4 c = surface_at(pixel);
    if (c.w < 0.5)
        return float4(1.0, 0.0, 0.0, 1.0);
    float3 center = c.xyz;
    float d = -center.z;
    if (d < input.range.x || d > input.range.y)
        return float4(1.0, 0.0, 0.0, 1.0);

    // The pixel shows an occluder (its own depth is the occluders' here): none unless asked.
    float4 own = occluder_at(pixel);
    if (ao_mode.x < 0.5 && own.w > 0.5 && -own.z <= d * 1.002 + 0.002)
        return float4(1.0, 1.0, 0.0, 1.0);

    float fade = smoothstep(ao_fade.x, ao_fade.y, d) * (1.0 - smoothstep(ao_fade.z, ao_fade.w, d));
    if (fade <= 0.0)
        return float4(1.0, 0.0, 0.0, 1.0);

    float3 dx = nearer(center, surface_at(pixel - int2(1, 0)).xyz, surface_at(pixel + int2(1, 0)).xyz);
    float3 dy = nearer(center, surface_at(pixel - int2(0, 1)).xyz, surface_at(pixel + int2(0, 1)).xyz);
    float3 normal = normalize(cross(dx, dy));
    if (dot(normal, -center) < 0.0)
        normal = -normal;

    float radius = ao_tuning.x;
    float bias = ao_tuning.z;
    float thickness = ao_options.y;
    int count = int(ao_options.x);
    // The radius on screen, in pixels.
    float2 reach = float2(ao_projection.x, ao_projection.y) * radius / d * 0.5 * ao_options.zw;
    if (max(reach.x, reach.y) < 1.0)
        return float4(1.0, 0.0, 0.0, 1.0);
    // Near the eye the radius would cover much of the screen in a few steps: at most a twelfth of
    // its height.
    reach *= min(1.0, ao_options.w / 12.0 / max(reach.y, 1.0));
    // A 4x4 Bayer pattern turns the directions and offsets the steps: the blur after it (a box
    // four texels wide each way) covers whole tiles, so the pattern leaves no mottle.
    float noise = bayer4(uint2(pixel)) / 16.0 + 1.0 / 32.0;
    float turn = noise * 0.78539816;     // the eighth of a turn between two directions

    // Horizon based: eight directions round the pixel, each walked outward; a direction counts the
    // highest rise of an occluder it meets (above the bias, faded to nothing at the radius). One
    // leg within reach in one direction is enough to darken, so a foot on the floor shows as contact.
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
            float4 s = occluder_at(pixel + int2(round(offset)));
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
    float ao = 1.0 - min(occlusion / float(directions) * ao_tuning.y, ao_tuning.w) * fade;
    return float4(ao, 0.0, 0.0, 1.0);
}
