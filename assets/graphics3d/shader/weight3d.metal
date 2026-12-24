//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint's heat map for an editor's 3D view, or UV paint's tone view with transparency.w
//  set; the second UV's y marks a face outside the paint mask (Metal twin of weight3d.hlsl).

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 base_color;          // unused
    float4 key_light;           // xyz: direction the light travels (world); w: intensity
    float4 fill_light;
    float4 back_light;
    float4 ambient_up;
    float4 ambient_down;
    float4 view_up;
    float4 eye;                 // xyz: the camera; w: 1 perspective, 0 orthographic
    float4 view_forward;
    float4 transparency;        // x: how see-through (0 opaque; X-ray: 1 - its alpha); w: 1 the tone view
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    float3 normal [[attribute(1)]];
    float4 color [[attribute(4)]];  // x: the weight
    float4 uv12 [[attribute(15)]];  // x: the corner's tone; y: 1 outside the paint mask
};

struct VertexOutput
{
    float4 position [[position]];
    float3 world_normal;
    float3 world_position;
    float weight;
    float tone;
    float masked;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 1.0);
    output.world_normal = (globals.normal_to_world * float4(input.normal, 0.0)).xyz;
    output.world_position = (globals.model * float4(input.position, 1.0)).xyz;
    output.weight = input.color.x;
    output.tone = input.uv12.x;
    output.masked = input.uv12.y;
    return output;
}

// Blender's weight ramp: blue, cyan, green, yellow, red at 0, 0.25, 0.5, 0.75, 1.
static float3 weight_ramp(float w)
{
    w = saturate(w);
    if (w < 0.25) return mix(float3(0.0, 0.0, 1.0), float3(0.0, 1.0, 1.0), w * 4.0);
    if (w < 0.5) return mix(float3(0.0, 1.0, 1.0), float3(0.0, 1.0, 0.0), (w - 0.25) * 4.0);
    if (w < 0.75) return mix(float3(0.0, 1.0, 0.0), float3(1.0, 1.0, 0.0), (w - 0.5) * 4.0);
    return mix(float3(1.0, 1.0, 0.0), float3(1.0, 0.0, 0.0), (w - 0.75) * 4.0);
}

// A face outside the paint mask: darkened, in diagonal stripes 6 pixels wide (weight3d.hlsl).
static float3 masked_shade(float3 rgb, float2 pixel)
{
    float stripe = fract((pixel.x + pixel.y) / 12.0) < 0.5 ? 1.0 : 0.0;
    return rgb * mix(0.18, 0.34, stripe) + mix(0.03, 0.06, stripe);
}

fragment float4 fs_main(VertexOutput input [[stage_in]], bool front_face [[front_facing]], constant Globals& globals [[buffer(0)]])
{
    if (globals.transparency.w > 0.5)
    {
        float3 tone = float3(saturate(input.tone));
        if (input.masked > 0.5) tone = masked_shade(tone, input.position.xy);
        return float4(tone, saturate(1.0 - globals.transparency.x));
    }
    float3 to_eye = globals.eye.w > 0.5 ? normalize(globals.eye.xyz - input.world_position) : -globals.view_forward.xyz;
    float3 n = normalize(input.world_normal);
    // Both sides lit as the front; a back face by its winding, not the interpolated normal
    // (solid3d.hlsl: the outward side is the one [[front_facing]] calls back, Metal's clockwise
    // front as D3D's; a mirroring model swaps them).
    float3x3 m = float3x3(globals.model[0].xyz, globals.model[1].xyz, globals.model[2].xyz);
    bool outward = front_face == (determinant(m) < 0.0);
    if (!outward) n = -n;

    float hemi = dot(n, globals.view_up.xyz) * 0.5 + 0.5;
    float3 light = mix(globals.ambient_down.rgb, globals.ambient_up.rgb, hemi);
    light += globals.key_light.w * saturate(dot(n, -globals.key_light.xyz));
    light += globals.fill_light.w * saturate(dot(n, -globals.fill_light.xyz));
    light += globals.back_light.w * saturate(dot(n, -globals.back_light.xyz));

    float3 shade = mix(float3(1.0), light, 0.6);
    float3 rgb = weight_ramp(input.weight) * shade;
    if (input.masked > 0.5) rgb = masked_shade(rgb, input.position.xy);
    return float4(rgb, saturate(1.0 - globals.transparency.x));
}
