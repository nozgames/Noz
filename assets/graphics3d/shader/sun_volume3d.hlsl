//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much of the sun reaches each part of the air of a still scene (SunShafts3D.cs): the fixed
//  shadow map's focus, seen from the sun, cut into columns and the columns into slices by depth.
//  A texel holds four slices of a column; the slices lie in VOLUME_TILES x VOLUME_TILES tiles of
//  VOLUME_COLUMNS columns a side. Drawn once, when the fixed map is. Each value is the share of the
//  map's texels over a column and a half that the sun passes at that depth, so a march through it
//  (sun_shafts3d) needs few steps and never sees a texel's edge.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE_DEPTH(shadow_base, 1)
NOZ_SAMPLER(shadow_sampler, 2)

#define VOLUME_COLUMNS 256
#define VOLUME_TILES 4
#define VOLUME_SLICES 64
#define TAPS 6

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 source;      // byte 80: xy: 1 / the shadow atlas's size, z: the focus tile's texels a side
    float4 depths;      // xy: the light's clip depth where the first slice starts and the last ends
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

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 pixel = int2(input.position.xy);
    int2 tile = pixel / VOLUME_COLUMNS;
    float2 column = float2(pixel - tile * VOLUME_COLUMNS) + 0.5;
    float first = (tile.y * VOLUME_TILES + tile.x) * 4.0;
    float slice = (depths.y - depths.x) / VOLUME_SLICES;
    float4 at = depths.x + (first + float4(0.5, 1.5, 2.5, 3.5)) * slice;

    float block = source.z / VOLUME_COLUMNS;        // map texels a column is wide
    float step = block * 1.5 / TAPS;
    float4 lit = float4(0.0, 0.0, 0.0, 0.0);
    [loop]
    for (int y = 0; y < TAPS; y++)
    {
        for (int x = 0; x < TAPS; x++)
        {
            float2 texel = column * block + (float2(x, y) - (TAPS - 1) * 0.5) * step;
            texel = clamp(texel, 1.0, source.z - 1.0);
            // The focus is the atlas's first tile. The map is reversed: 1 at the sun.
            float4 depth = 1.0 - shadow_base().GatherRed(shadow_sampler(), texel * source.xy);
            float4 d;
            d = saturate((depth.x - at) / slice + 0.5); lit += d;
            d = saturate((depth.y - at) / slice + 0.5); lit += d;
            d = saturate((depth.z - at) / slice + 0.5); lit += d;
            d = saturate((depth.w - at) / slice + 0.5); lit += d;
        }
    }
    return lit / (TAPS * TAPS * 4.0);
}
