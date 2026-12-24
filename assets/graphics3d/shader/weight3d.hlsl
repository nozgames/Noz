//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint's heat map for an editor's 3D view (Blender's weight paint shading): the vertex
//  colour's x is a bone's weight on the vertex (0..1), shown per pixel on Blender's ramp, blue at
//  0 through cyan, green and yellow to red at 1, under solid3d's studio lights (the same draw
//  parameters, SolidParams3D; its base colour is unused). The weight is interpolated across a
//  face before the ramp, so a face between 0 and 1 shows the whole ramp, as Blender's does.
//  With transparency.w set it is UV paint's tone view instead (View3D.DrawTones): the second UV's
//  x (each corner's tone, its position along its gradient, MeshEditSurface) as grey, 0 black to
//  1 white, unlit, interpolated across a face as the colours are. The value is written as it is:
//  the targets aren't sRGB, so the pixel is the tone (equal steps of tone, equal steps of grey).
//  The second UV's y marks a face outside the paint modes' selection mask (MeshEditSurface.
//  SetMasked; 0 everywhere else, so nothing changes without a mask): it is drawn dark and
//  striped (masked_shade), heat map and tones alike, so the faces the brush leaves alone can't
//  be read as a weight or a tone. One corner a face: the flag never blends into a neighbour.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 base_color;          // unused (a: specular strength)
    float4 key_light;           // xyz: direction the light travels (world); w: intensity
    float4 fill_light;          // xyz, w
    float4 back_light;          // xyz, w
    float4 ambient_up;          // rgb: ambient from the view's up
    float4 ambient_down;        // rgb: ambient from below
    float4 view_up;             // xyz: the camera's up (world)
    float4 eye;                 // xyz: the camera; w: 1 perspective, 0 orthographic
    float4 view_forward;        // xyz: the direction the camera looks (world)
    float4 transparency;        // x: how see-through (0 opaque; X-ray: 1 - its alpha); w: 1 the tone view
};

struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv0 : LOC3;
    float4 color : LOC4;        // x: the weight
    float emission : LOC14;
    float4 uv12 : LOC15;        // x: the corner's tone; y: 1 outside the paint mask
};

struct VertexOutput
{
    float4 position : SV_Position;
    float3 world_normal : TEXCOORD0;
    float3 world_position : TEXCOORD1;
    float weight : TEXCOORD2;
    float tone : TEXCOORD3;
    float masked : TEXCOORD4;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 1.0));
    output.world_normal = mul(normal_to_world, float4(input.normal, 0.0)).xyz;
    output.world_position = mul(model, float4(input.position, 1.0)).xyz;
    output.weight = input.color.x;
    output.tone = input.uv12.x;
    output.masked = input.uv12.y;
    return output;
}

// Blender's weight ramp: blue, cyan, green, yellow, red at 0, 0.25, 0.5, 0.75, 1.
float3 weight_ramp(float w)
{
    w = saturate(w);
    float3 c;
    if (w < 0.25) c = lerp(float3(0.0, 0.0, 1.0), float3(0.0, 1.0, 1.0), w * 4.0);
    else if (w < 0.5) c = lerp(float3(0.0, 1.0, 1.0), float3(0.0, 1.0, 0.0), (w - 0.25) * 4.0);
    else if (w < 0.75) c = lerp(float3(0.0, 1.0, 0.0), float3(1.0, 1.0, 0.0), (w - 0.5) * 4.0);
    else c = lerp(float3(1.0, 1.0, 0.0), float3(1.0, 0.0, 0.0), (w - 0.75) * 4.0);
    return c;
}

// A face outside the paint mask: its colour darkened, in diagonal stripes 6 pixels wide (two
// shades), so it reads as left alone whatever its weight or tone.
float3 masked_shade(float3 rgb, float2 pixel)
{
    float stripe = frac((pixel.x + pixel.y) / 12.0) < 0.5 ? 1.0 : 0.0;
    return rgb * lerp(0.18, 0.34, stripe) + lerp(0.03, 0.06, stripe);
}

float4 fs_main(VertexOutput input, bool front_face : SV_IsFrontFace) : SV_Target
{
    if (transparency.w > 0.5)
    {
        float3 tone = saturate(input.tone).xxx;
        if (input.masked > 0.5) tone = masked_shade(tone, input.position.xy);
        return float4(tone, saturate(1.0 - transparency.x));
    }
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
    light += key_light.w * saturate(dot(n, -key_light.xyz));
    light += fill_light.w * saturate(dot(n, -fill_light.xyz));
    light += back_light.w * saturate(dot(n, -back_light.xyz));

    // Softened, so the ramp's hue reads on faces turned from the key light too.
    float3 shade = lerp(float3(1.0, 1.0, 1.0), light, 0.6);
    float3 rgb = weight_ramp(input.weight) * shade;
    if (input.masked > 0.5) rgb = masked_shade(rgb, input.position.xy);
    return float4(rgb, saturate(1.0 - transparency.x));
}
