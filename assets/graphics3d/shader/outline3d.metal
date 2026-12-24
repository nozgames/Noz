//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection outline (Outline3D.cs), the Metal twin of outline3d.hlsl: a full-screen triangle
//  reading the outline mask (0 what hides, 1 selected, 2 active) and drawing a band in the
//  colour of a higher mark within the width around each pixel, its last pixel faded.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 mask_size;           // byte 80. xy: the mask's size in texels; z: the width in texels
    float4 selected_color;
    float4 active_color;
};

// MeshVertex3D's layout (the view's full-screen triangle); only the position is used.
struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float2 uv;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    output.uv = input.position.xy * float2(0.5, -0.5) + 0.5;
    return output;
}

constant int MaxReach = 6;

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<uint> outline_mask [[texture(1)]])
{
    int2 size = int2(globals.mask_size.xy);
    int2 pixel = clamp(int2(input.uv * globals.mask_size.xy), int2(0, 0), size - 1);
    uint mark = outline_mask.read(uint2(pixel)).r & 3u;
    float width = globals.mask_size.z;
    int reach = min(int(ceil(width + 0.5)), MaxReach);
    float selected = 1e6;
    float active = 1e6;
    for (int dy = -MaxReach; dy <= MaxReach; dy++)
    {
        if (abs(dy) > reach) continue;
        for (int dx = -MaxReach; dx <= MaxReach; dx++)
        {
            if (abs(dx) > reach) continue;
            int2 q = pixel + int2(dx, dy);
            if (any(q < int2(0, 0)) || any(q >= size)) continue;
            uint m = outline_mask.read(uint2(q)).r & 3u;
            if (m <= mark) continue;
            float d = length(float2(dx, dy));
            if (m >= 2u) active = min(active, d);
            else selected = min(selected, d);
        }
    }
    float a = saturate(width + 0.5 - active);
    float s = saturate(width + 0.5 - selected);
    if (a <= 0.0 && s <= 0.0) discard_fragment();
    float4 color = a > 0.0 ? globals.active_color : globals.selected_color;
    return float4(color.rgb, color.a * max(a, s));
}
