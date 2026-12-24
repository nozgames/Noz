//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which things are where, the Metal twin of whole_tiles3d.hlsl: a texel is a tile of 8 x 8
//  pixels of the mask, a bit for each thing in it by its id modulo 32.

#include "../../engine/shader/noz.metali"

struct VertexInput
{
    float3 position [[attribute(0)]];       // a unit square, -0.5..0.5
};

struct VertexOutput
{
    float4 position [[position]];
};

constant int TileSize = 8;

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy * 2.0, 0.0, 1.0);
    return output;
}

fragment uint fs_main(VertexOutput input [[stage_in]],
                      texture2d<uint> things [[texture(1)]])
{
    int2 last = int2(things.get_width(), things.get_height()) - 1;
    int2 corner = int2(input.position.xy) * TileSize;
    uint bits = 0;
    for (int y = 0; y < TileSize; y++)
    {
        for (int x = 0; x < TileSize; x++)
        {
            uint thing = things.read(uint2(min(corner + int2(x, y), last))).r;
            if (thing != 0u)
                bits |= 1u << ((thing >> 24) & 31u);
        }
    }
    return bits;
}
