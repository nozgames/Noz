//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Solid shading for an editor's 3D view (Metal twin of solid3d.hlsl).

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 base_color;          // rgb; a: specular strength
    float4 key_light;           // xyz: direction the light travels (world); w: intensity
    float4 fill_light;
    float4 back_light;
    float4 ambient_up;
    float4 ambient_down;
    float4 view_up;
    float4 eye;                 // xyz: the camera; w: 1 perspective, 0 orthographic
    float4 view_forward;
    float4 transparency;        // x: how see-through (0 opaque; X-ray: 1 - its alpha); yzw: unused
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    float3 normal [[attribute(1)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float3 world_normal;
    float3 world_position;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 1.0);
    output.world_normal = (globals.normal_to_world * float4(input.normal, 0.0)).xyz;
    output.world_position = (globals.model * float4(input.position, 1.0)).xyz;
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]], bool front_face [[front_facing]], constant Globals& globals [[buffer(0)]])
{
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
    float lights = globals.key_light.w * saturate(dot(n, -globals.key_light.xyz));
    lights += globals.fill_light.w * saturate(dot(n, -globals.fill_light.xyz));
    lights += globals.back_light.w * saturate(dot(n, -globals.back_light.xyz));
    light += lights;

    float3 h = normalize(to_eye - globals.key_light.xyz);
    float specular = globals.base_color.a * pow(saturate(dot(n, h)), 24.0);
    return float4(globals.base_color.rgb * light + specular, saturate(1.0 - globals.transparency.x));
}
