//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the sun's shadow map holds round each block of 8 x 8 of its texels (Shadows3D.Blocks.cs), so
//  that lighting3d.hlsli knows from one read that a pixel is wholly lit or wholly in shadow and
//  leaves its sixteen gathers. A texel stands for every 8 x 8 block of depths the filter can read
//  that starts in its own: the 16 x 16 texels from its first one on.
//
//  Least and greatest depth alone would not do: seen from the sun, open ground is a slope, whose
//  depths differ more over a block than the bias. So it is a plane through the depths and how far
//  they lie from it on either side. Any plane would give the same shadows; the better it fits, the
//  more often the short way out is taken.
//
//  Two passes, so that no depth is read more than once: first cells, each block's own 8 x 8 texels
//  alone, then four cells in one block. What moves is measured from the still cell's plane.
//
//  Out: xy: the plane's slope (depth a texel), z, w: the least and the greatest of the depths less the
//  plane, measured from the first texel; as lighting3d.hlsli compares them (0 near the sun).

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE_DEPTH(shadow_map, 1)        // the cascades', the fixed map or, over that, what moves
NOZ_SAMPLER(shadow_sampler, 2)
NOZ_TEXTURE2D(cells, 3)                 // what moves: the fixed map's cells; joining: this frame's

#define BLOCK 8
#define GATHERS 4

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 source;      // byte 80: xy: 1 / the map's size; z: its height; w: 0 a map's cells, 1 the still cells and what moves, 2 blocks of cells
    uint4 live[4];      // lighting3d.hlsli env_shadow_live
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

bool live_cell(uint tile, uint2 cell)
{
    uint bit = cell.y * 16u + cell.x;
    return ((live[(tile < 2u ? 0u : 2u) + (bit >> 7)][(bit >> 5) & 3u] >> (bit & 31u)) & 1u) != 0u;
}

// Whether anything that moves was drawn near a cell's texels: the cells of env_shadow_live they touch. The
// tiles are where ShadowSceneFit.TileOrigin puts them.
bool moving_at(int2 first)
{
    int height = int(source.z);
    int half_height = height / 2;
    uint tile = first.x < height ? 0u : first.y < half_height ? 1u : 2u;
    int2 in_tile = first - (tile == 0u ? int2(0, 0) : int2(height, tile == 1u ? 0 : half_height));
    int side = tile == 0u ? height : half_height;
    float scale = 15.999 / float(side);
    uint2 a = uint2(float2(in_tile) * scale);
    uint2 b = uint2(float2(min(in_tile + BLOCK, int2(side, side))) * scale);
    return live_cell(tile, a) || live_cell(tile, uint2(b.x, a.y)) || live_cell(tile, uint2(a.x, b.y)) || live_cell(tile, b);
}

// Four cells as one block: the plane through their middles and their own slopes, and each cell's distances
// from it. Two planes differ by a plane, so the most they do over a cell is at its corners.
float4 block_of(Texture2D<float4> from, int2 first, int2 size)
{
    if (any(first + 1 >= size))
        return float4(0.0, 0.0, -1.0e9, 1.0e9);     // the map's edge: unknown, so it is filtered
    float4 c[4];
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        int2 at = first + int2(i & 1, i >> 1);
        c[i] = from.Load(int3(at, 0));
    }
    float4 middle;
    [unroll]
    for (int k = 0; k < 4; k++)
        middle[k] = 0.5 * (c[k].z + c[k].w) + 3.5 * (c[k].x + c[k].y);
    // The least squares' weights: of the 21.25 a place lies from the middle (squared) 16 are between the cells.
    float2 slope = 0.753 / 16.0 * float2(middle.y + middle.w - middle.x - middle.z, middle.z + middle.w - middle.x - middle.y)
                 + 0.247 / 4.0 * (c[0].xy + c[1].xy + c[2].xy + c[3].xy);
    float least = 1.0e9;
    float greatest = -1.0e9;
    [unroll]
    for (int j = 0; j < 4; j++)
    {
        float2 rise = (c[j].xy - slope) * 7.0;
        float start = dot(slope, float2(float(j & 1), float(j >> 1)) * 8.0);
        least = min(least, c[j].z - start + min(rise.x, 0.0) + min(rise.y, 0.0));
        greatest = max(greatest, c[j].w - start + max(rise.x, 0.0) + max(rise.y, 0.0));
    }
    return float4(slope, least, greatest);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 pixel = int2(input.position.xy);
    if (source.w > 1.5)
        return block_of(cells(), pixel, int2(round(1.0 / source.xy)) / BLOCK);

    int2 first = pixel * BLOCK;
    bool moving = source.w > 0.5;
    float4 still = float4(0.0, 0.0, 0.0, 0.0);
    if (moving)
    {
        still = cells().Load(int3(pixel, 0));
        if (!moving_at(first))
            return still;
    }

    // In fours, as lighting3d.hlsli reads them: w (0, 0), z (1, 0), x (0, 1), y (1, 1).
    float4 d[GATHERS * GATHERS];
    float2 slope = float2(0.0, 0.0);
    [unroll]
    for (int g = 0; g < GATHERS * GATHERS; g++)
    {
        int2 at = int2(g % GATHERS, g / GATHERS) * 2;
        float2 uv = (float2(first + at) + 1.0) * source.xy;
        d[g] = 1.0 - shadow_map().GatherRed(shadow_sampler(), uv);
        float2 o = float2(at) - 3.5;
        slope += float2(dot(d[g], float4(o.x, o.x + 1.0, o.x + 1.0, o.x)), dot(d[g], float4(o.y + 1.0, o.y + 1.0, o.y, o.y)));
    }
    // The least squares: the sum of o * o along a side of 8 is 42.
    slope = moving ? still.xy : slope / (42.0 * 8.0);

    float least = 1.0e9;
    float greatest = -1.0e9;
    [unroll]
    for (int k = 0; k < GATHERS * GATHERS; k++)
    {
        float2 o = float2(int2(k % GATHERS, k / GATHERS) * 2);
        float4 off = d[k] - (slope.x * float4(o.x, o.x + 1.0, o.x + 1.0, o.x) + slope.y * float4(o.y + 1.0, o.y + 1.0, o.y, o.y));
        least = min(least, min(min(off.x, off.y), min(off.z, off.w)));
        greatest = max(greatest, max(max(off.x, off.y), max(off.z, off.w)));
    }
    // The filter takes the nearer of the two maps: no nearer than the nearest of both, no farther than either.
    if (moving)
        return float4(slope, min(least, still.z), min(greatest, still.w));
    return float4(slope, least, greatest);
}
