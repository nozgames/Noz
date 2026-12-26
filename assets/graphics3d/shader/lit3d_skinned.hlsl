//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  lit3d_textured for SkinnedMesh assets (SkinnedVertex3D): each vertex is moved by up to
//  four joints of the draw's palette row, then lit and textured like lit3d_textured. Draw
//  parameters are SkinnedLit3DParams (Shapes3D.cs): Lit3DParams plus the palette row.
//
//  Joint palette (Shapes3D.SkinnedMesh): an RGBA32F texture, one row per skinned draw in the
//  frame, three texels per joint holding the columns of its row-vector skin matrix:
//      texel 3j + c = (M1c, M2c, M3c, M4c)   so   skinned.c = dot(texel, float4(p, 1))
//  It takes texture slot 2; slot 1 is the engine's 2D bone texture, declared here only to
//  keep the slot order. Level environment, point lights and fog: lighting3d.hlsli.
//
//  The dissolve (Shapes3D.Dissolve) is only in the variant lit3d_skinned_dissolve.hlsl, which
//  defines LIT3D_DISSOLVE and includes this file: a shader that can clip() loses early depth
//  testing (and Apple GPUs' hidden surface removal) on every pixel it draws.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(base_color_texture, 1)
NOZ_SAMPLER(base_color_sampler, 2)
NOZ_TEXTURE2D(bone_texture, 3)
NOZ_TEXTURE2D(joint_palette, 5)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)
NOZ_TEXTURE_DEPTH(shadow_map, 8)
NOZ_SAMPLER(shadow_sampler, 9)
NOZ_TEXTURE_DEPTH(shadow_base, 11)
NOZ_TEXTURE2D(shadow_blocks, 15)
NOZ_TEXTURE2D(sun_shafts, 12)
NOZ_SAMPLER(sun_shafts_sampler, 13)
NOZ_TEXTURE2D(ssao_texture, 14)

#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SHADOW_BLOCKS
#define LIGHTING3D_SSAO
#define LIGHTING3D_SHAFTS
#define LIGHTING3D_SHAFTS_SHARE 0.35
#define LIGHTING3D_SHAFTS_SAMPLER sun_shafts_sampler

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 light_direction;     // xyz: direction the light travels (zero: default light); w: unused
    float4 light_color;         // rgb
    float4 ambient;             // rgb: sky ambient; a: ground ambient scale
    float4 tint;                // rgb: tint color; a: how far the base color moves toward base * tint
    float4 flash;               // rgb: hit flash color; a: how far the finished color moves to it (Shapes3D.Flash)
    float4 dissolve;            // x: amount (0 off), y: edge width, z: noise cells per object unit, w: gradient share (Shapes3D.Dissolve, dissolve3d.hlsli)
    float4 dissolve_axis;       // xyz: gradient axis per object unit; w: offset
    float4 dissolve_color;      // rgb: the burning edge; a: char band width
    float4 surface;             // y: the shade reach (m, Shapes3D.ShadeReach; 0: the environment's); z: how much of the texture's gloss shows (Shapes3D.Gloss, lighting3d.hlsli env_gloss); w: added to the texture's v (another row of a palette); x unused here
    float4 probe_xp;            // the baked light of open air round the draw's middle (BakedLight3D): from +x; w: 1 = there is any
    float4 probe_xn;            // ... from -x, and so on
    float4 probe_yp;
    float4 probe_yn;
    float4 probe_zp;
    float4 probe_zn;
    float4 probe_lamps;         // how much of each lamp channel gets there
    float4 skin;                // x: joint palette row, y: 1 = a normal turns by its own weights where it has them (SkinnedLit3DParams.Skin, after the whole Lit3DParams)
    float4 shine;               // the palette's materials (SkinnedLit3DParams.Shine, after the skin; Shapes3D.Shine, lighting3d.hlsli env_material_light): xyz the point the draw's view and lamps are taken from, w its strength (0: none)
    float4 rim_from;            // xyz the one point the rim takes the way to the camera from, w 1; 0: each pixel its own (Shapes3D.RimEven)
};

