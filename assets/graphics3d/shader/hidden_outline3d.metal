//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A hidden outline, the Metal twin of hidden_outline3d.hlsl: one thing of the mask drawn over
//  the scene where the scene is in front of it (the mask's distance given as the pixel's depth,
//  the draw's depth test Behind), a band inside its silhouette's edge and a fill.

#include "../../engine/shader/noz.metali"
#include "hidden3d.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 rect;                // byte 80. clip space: xy the least corner, zw the greatest
    float4 mask;                // xy: the mask's size in texels; z: the band's width in texels; w: the thing's id
    float4 depth;               // a distance d is the depth x / d + y; z: the fill's share of the colour's alpha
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

struct FragmentOutput
{
    float4 color [[color(0)]];
    float depth [[depth(any)]];
};

constant int MaxReach = 6;

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = float4(mix(globals.rect.xy, globals.rect.zw, input.position.xy + 0.5), 0.0, 1.0);
    return output;
}

fragment FragmentOutput fs_main(VertexOutput input [[stage_in]],
                                constant Globals& globals [[buffer(0)]],
                                texture2d<uint> things [[texture(1)]])
{
    FragmentOutput output;
    int2 size = int2(globals.mask.xy);
    int2 pixel = clamp(int2(input.position.xy), int2(0, 0), size - 1);
    uint own = things.read(uint2(pixel)).r;
    uint id = uint(globals.mask.w);
    if ((own >> 24) != id)
        discard_fragment();
    uint own_distance = own & HiddenDistanceMask;
    float width = globals.mask.z;
    int reach = min(int(ceil(width)), MaxReach);
    float edge = 1e6;           // the nearest pixel outside the silhouette
    int bare = 0;               // of the 8 pixels round it, those outside: 3 at a straight edge
    for (int dy = -reach; dy <= reach; dy++)
    {
        for (int dx = -reach; dx <= reach; dx++)
        {
            int2 q = pixel + int2(dx, dy);
            if (any(q < int2(0, 0)) || any(q >= size))
                continue;       // the screen's border is no edge
            uint other = things.read(uint2(q)).r;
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
    float share = max(saturate(width + 1.25 - edge), globals.depth.z) * saturate((7.0 - float(bare)) / 4.0);
    if (share <= 0.0)
        discard_fragment();
    output.color = float4(globals.color.rgb, globals.color.a * share);
    output.depth = saturate(globals.depth.x * HiddenSteps / float(max(own_distance, 1u)) + globals.depth.y);
    return output;
}
