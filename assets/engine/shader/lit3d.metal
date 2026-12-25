//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Flat lit opaque shader for MeshVertex3D (Metal twin of lit3d.hlsl).

#define LIGHTING3D_SHAFTS
#define LIGHTING3D_SSAO
#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SHADOW_BLOCKS
#define LIGHTING3D_CAPSULES
#include "lighting3d.metali"
#include "cloth3d.hlsli"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 light_direction;     // xyz: direction the light travels; w: grid strength
    float4 light_color;         // rgb
    float4 ambient;             // rgb: sky ambient; a: ground ambient scale
    float4 tint;                // a level's (Shapes3D.LevelUpper): rgb: what the light over a height is multiplied with; a: that height, 0: none, and a little of it falls on what is up to 2.8 m lower (lit3d_textured has its own; Lit3DParams up to surface)
    float4 flash;
    float4 dissolve;
    float4 dissolve_axis;
    float4 dissolve_color;
    float4 surface;             // x: 1 = a mesh asset or level, drawn opaque (alpha 1), 0 = the vertex colour's alpha (immediate shapes); y: with x 1, metres between a level's strong grid lines (0: the plain grid); z: 1 = a level with baked light, read at light_uv; w: that light texture's scale
    float4 probe_xp;            // the baked light of open air round the draw's middle (BakedLight3D): from +x; w: 1 = there is any
    float4 probe_xn;            // ... from -x, and so on
    float4 probe_yp;
    float4 probe_yn;
    float4 probe_zp;
    float4 probe_zn;
    float4 probe_lamps;         // how much of each lamp channel gets there
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    float3 normal [[attribute(1)]];
    float2 uv0 [[attribute(3)]];
    float4 color [[attribute(4)]];
    float emission [[attribute(14)]];
    float4 uv12 [[attribute(15)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float3 world_normal;
    float3 world_position;
    float4 color;
    float emission;
    float2 light_uv;
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    float3 pos = cloth_position(input.position, input.normal, input.uv0, globals.time);
    VertexOutput output;
    output.position = globals.projection * float4(pos, 1.0);
    output.world_normal = (globals.normal_to_world * float4(input.normal, 0.0)).xyz;
    output.world_position = (globals.model * float4(pos, 1.0)).xyz;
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
static float grid_set(float3 p, float3 px, float3 use, float spacing, float width)
{
    float3 half_line = max(float3(width * 0.5), 0.75 * px);
    float3 dist = abs(fract(p / spacing + 0.5) - 0.5) * spacing;
    float3 lines = saturate((half_line - dist) / px + 0.5) * smoothstep(float3(4.0), float3(12.0), spacing / px) * use;
    return max(lines.x, max(lines.y, lines.z));
}

static float grid_lines_major(float3 p, float3 n, float major)
{
    float3 dx = dfdx(p);
    float3 dy = dfdy(p);
    float3 px = max(sqrt(dx * dx + dy * dy), float3(1e-5));
    float3 a = abs(n);
    float3 use = float3(1.0);
    if (a.y >= max(a.x, a.z)) use.y = 0.0;
    else if (a.x >= a.z - 1e-3) use.x = 0.0;
    else use.z = 0.0;
    return max(grid_set(p, px, use, 1.0, 0.02) * 0.5, grid_set(p, px, use, major, 0.05));
}

// Banks of lamps in satin lacquer: each an upright streak, narrow across and long up and down, that slides along the wall as one
// goes. Two banks, each of them four times: mirrored over the field's length and over its width.
static float lamp_gleam(float3 p, float3 seen_way, float3 lamp_a, float3 lamp_b)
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

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        constant Environment& environment [[buffer(2)]],
                        texture2d<float> light_data [[texture(7)]],
                        depth2d<float> shadow_map [[texture(8)]],
                        sampler shadow_sampler [[sampler(9)]],
                        depth2d<float> shadow_base [[texture(11)]],
                        texture2d<float> shadow_blocks [[texture(4)]],
                        constant Capsules& capsules [[buffer(3)]],
                        texture2d<float> baked_light [[texture(12)]],
                        sampler baked_sampler [[sampler(13)]],
                        texture2d<float> baked_lamps [[texture(14)]],
                        texture2d<float> sun_shafts [[texture(15)]],
                        texture2d<float> ssao_texture [[texture(5)]])
{
    float3 n = normalize(input.world_normal);
    float ndl = saturate(dot(n, -globals.light_direction.xyz));
    float hemi = n.y * 0.5 + 0.5;
    float3 amb = globals.ambient.rgb * mix(globals.ambient.a, 1.0, hemi);
    bool opaque_mesh = globals.surface.x > 0.5;
    float2 occ = float2(1.0, 1.0);      // occlusion (lighting3d.hlsli): x on the ambient, y on direct light
    // The light that does not come straight from the sun or a lamp: the environment's ambient, or a
    // level's baked light, or what its probes say where this stands (lighting3d.hlsli).
    float3 shade = env_ambient(environment, n);
    float4 lamps = float4(1.0, 1.0, 1.0, 1.0);
    if (globals.surface.z > 0.5)
    {
        shade = baked_light.sample(baked_sampler, input.light_uv, level(0.0)).rgb * globals.surface.w;
        lamps = baked_lamps.sample(baked_sampler, input.light_uv, level(0.0));
    }
    else if (globals.probe_xp.w > 0.5)
    {
        shade = baked_cube(n, globals.probe_xp, globals.probe_xn, globals.probe_yp, globals.probe_yn, globals.probe_zp, globals.probe_zn);
        lamps = globals.probe_lamps;
    }
    if (globals.light_color.w <= 0.0)
        occ *= env_capsule_occlusion(environment, capsules, input.world_position, n);      // the characters' contact shadows on the world
    occ.x *= env_ssao(environment, ssao_texture, input.position);   // what moves, on the ambient alone (Ssao3D)
    float3 base = input.color.rgb;
    float upper = globals.tint.a > 0.0 ? max(smoothstep(globals.tint.a, globals.tint.a + 0.3, input.world_position.y), 0.45 * smoothstep(globals.tint.a - 2.8, globals.tint.a, input.world_position.y)) : 0.0;
    base *= mix(float3(1.0), globals.tint.rgb, upper);
    float3 lit = base * (amb * occ.x + globals.light_color.rgb * ndl * occ.y + env_low_light(environment, n.xz) * upper);
    if (env_active(environment))
        lit += env_surface_ao(environment, base, n, env_sun_shadow_skin(environment, shadow_map, shadow_base, shadow_blocks, shadow_sampler, input.world_position, n, globals.light_color.w), occ, globals.light_color.w, shade);
    if (environment.env_clusters.w > 0.5)
        lit += base * point_lights(environment, light_data, input.world_position, n, lamps, globals.light_color.w) * occ.y;
    lit = env_rim_light(environment, lit, base, n, input.world_position, globals.light_color.w, shade);
    if (globals.flash.w > 0.0 && input.world_position.y < globals.tint.a && abs(n.y) < 0.9)
    {
        // A level's walls under its height are lacquered: the flatter one looks along them, the more they show of the floor,
        // of what is level with them and of what is above.
        float3 to_eye = normalize(environment.env_camera.xyz - input.world_position);
        float3 seen_way = reflect(-to_eye, n);
        float3 seen = mix(globals.flash.rgb, globals.dissolve.rgb, smoothstep(-0.10, 0.02, seen_way.y));
        seen = mix(seen, globals.dissolve_color.rgb, smoothstep(0.06, 0.34, seen_way.y));
        float flat_on = 1.0 - saturate(dot(n, to_eye));
        lit = mix(lit, seen, min(globals.flash.w * flat_on * flat_on * flat_on * flat_on, 0.5));
        lit += globals.dissolve_axis.w * (0.35 + 0.65 * flat_on) * lamp_gleam(input.world_position, seen_way, globals.dissolve_axis.xyz, globals.probe_xn.xyz) * globals.probe_yp.rgb;
    }
    // both grids: the level's own spacing (its grid_major), else Environment3D's (GridAcross, GridUp)
    if (globals.light_direction.w > 0.0)
        lit *= 1.0 - (opaque_mesh && globals.surface.y > 0.0 ? grid_lines_major(input.world_position, n, globals.surface.y) : env_grid(environment, input.world_position, n)) * globals.light_direction.w;
    float3 rgb = env_emissive(lit, input.color.rgb, input.emission);
    rgb = env_finish(environment, rgb, input.world_position, input.emission, sun_shafts, baked_sampler);
    return float4(rgb, opaque_mesh ? 1.0 : input.color.a);
}
