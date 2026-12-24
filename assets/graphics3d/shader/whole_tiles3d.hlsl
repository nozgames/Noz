//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which things are where (HiddenOutline3D.cs, HiddenOutlineStyle.Whole): a texel here is a tile
//  of 8 x 8 pixels of the mask (hidden3d.hlsli), a bit for each thing in it by its id modulo 32,
//  so that the outline (whole_outline3d) looks for a silhouette only close to one: up close a
//  thing's quad is the whole screen. Drawn over the whole target.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D_UINT(hidden_mask, 1)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
};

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

static const int TileSize = 8;

float4 vs_main(VertexInput input) : SV_Position
{
    return float4(input.position.xy * 2.0, 0.0, 1.0);
}

uint fs_main(float4 position : SV_Position) : SV_Target
{
    Texture2D<uint> things = hidden_mask();
    int2 corner = int2(position.xy) * TileSize;
    uint bits = 0;
    for (int y = 0; y < TileSize; y++)
    {
        for (int x = 0; x < TileSize; x++)
        {
            uint thing = things.Load(int3(corner + int2(x, y), 0));     // 0 off the mask
            if (thing != 0u)
                bits |= 1u << ((thing >> 24) & 31u);
        }
    }
    return bits;
}
