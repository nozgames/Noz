//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Flat lit opaque shader for MeshVertex3D: one directional light, hemisphere ambient,
//  vertex color, optional 1 m world grid (greybox; with strong lines every few metres when a
//  level asks, `grid_major`). Emission strength 1 draws the vertex color unlit (debug lines). Draw parameters are Lit3DParams (Shapes3D.cs). With a level
//  environment (lighting3d.hlsli) the sun, ambient, fog and grade come from it and the
//  per-draw light is added on top; point lights add in either case.

#include "noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(ssao_texture, 5)      // what moves darkens the ambient round it (Ssao3D)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)
NOZ_TEXTURE_DEPTH(shadow_map, 8)
NOZ_SAMPLER(shadow_sampler, 9)
NOZ_TEXTURE_DEPTH(shadow_base, 11)
NOZ_TEXTURE2D(shadow_blocks, 4)
NOZ_UNIFORM(capsules, 10)
NOZ_TEXTURE2D(baked_light, 12)      // a level's own light textures (Level3D.Baked)
NOZ_SAMPLER(baked_sampler, 13)
NOZ_TEXTURE2D(baked_lamps, 14)
NOZ_TEXTURE2D(sun_shafts, 15)

#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SHADOW_BLOCKS
#define LIGHTING3D_SSAO
#define LIGHTING3D_CAPSULES
#define LIGHTING3D_SHAFTS
#define LIGHTING3D_SHAFTS_SAMPLER baked_sampler

#include "lighting3d.hlsli"
#include "cloth3d.hlsli"

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 light_direction;     // xyz: direction the light travels; w: grid strength
    float4 light_color;         // rgb
    float4 ambient;             // rgb: sky ambient; a: ground ambient scale
    float4 tint;                // a level's (Shapes3D.LevelUpper): rgb: what the light over a height is multiplied with; a: that height, 0: none, and a little of it falls on what is up to 2.8 m lower (lit3d_textured has its own; Lit3DParams up to surface)
    float4 flash;               // a level's gloss (Shapes3D.LevelGloss): rgb the floor as its walls show it, w how much they show
    float4 dissolve;            // ... rgb: what is level with them
    float4 dissolve_axis;       // ... xyz: one bank of lamps that gleams in them (lamp_gleam); w: how strongly
    float4 dissolve_color;      // ... rgb: what is above
    float4 surface;             // x: 1 = a mesh asset or level, drawn opaque (alpha 1), 0 = the vertex colour's alpha (immediate shapes); y: with x 1, metres between a level's strong grid lines (0: the plain grid); z: 1 = a level with baked light, read at light_uv; w: that light texture's scale
    float4 probe_xp;            // the baked light of open air round the draw's middle (BakedLight3D): from +x; w: 1 = there is any
    float4 probe_xn;            // ... from -x, and so on; a level's gloss: the other bank, and in probe_yp the lamps' light
    float4 probe_yp;
    float4 probe_yn;
    float4 probe_zp;
    float4 probe_zn;
    float4 probe_lamps;         // how much of each lamp channel gets there
};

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
    float4 color : TEXCOORD2;
    float emission : TEXCOORD3;
    float2 light_uv : TEXCOORD4;
};

VertexOutput vs_main(VertexInput input)
{
    float3 pos = cloth_position(input.position, input.normal, input.uv0, time);
    VertexOutput output;
    output.position = mul(projection, float4(pos, 1.0));
    output.world_normal = mul(normal_to_world, float4(input.normal, 0.0)).xyz;
    output.world_position = mul(model, float4(pos, 1.0)).xyz;
    output.color = input.color;
    output.emission = abs(input.emission);     // below 0: unlit as 1 is, with no glow round it (glow3d)
    output.light_uv = input.uv12.xy;
    return output;
}

// A level's grid with strong lines (surface.y metres apart): whole metres of the world, whatever the
// mesh, so lines run on from piece to piece and from floor to wall. A face shows the planes of the two
// axes it lies along most (of a slanted face's three sets the one it faces is left out). A line is
// its width in the world, never under 1.5 pixels, and goes when the lines of its set are only a few
// pixels apart, so nothing shimmers.
float grid_set(float3 p, float3 px, float3 use, float spacing, float width)
{
    float3 half_line = max((float3)(width * 0.5), 0.75 * px);
    float3 dist = abs(frac(p / spacing + 0.5) - 0.5) * spacing;
    float3 lines = saturate((half_line - dist) / px + 0.5) * smoothstep((float3)4.0, (float3)12.0, spacing / px) * use;
    return max(lines.x, max(lines.y, lines.z));
}

float grid_lines_major(float3 p, float3 n, float major)
{
    float3 dx = ddx(p);
    float3 dy = ddy(p);
    float3 px = max(sqrt(dx * dx + dy * dy), 1e-5);
    float3 a = abs(n);
    float3 use = float3(1.0, 1.0, 1.0);
    if (a.y >= max(a.x, a.z)) use.y = 0.0;
    else if (a.x >= a.z - 1e-3) use.x = 0.0;
    else use.z = 0.0;
    return max(grid_set(p, px, use, 1.0, 0.02) * 0.5, grid_set(p, px, use, major, 0.05));
}

