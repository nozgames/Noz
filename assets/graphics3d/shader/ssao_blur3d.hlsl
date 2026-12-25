//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D's blur (Ssao3D.cs): one direction at a time, a box four texels wide (five taps, the
//  outer two at half weight: whole 4x4 Bayer tiles of the occlusion's turn, so no pattern is
//  left), each tap weighed by how near its distance is to the plane through the centre along
//  that direction (the centre's own slope, from the nearer neighbour): a floor seen at a grazing
//  angle blurs along itself, an edge stays sharp. An occluder's own pixels (green, ssao3d) stay
//  open and are left out of their neighbours' sums, so the contact under a foot keeps its dark
//  right up to the boot and the boot gets none of it.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(ao_source, 1)
NOZ_TEXTURE_DEPTH(ao_depth, 2)
NOZ_TEXTURE_DEPTH(occ_depth, 3)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 blur_depth;      // byte 80: xy: z_w = x / (z - y); z: 1 = every pixel weighs its taps (Ssao3D.Everywhere)
    float4 blur_step;       // xy: the direction (texels), zw: the size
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
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    return output;
}

// What the pixel shows: the nearer of what occludes and all else.
float depth_at(int2 pixel)
{
    pixel = clamp(pixel, int2(0, 0), int2(blur_step.zw) - 1);
    return max(ao_depth().Load(int3(pixel, 0)), occ_depth().Load(int3(pixel, 0)));
}

float distance_at(int2 pixel)
{
    float z = depth_at(pixel);
    if (z <= 0.000001)
        return -1.0;
    return blur_depth.x / max(z - blur_depth.y, 1.0e-7);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 pixel = int2(input.position.xy);
    float2 center = ao_source().Load(int3(pixel, 0)).rg;
    float z = depth_at(pixel);
    if (center.y > 0.5)
        return float4(1.0, 1.0, z, 1.0);
    float d = distance_at(pixel);
    if (d <= 0.0)
        return float4(1.0, 0.0, 0.0, 1.0);

    int2 dir = int2(blur_step.xy);
    // Nothing taken here nor near by: open, whatever the taps would weigh.
    if (blur_depth.z < 0.5 && min(center.x, min(min(ao_source().Load(int3(clamp(pixel - dir, int2(0, 0), int2(blur_step.zw) - 1), 0)).r, ao_source().Load(int3(clamp(pixel + dir, int2(0, 0), int2(blur_step.zw) - 1), 0)).r), min(ao_source().Load(int3(clamp(pixel - dir * 2, int2(0, 0), int2(blur_step.zw) - 1), 0)).r, ao_source().Load(int3(clamp(pixel + dir * 2, int2(0, 0), int2(blur_step.zw) - 1), 0)).r))) >= 1.0)
        return float4(1.0, 0.0, z, 1.0);

    // The slope along the direction, a texel at a time, from the nearer side.
    float back = distance_at(pixel - dir);
    float ahead = distance_at(pixel + dir);
    float sa = back > 0.0 ? d - back : 1.0e6;
    float sb = ahead > 0.0 ? ahead - d : 1.0e6;
    float slope = abs(sa) < abs(sb) ? sa : sb;
    if (abs(slope) > 1.0e5) slope = 0.0;

    float sum = center.r;
    float weight = 1.0;
    for (int i = 1; i <= 2; i++)
    {
        for (int side = -1; side <= 1; side += 2)
        {
            int k = i * side;
            int2 p = pixel + dir * k;
            if (any(p < 0) || any(p >= int2(blur_step.zw)))
                continue;
            float ds = distance_at(p);
            if (ds <= 0.0)
                continue;
            float2 tap = ao_source().Load(int3(p, 0)).rg;
            if (tap.y > 0.5)
                continue;
            float expected = d + slope * float(k);
            float off = abs(ds - expected) / d;
            float w = (i == 2 ? 0.5 : 1.0) * saturate(1.0 - off / 0.04);
            sum += tap.x * w;
            weight += w;
        }
    }
    float ao = sum / weight;
    return float4(ao, 0.0, z, 1.0);
}
