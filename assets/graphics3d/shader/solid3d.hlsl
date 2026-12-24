//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Solid shading for an editor's 3D view (Blender's Solid mode with its default studio light):
//  one flat colour, no textures, no level environment, lit by studio lights that turn with the
//  camera, so the form reads the same from every side: a key light from above the viewer's left,
//  a softer fill from the right, a back light rimming the silhouette, a hemisphere ambient along
//  the view's up, and a small specular highlight of the key. Draw parameters are SolidParams3D
//  (SolidShading3D.cs); the lights are world-space directions the caller turns with the camera.
//  Its alpha is 1 less the transparency (an editor's X-ray draws it alpha blended, translucent).

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 base_color;          // rgb; a: specular strength
    float4 key_light;           // xyz: direction the light travels (world); w: intensity
    float4 fill_light;          // xyz, w
    float4 back_light;          // xyz, w
    float4 ambient_up;          // rgb: ambient from the view's up; a: unused
    float4 ambient_down;        // rgb: ambient from below
    float4 view_up;             // xyz: the camera's up (world)
    float4 eye;                 // xyz: the camera; w: 1 perspective, 0 orthographic
    float4 view_forward;        // xyz: the direction the camera looks (world)
    float4 transparency;        // x: how see-through (0 opaque; X-ray: 1 - its alpha); yzw: unused
};

// MeshVertex3D's whole layout (the pipeline matches it); position and normal are read.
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
    float3 world_normal : TEXCOORD0;
    float3 world_position : TEXCOORD1;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 1.0));
    output.world_normal = mul(normal_to_world, float4(input.normal, 0.0)).xyz;
    output.world_position = mul(model, float4(input.position, 1.0)).xyz;
    return output;
}

float4 fs_main(VertexOutput input, bool front_face : SV_IsFrontFace) : SV_Target
{
    float3 to_eye = eye.w > 0.5 ? normalize(eye.xyz - input.world_position) : -view_forward.xyz;
    float3 n = normalize(input.world_normal);
    // Both sides of a face are lit as its front (the views draw without culling): a back face
    // turns its normal around, judged by the triangle's winding, never by the interpolated normal
    // (on a smooth low-poly mesh that leans away from the eye along the silhouette of a face that
    // faces it, and turning it there lit a bright strip down the outline). Meshes wind counter-
    // clockwise about their outward normal and the pipelines keep D3D's clockwise front, so the
    // outward side is the one SV_IsFrontFace calls back; a mirroring model swaps them.
    bool outward = front_face == (determinant((float3x3)model) < 0.0);
    if (!outward) n = -n;

    float hemi = dot(n, view_up.xyz) * 0.5 + 0.5;
    float3 light = lerp(ambient_down.rgb, ambient_up.rgb, hemi);
    float lights = key_light.w * saturate(dot(n, -key_light.xyz));
    lights += fill_light.w * saturate(dot(n, -fill_light.xyz));
    lights += back_light.w * saturate(dot(n, -back_light.xyz));
    light += lights;

    float3 h = normalize(to_eye - key_light.xyz);
    float specular = base_color.a * pow(saturate(dot(n, h)), 24.0);
    return float4(base_color.rgb * light + specular, saturate(1.0 - transparency.x));
}