#include "../../engine/shader/lighting3d.hlsli"
#ifdef LIT3D_DISSOLVE
#include "dissolve3d.hlsli"
#endif

struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float2 uv0 : LOC3;
    float4 color : LOC4;
    int4 joints : LOC5;         // each: the joint in the lowest byte, then the normal's own joint and weight of 255 (SkinnedVertex3D)
    float4 weights : LOC6;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float3 world_normal : TEXCOORD0;
    float2 uv : TEXCOORD1;
    float4 color : TEXCOORD2;
    float3 world_position : TEXCOORD3;
#ifdef LIT3D_DISSOLVE
    float3 object_position : TEXCOORD4;      // the bind pose (the dissolve's space)
#endif
};

void accumulate(int row, int joint, float weight, float4 p, float4 n, inout float3 position, inout float3 normal)
{
    if (weight <= 0.0)
        return;
    Texture2D<float4> palette = joint_palette();
    float4 c0 = palette.Load(int3(joint * 3 + 0, row, 0));
    float4 c1 = palette.Load(int3(joint * 3 + 1, row, 0));
    float4 c2 = palette.Load(int3(joint * 3 + 2, row, 0));
    position += weight * float3(dot(c0, p), dot(c1, p), dot(c2, p));
    normal += weight * float3(dot(c0, n), dot(c1, n), dot(c2, n));
}

// A normal by one joint of its own set (SkinnedMesh.SkinNormal sums the same): one for a whole plane.
float3 turned(int row, int packed_joint, float4 n)
{
    int weight = (packed_joint >> 16) & 255;
    if (weight == 0)
        return float3(0.0, 0.0, 0.0);
    Texture2D<float4> palette = joint_palette();
    int at = ((packed_joint >> 8) & 255) * 3;
    return (float(weight) / 255.0) * float3(dot(palette.Load(int3(at, row, 0)), n), dot(palette.Load(int3(at + 1, row, 0)), n), dot(palette.Load(int3(at + 2, row, 0)), n));
}

