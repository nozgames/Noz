//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A hidden outline (HiddenOutline3D.cs): one thing of the mask (hidden3d.hlsli) drawn over the
//  scene where the scene is in front of it. A quad over the thing's part of the screen; each of
//  its pixels that is the thing's gives the mask's distance as its depth, and the draw's depth
//  test (DepthMode.Behind) keeps it only where what is already drawn is nearer: no copy of the
//  scene's depth, and right for every MSAA sample. A pixel within the width of the silhouette's
//  edge is the band, the rest the fill. The band lies inside the silhouette, where the thing's
//  own depth is known, so next to a part in plain view nothing is drawn. Where two things
//  overlap on the screen the nearer one has the edge. Draw parameters are HiddenOutline3DParams.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D_UINT(hidden_mask, 1)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 rect;                // byte 80. clip space: xy the least corner, zw the greatest
    float4 mask;                // xy: the mask's size in texels; z: the band's width in texels; w: the thing's id
    float4 depth;               // a distance d is the depth x / d + y; z: the fill's share of the colour's alpha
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

struct FragmentOutput
{
    float4 color : SV_Target;
    float depth : SV_Depth;
};

static const int MaxReach = 6;

float4 vs_main(VertexInput input) : SV_Position
{
    return float4(lerp(rect.xy, rect.zw, input.position.xy + 0.5), 0.0, 1.0);
}

FragmentOutput fs_main(float4 position : SV_Position)
{
    Texture2D<uint> things = hidden_mask();
    int2 size = int2(mask.xy);
    int2 pixel = int2(position.xy);
    uint own = things.Load(int3(pixel, 0));
    uint id = (uint)mask.w;
    if ((own >> 24) != id)
        discard;
    uint own_distance = own & HiddenDistanceMask;
    float width = mask.z;
    int reach = min((int)ceil(width), MaxReach);
    float edge = 1e6;           // the nearest pixel outside the silhouette
    int bare = 0;               // of the 8 pixels round it, those outside: 3 at a straight edge
    for (int dy = -reach; dy <= reach; dy++)
    {
        for (int dx = -reach; dx <= reach; dx++)
        {
            int2 q = pixel + int2(dx, dy);
            if (any(q < int2(0, 0)) || any(q >= size))
                continue;       // the screen's border is no edge
            uint other = things.Load(int3(q, 0));
            if ((other >> 24) == id || (other != 0u && (other & HiddenDistanceMask) < own_distance))
                continue;
            edge = min(edge, length(float2(dx, dy)));
            if (abs(dx) <= 1 && abs(dy) <= 1)
                bare++;
        }
    }
    // The mask has one sample a pixel: the silhouette's steps are softened by how much of the
    // pixel's surroundings it fills, which also takes off spikes a pixel wide (a straight edge's
    // outermost pixel keeps 0.75 of it; the band gets the rest back inside).
    float share = max(saturate(width + 1.25 - edge), depth.z) * saturate((7.0 - (float)bare) / 4.0);
    if (share <= 0.0)
        discard;
    FragmentOutput output;
    output.color = float4(color.rgb, color.a * share);
    output.depth = saturate(depth.x * HiddenSteps / (float)max(own_distance, 1u) + depth.y);
    return output;
}
