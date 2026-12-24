//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The whole outline of one thing of the mask, the Metal twin of whole_outline3d.hlsl: a band
//  round its silhouette whatever is in front of it (no depth), outside it and a pixel inside,
//  under the thing's own body drawn later.

#include "../../engine/shader/noz.metali"
#include "hidden3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 rect;                // byte 80. clip space: xy the least corner, zw the greatest
    float4 mask;                // xy: the mask's size in texels; z: the band's width in texels; w: the thing's id
    float4 depth;               // z: the fill's share of the colour's alpha
    float4 color;
};

struct VertexInput
{
    float3 position [[attribute(0)]];       // a unit square, -0.5..0.5
};

struct VertexOutput
{
    float4 position [[position]];
};

constant int MaxReach = 6;          // no more than a tile
constant int TileSize = 8;

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = float4(mix(globals.rect.xy, globals.rect.zw, input.position.xy + 0.5), 0.0, 1.0);
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<uint> things [[texture(1)]],
                        texture2d<uint> tiles [[texture(2)]])
{
    int2 size = int2(globals.mask.xy);
    int2 pixel = clamp(int2(input.position.xy), int2(0, 0), size - 1);
    uint own = things.read(uint2(pixel)).r;
    uint own_distance = own & HiddenDistanceMask;
    uint id = uint(globals.mask.w);
    float width = globals.mask.z;
    float edge = 1e6;           // the nearest pixel on the other side of the silhouette's edge
    bool inside = (own >> 24) == id;
    if (inside)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                int2 q = pixel + int2(x, y);
                if (any(q < int2(0, 0)) || any(q >= size))
                    continue;   // the screen's border is no edge
                uint other = things.read(uint2(q)).r;
                if ((other >> 24) != id && (other == 0u || (other & HiddenDistanceMask) >= own_distance))
                    edge = min(edge, length(float2(x, y)));     // a nearer thing's edge isn't this one's
            }
        }
    }
    else
    {
        int reach = min(int(ceil(width)), MaxReach);
        uint2 low = uint2(max(pixel - reach, 0) / TileSize), high = uint2(min(pixel + reach, size - 1) / TileSize);      // at most 2 each way
        uint near = tiles.read(low).r | tiles.read(high).r | tiles.read(uint2(low.x, high.y)).r | tiles.read(uint2(high.x, low.y)).r;
        if ((near & 1u << (id & 31u)) == 0u)
            discard_fragment();
        else
        {
            uint nearer = own == 0u ? HiddenDistanceMask : own_distance;    // what another thing here hides
            for (int y = -reach; y <= reach; y++)
            {
                for (int x = -reach; x <= reach; x++)
                {
                    int2 q = clamp(pixel + int2(x, y), int2(0, 0), size - 1);   // off the screen: its border again, which is no nearer
                    uint other = things.read(uint2(q)).r;
                    if ((other >> 24) == id && (other & HiddenDistanceMask) <= nearer)
                        edge = min(edge, length(float2(x, y)));
                }
            }
        }
    }
    float share = inside ? max(saturate(2.0 - edge), globals.depth.z) : saturate(width + 1.0 - edge);
    if (share <= 0.0)
        discard_fragment();
    return float4(globals.color.rgb, globals.color.a * share);
}