VertexOutput vs_main(VertexInput input)
{
    int row = (int)skin.x;
    float4 p = float4(input.position, 1.0);
    float4 n = float4(input.normal, 0.0);
    float3 position = float3(0.0, 0.0, 0.0);
    float3 normal = float3(0.0, 0.0, 0.0);
    accumulate(row, input.joints.x & 255, input.weights.x, p, n, position, normal);
    accumulate(row, input.joints.y & 255, input.weights.y, p, n, position, normal);
    accumulate(row, input.joints.z & 255, input.weights.z, p, n, position, normal);
    accumulate(row, input.joints.w & 255, input.weights.w, p, n, position, normal);
    if (skin.y > 0.5 && input.joints.x > 255)
        normal = turned(row, input.joints.x, n) + turned(row, input.joints.y, n) + turned(row, input.joints.z, n) + turned(row, input.joints.w, n);

    VertexOutput output;
    output.position = mul(projection, float4(position, 1.0));
    output.world_normal = mul(normal_to_world, float4(normal, 0.0)).xyz;
    output.uv = input.uv0 + float2(0.0, surface.w);
    output.color = input.color;
    output.world_position = mul(model, float4(position, 1.0)).xyz;
#ifdef LIT3D_DISSOLVE
    output.object_position = input.position;
#endif
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
#ifdef LIT3D_DISSOLVE
    // A dissolve (Shapes3D.Dissolve): cut before anything is lit.
    float dissolve_v = 1.0;
    if (dissolve.x > 0.0)
    {
        dissolve_v = dissolve_value(input.object_position, dissolve, dissolve_axis);
        clip(dissolve_v - (dissolve_cut(dissolve) - dissolve.y));
    }
#endif

    float3 light_dir = light_direction.xyz;
    float3 light_rgb = light_color.rgb;
    float4 amb = ambient;
    if (dot(light_dir, light_dir) < 1e-8 && !env_active())
    {
        light_dir = normalize(float3(-0.35, -1.0, -0.55));
        light_rgb = float3(0.75, 0.72, 0.66);
        amb = float4(0.42, 0.46, 0.52, 0.55);
    }

    float4 base = base_color_texture().Sample(base_color_sampler(), input.uv);
    float gloss = (1.0 - base.a) * surface.z;     // lighting3d.hlsli env_gloss
    base *= input.color;
    base.rgb *= lerp(float3(1.0, 1.0, 1.0), tint.rgb, saturate(tint.a));

    float3 n = normalize(input.world_normal);
    float spread = gloss_spread(n, input.world_position);
    float ndl = saturate(dot(n, -light_dir));
    float hemi = n.y * 0.5 + 0.5;
    // Occlusion (lighting3d.hlsli occ): x on the ambient, y on direct light; open = (1, 1).
    float2 occ = float2(1.0, 1.0);
    occ.x *= env_ssao(input.position);   // what moves, on the ambient alone (Ssao3D; 1 on a body unless asked)
    // The light that does not come straight from the sun or a lamp: the environment's ambient, or
    // what the level's probes say where this stands (BakedLight3D, lighting3d.hlsli).
    float3 shade = env_own_colours(env_ambient(n));
    float4 lamps = float4(1.0, 1.0, 1.0, 1.0);
    BakedProbe probe;
    probe.on = probe_xp.w > 0.5;
    probe.key = float3(0.0, 0.0, 0.0);
    if (probe.on)
    {
        shade = baked_cube(n, probe_xp, probe_xn, probe_yp, probe_yn, probe_zp, probe_zn);
        probe.key = baked_key(probe_xp, probe_xn, probe_yp, probe_yn, probe_zp, probe_zn);
        lamps = probe_lamps;
    }
    float3 lit = base.rgb * (amb.rgb * lerp(amb.a, 1.0, hemi) * occ.x + light_rgb * ndl * occ.y);
    float sun_shadow = 1.0;
    float3 to_sun = -light_dir;
    float3 sun = light_rgb;
    if (env_active())   // a character in the sun's shadow keeps its form (env_surface_shade_ao)
    {
        sun_shadow = env_sun_shadow_skin(input.world_position, n, light_color.w);
        to_sun = -env_sun_direction.xyz;
        sun = env_sun_color.rgb * sun_shadow;
        lit += env_surface_shade_ao(base.rgb, n, sun_shadow, occ, light_color.w,
            env_character_shade(input.world_position, light_color.w, surface.y), shade, probe);
    }
    if (env_clusters.w > 0.5)
        lit += base.rgb * point_lights(input.world_position, n, lamps, light_color.w) * occ.y;
    // The palette's materials, on a draw that asks (Materials3D): the highlights.
    if (shine.w > 0.0 && dot(env_material_on, float4(1.0, 0.0, 0.0, 1.0)) > 0.0)
    {
        if (env_material_on.w > 0.5)
            return float4(env_material_facet(n, input.uv), 1.0);
        lit += env_material_light(env_material(input.uv), base.rgb, n, shine, sun_shadow, lamps, light_color.w);
    }
    lit = env_rim_light(lit, base.rgb, n, input.world_position, light_color.w, shade, rim_from);
    lit = env_gloss(lit, base.rgb, n, input.world_position, gloss, spread, to_sun, sun, occ);
    float3 rgb = lit;
    rgb = env_finish(rgb, input.world_position, 0.0);
    // A hit flash (Shapes3D.Flash): toward its color, a little of the sun's shape kept.
    float flash_form = 0.8 + 0.2 * saturate(dot(n, -light_dir));
    rgb = lerp(rgb, flash.rgb * flash_form, saturate(flash.a));
#ifdef LIT3D_DISSOLVE
    if (dissolve.x > 0.0)
        rgb = dissolve_shade(rgb, dissolve_v, dissolve, dissolve_color);
#endif
    return float4(rgb, 1.0);
}