// Banks of lamps in satin lacquer: each an upright streak, narrow across and long up and down, that slides along the wall as one
// goes. Two banks, each of them four times: mirrored over the field's length and over its width.
float lamp_gleam(float3 p, float3 seen_way, float3 lamp_a, float3 lamp_b)
{
    float2 way = normalize(seen_way.xz + 1e-5);
    float gleam = 0.0;
    for (int i = 0; i < 8; i++)
    {
        float3 lamp = i < 4 ? lamp_a : lamp_b;
        lamp.x *= (i & 1) != 0 ? -1.0 : 1.0;
        lamp.z *= (i & 2) != 0 ? -1.0 : 1.0;
        float3 to_lamp = normalize(lamp - p);
        float across = saturate(dot(way, normalize(to_lamp.xz + 1e-5)));
        float up = (to_lamp.y - seen_way.y) / 0.34;
        gleam += pow(across, 90.0) * exp(-up * up);
    }
    return gleam;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float3 n = normalize(input.world_normal);
    float ndl = saturate(dot(n, -light_direction.xyz));
    float hemi = n.y * 0.5 + 0.5;
    float3 amb = ambient.rgb * lerp(ambient.a, 1.0, hemi);
    bool opaque_mesh = surface.x > 0.5;
    float2 occ = float2(1.0, 1.0);      // occlusion (lighting3d.hlsli): x on the ambient, y on direct light
    // The light that does not come straight from the sun or a lamp: the environment's ambient, or a
    // level's baked light, or what its probes say where this stands (lighting3d.hlsli).
    float3 shade = env_ambient(n);
    float4 lamps = float4(1.0, 1.0, 1.0, 1.0);
    if (surface.z > 0.5)
    {
        shade = baked_light().SampleLevel(baked_sampler(), input.light_uv, 0.0).rgb * surface.w;
        lamps = baked_lamps().SampleLevel(baked_sampler(), input.light_uv, 0.0);
    }
    else if (probe_xp.w > 0.5)
    {
        shade = baked_cube(n, probe_xp, probe_xn, probe_yp, probe_yn, probe_zp, probe_zn);
        lamps = probe_lamps;
    }
    if (light_color.w <= 0.0)
        occ *= env_capsule_occlusion(input.world_position, n);      // the characters' contact shadows on the world
    occ.x *= env_ssao(input.position);   // what moves, on the ambient alone (Ssao3D)
    float3 base = input.color.rgb;
    float upper = tint.a > 0.0 ? max(smoothstep(tint.a, tint.a + 0.3, input.world_position.y), 0.45 * smoothstep(tint.a - 2.8, tint.a, input.world_position.y)) : 0.0;
    base *= lerp(float3(1.0, 1.0, 1.0), tint.rgb, upper);
    float3 lit = base * (amb * occ.x + light_color.rgb * ndl * occ.y + env_low_light(n.xz) * upper);
    if (env_active())
        lit += env_surface_ao(base, n, env_sun_shadow_skin(input.world_position, n, light_color.w), occ, light_color.w, shade);
    if (env_clusters.w > 0.5)
        lit += base * point_lights(input.world_position, n, lamps, light_color.w) * occ.y;
    lit = env_rim_light(lit, base, n, input.world_position, light_color.w, shade);
    if (flash.w > 0.0 && input.world_position.y < tint.a && abs(n.y) < 0.9)
    {
        // A level's walls under its height are lacquered: the flatter one looks along them, the more they show of the floor,
        // of what is level with them and of what is above.
        float3 to_eye = normalize(env_camera.xyz - input.world_position);
        float3 seen_way = reflect(-to_eye, n);
        float3 seen = lerp(flash.rgb, dissolve.rgb, smoothstep(-0.10, 0.02, seen_way.y));
        seen = lerp(seen, dissolve_color.rgb, smoothstep(0.06, 0.34, seen_way.y));
        float flat_on = 1.0 - saturate(dot(n, to_eye));
        lit = lerp(lit, seen, min(flash.w * flat_on * flat_on * flat_on * flat_on, 0.5));
        lit += dissolve_axis.w * (0.35 + 0.65 * flat_on) * lamp_gleam(input.world_position, seen_way, dissolve_axis.xyz, probe_xn.xyz) * probe_yp.rgb;
    }
    // both grids: the level's own spacing (its grid_major), else Environment3D's (GridAcross, GridUp)
    if (light_direction.w > 0.0)
        lit *= 1.0 - (opaque_mesh && surface.y > 0.0 ? grid_lines_major(input.world_position, n, surface.y) : env_grid(input.world_position, n)) * light_direction.w;
    float3 rgb = env_emissive(lit, input.color.rgb, input.emission);
    rgb = env_finish(rgb, input.world_position, input.emission);
    return float4(rgb, opaque_mesh ? 1.0 : input.color.a);
}
