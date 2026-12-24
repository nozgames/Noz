//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The dissolve of lit3d_textured and lit3d_skinned (Shapes3D.Dissolve, Dissolve3D in
//  Shapes3D.cs): a value 0..1 per object-space point (two octaves of value noise, mixed with a
//  gradient along an axis), cut where it is under the threshold, a glowing edge just ahead of
//  the cut and a darkened (charred) band ahead of that. Object space is the mesh's own (a skinned
//  mesh's bind pose), so the pattern sticks to the body. Twin: dissolve3d.metali.
//
//      dissolve        x: amount 0..1 (0 off), y: edge width, z: noise cells per object unit,
//                      w: share of the gradient
//      dissolve_axis   xyz: gradient axis per object unit, w: offset (gradient = saturate(dot(p, xyz) + w))
//      dissolve_color  rgb: the edge's colour (may pass 1), a: char band width

#ifndef NOZ_DISSOLVE3D_HLSLI
#define NOZ_DISSOLVE3D_HLSLI

float dissolve_hash(float3 p)
{
    p = frac(p * 0.3183099 + float3(0.71, 0.113, 0.419));
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float dissolve_noise(float3 x)
{
    float3 i = floor(x);
    float3 f = frac(x);
    f = f * f * (3.0 - 2.0 * f);
    float x00 = lerp(dissolve_hash(i + float3(0.0, 0.0, 0.0)), dissolve_hash(i + float3(1.0, 0.0, 0.0)), f.x);
    float x10 = lerp(dissolve_hash(i + float3(0.0, 1.0, 0.0)), dissolve_hash(i + float3(1.0, 1.0, 0.0)), f.x);
    float x01 = lerp(dissolve_hash(i + float3(0.0, 0.0, 1.0)), dissolve_hash(i + float3(1.0, 0.0, 1.0)), f.x);
    float x11 = lerp(dissolve_hash(i + float3(0.0, 1.0, 1.0)), dissolve_hash(i + float3(1.0, 1.0, 1.0)), f.x);
    return lerp(lerp(x00, x10, f.y), lerp(x01, x11, f.y), f.z);
}

// Where the cut reaches first (0) to last (1).
float dissolve_value(float3 p, float4 dissolve, float4 dissolve_axis)
{
    float3 q = p * dissolve.z;
    float n = dissolve_noise(q) * 0.65 + dissolve_noise(q * 2.13 + float3(17.3, 5.1, 11.7)) * 0.35;
    n = saturate((n - 0.22) / 0.56);
    float g = saturate(dot(p, dissolve_axis.xyz) + dissolve_axis.w);
    return lerp(n, g, dissolve.w);
}

// The threshold: everything under it is cut (amount 1 cuts it all).
float dissolve_cut(float4 dissolve)
{
    return dissolve.x * (1.0 + dissolve.y);
}

// The finished colour with the char band and the glowing edge (v not cut).
float3 dissolve_shade(float3 rgb, float v, float4 dissolve, float4 dissolve_color)
{
    float cut = dissolve_cut(dissolve);
    float onset = saturate(dissolve.x * 8.0);
    float burnt = (1.0 - saturate((v - cut) / max(dissolve_color.a, 1e-4))) * onset;
    rgb *= 1.0 - 0.7 * burnt * burnt;
    float t = saturate((cut - v) / dissolve.y);
    float glow = smoothstep(0.0, 1.0, t);
    return lerp(rgb, dissolve_color.rgb * (0.55 + 0.9 * t), glow);
}

#endif
