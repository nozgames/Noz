//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ssao3D's blur, the Metal twin of ssao_blur3d.hlsl.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 blur_depth;      // byte 80: xy: z_w = x / (z - y); z: 1 = every pixel weighs its taps (Ssao3D.Everywhere)
    float4 blur_step;       // xy: the direction (texels), zw: the size
};

struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    return output;
}

// What the pixel shows: the nearer of what occludes and all else.
static float depth_at(constant Globals& G, depth2d<float> ao_depth, depth2d<float> occ_depth, int2 pixel)
{
    pixel = clamp(pixel, int2(0, 0), int2(G.blur_step.zw) - 1);
    return max(ao_depth.read(uint2(pixel)), occ_depth.read(uint2(pixel)));
}

static float distance_at(constant Globals& G, depth2d<float> ao_depth, depth2d<float> occ_depth, int2 pixel)
{
    float z = depth_at(G, ao_depth, occ_depth, pixel);
    if (z <= 0.000001)
        return -1.0;
    return G.blur_depth.x / max(z - G.blur_depth.y, 1.0e-7);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<float> ao_source [[texture(1)]],
                        depth2d<float> ao_depth [[texture(2)]],
                        depth2d<float> occ_depth [[texture(3)]])
{
    constant Globals& G = globals;
    int2 pixel = int2(input.position.xy);
    int2 size = int2(G.blur_step.zw);
    float2 center = ao_source.read(uint2(clamp(pixel, int2(0, 0), size - 1))).rg;
    float z = depth_at(G, ao_depth, occ_depth, pixel);
    if (center.y > 0.5)
        return float4(1.0, 1.0, z, 1.0);
    float d = distance_at(G, ao_depth, occ_depth, pixel);
    if (d <= 0.0)
        return float4(1.0, 0.0, 0.0, 1.0);

    int2 dir = int2(G.blur_step.xy);
    // Nothing taken here nor near by: open, whatever the taps would weigh.
    if (G.blur_depth.z < 0.5 && min(center.x, min(min(ao_source.read(uint2(clamp(pixel - dir, int2(0, 0), size - 1))).r, ao_source.read(uint2(clamp(pixel + dir, int2(0, 0), size - 1))).r), min(ao_source.read(uint2(clamp(pixel - dir * 2, int2(0, 0), size - 1))).r, ao_source.read(uint2(clamp(pixel + dir * 2, int2(0, 0), size - 1))).r))) >= 1.0)
        return float4(1.0, 0.0, z, 1.0);

    float back = distance_at(G, ao_depth, occ_depth, pixel - dir);
    float ahead = distance_at(G, ao_depth, occ_depth, pixel + dir);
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
            if (any(p < 0) || any(p >= size))
                continue;
            float ds = distance_at(G, ao_depth, occ_depth, p);
            if (ds <= 0.0)
                continue;
            float2 tap = ao_source.read(uint2(p)).rg;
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
