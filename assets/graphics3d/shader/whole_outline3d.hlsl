//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The whole outline of one thing of the mask (HiddenOutline3D.cs, HiddenOutlineStyle.Whole;
//  hidden3d.hlsli): a band round its silhouette whatever is in front of it, so no depth. A quad
//  over the thing's part of the screen, grown by the band; the band is outside the silhouette,
//  and the thing's own body, drawn later, covers all of the quad it is seen in. It reaches a
//  pixel inside too: the mask has one sample a pixel and the body several, and where those don't
//  fill an edge pixel the line is under them, not the scene. Where two things overlap on the
//  screen the nearer one has the edge. Only a pixel whose surroundings hold the thing at all
//  (whole_tiles3d) looks for its edge. Draw parameters are HiddenOutline3DParams (depth is the
//  fill alone).

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D_UINT(hidden_mask, 1)
NOZ_TEXTURE2D_UINT(whole_tiles, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 rect;                // byte 80. clip space: xy the least corner, zw the greatest
    float4 mask;                // xy: the mask's size in texels; z: the band's width in texels; w: the thing's id
    float4 depth;               // z: the fill's share of the colour's alpha
    float4 color;
};

#include "hidden3d.hlsli"

// MeshVertex3D's whole layout (the pipeline matches it); only the position is read.
struct VertexInput
{
    float3 position : LOC0;     // a unit square, -0.5..0.5
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float4 color : LOC4;
    float emission : LOC14;
    float4 uv12 : LOC15;
};

static const int MaxReach = 6;      // no more than a tile
static const int TileSize = 8;

float4 vs_main(VertexInput input) : SV_Position
{
    return float4(lerp(rect.xy, rect.zw, input.position.xy + 0.5), 0.0, 1.0);
}

float4 fs_main(float4 position : SV_Position) : SV_Target
{
    Texture2D<uint> things = hidden_mask();
    int2 size = int2(mask.xy);
    int2 pixel = int2(position.xy);
    uint own = things.Load(int3(pixel, 0));
    uint own_distance = own & HiddenDistanceMask;
    uint id = (uint)mask.w;
    float width = mask.z;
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
                uint other = things.Load(int3(q, 0));
                if ((other >> 24) != id && (other == 0u || (other & HiddenDistanceMask) >= own_distance))
                    edge = min(edge, length(float2(x, y)));     // a nearer thing's edge isn't this one's
            }
        }
    }
    else
    {
        int reach = min((int)ceil(width), MaxReach);
        Texture2D<uint> tiles = whole_tiles();
        int2 low = (pixel - reach) / TileSize, high = (pixel + reach) / TileSize;      // at most 2 each way
        uint near = tiles.Load(int3(low, 0)) | tiles.Load(int3(high, 0)) | tiles.Load(int3(low.x, high.y, 0)) | tiles.Load(int3(high.x, low.y, 0));
        if ((near & 1u << (id & 31u)) == 0u)
            discard;
        uint nearer = own == 0u ? HiddenDistanceMask : own_distance;    // what another thing here hides
        for (int y = -reach; y <= reach; y++)
        {
            for (int x = -reach; x <= reach; x++)
            {
                uint other = things.Load(int3(pixel + int2(x, y), 0));      // 0 off the screen
                if ((other >> 24) == id && (other & HiddenDistanceMask) <= nearer)
                    edge = min(edge, length(float2(x, y)));
            }
        }
    }
    float share = inside ? max(saturate(2.0 - edge), depth.z) : saturate(width + 1.0 - edge);
    if (share <= 0.0)
        discard;
    return float4(color.rgb, color.a * share);
}
