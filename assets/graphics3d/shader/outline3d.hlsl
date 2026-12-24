//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection outline (Outline3D.cs, Blender's object outline): a full-screen triangle over the
//  view reading an outline mask (an R32UInt target the size of the view: what can hide the
//  selection drawn at its own depth as 0, the selected triangles as 1 and the active ones as 2,
//  so only what is seen of them is marked). A pixel is drawn in the colour of a higher mark
//  within the outline's width around it: a band outside each marked region, over the
//  background and over what it overlaps, the active one's where it meets a selected one. Its
//  alpha falls off over the last pixel (the distance between pixel centres), so the edge is
//  smooth. Alpha blended, no depth. Draw parameters are OutlineParams3D.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D_UINT(outline_mask, 1)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 mask_size;           // byte 80. xy: the mask's size in texels; z: the width in texels
    float4 selected_color;
    float4 active_color;
};

// MeshVertex3D's layout (the view's full-screen triangle); only the position is used.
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
    float2 uv : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.uv = input.position.xy * float2(0.5, -0.5) + 0.5;
    return output;
}

static const int MaxReach = 6;

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 size = int2(mask_size.xy);
    int2 pixel = clamp(int2(input.uv * mask_size.xy), int2(0, 0), size - 1);
    uint mark = outline_mask().Load(int3(pixel, 0)) & 3u;
    float width = mask_size.z;
    int reach = min((int)ceil(width + 0.5), MaxReach);
    float selected = 1e6;       // the nearest pixel marked higher than this one, selected
    float active = 1e6;         // ... active
    for (int dy = -MaxReach; dy <= MaxReach; dy++)
    {
        if (abs(dy) > reach) continue;
        for (int dx = -MaxReach; dx <= MaxReach; dx++)
        {
            if (abs(dx) > reach) continue;
            int2 q = pixel + int2(dx, dy);
            if (any(q < int2(0, 0)) || any(q >= size)) continue;
            uint m = outline_mask().Load(int3(q, 0)) & 3u;
            if (m <= mark) continue;
            float d = length(float2(dx, dy));
            if (m >= 2u) active = min(active, d);
            else selected = min(selected, d);
        }
    }
    float a = saturate(width + 0.5 - active);
    float s = saturate(width + 0.5 - selected);
    if (a <= 0.0 && s <= 0.0) discard;
    float4 color = a > 0.0 ? active_color : selected_color;
    return float4(color.rgb, color.a * max(a, s));
}
