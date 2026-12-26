//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  lit3d_textured for SkinnedMesh assets (Metal twin of lit3d_skinned.hlsl): each vertex is
//  moved by up to four joints of the draw's joint palette row (texture 5, three texels per
//  joint), then lit and textured like lit3d_textured. The dissolve is only in the variant
//  lit3d_skinned_dissolve.metal (LIT3D_DISSOLVE): a shader that can discard loses hidden
//  surface removal and early depth testing on every pixel it draws.

#define LIGHTING3D_SHAFTS
#define LIGHTING3D_SSAO
#define LIGHTING3D_SHAFTS_SHARE 0.35
#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SHADOW_BLOCKS
#include "../../engine/shader/lighting3d.metali"
#ifdef LIT3D_DISSOLVE
#include "dissolve3d.metali"
#endif

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
    float4x4 model;             // byte 144
    float4 light_direction;     // xyz: direction the light travels (zero: default light); w: unused
    float4 light_color;         // rgb
    float4 ambient;             // rgb: sky ambient; a: ground ambient scale
    float4 tint;                // rgb: tint color; a: how far the base color moves toward base * tint
    float4 flash;               // rgb: hit flash color; a: how far the finished color moves to it (Shapes3D.Flash)
    float4 dissolve;            // x: amount (0 off), y: edge width, z: noise cells per object unit, w: gradient share (Shapes3D.Dissolve, dissolve3d.metali)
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
    float4 shine;               // the palette's materials (SkinnedLit3DParams.Shine, after the skin; Shapes3D.Shine): xyz the point the draw's view and lamps are taken from, w its strength (0: none)
    float4 rim_from;            // xyz the one point the rim takes the way to the camera from, w 1; 0: each pixel its own (Shapes3D.RimEven)
};

struct VertexInput
{
    float3 position [[attribute(0)]];
    float3 normal [[attribute(1)]];
    float2 uv0 [[attribute(3)]];
    float4 color [[attribute(4)]];
    int4 joints [[attribute(5)]];           // each: the joint in the lowest byte, then the normal's own joint and weight of 255 (SkinnedVertex3D)
    float4 weights [[attribute(6)]];
};

struct VertexOutput
{
    float4 position [[position]];
    float3 world_normal;
    float2 uv;
    float4 color;
    float3 world_position;
#ifdef LIT3D_DISSOLVE
    float3 object_position;     // the bind pose (the dissolve's space)
#endif
};

static void accumulate(texture2d<float> palette, int row, int joint, float weight, float4 p, float4 n, thread float3& position, thread float3& normal)
{
    if (weight <= 0.0)
        return;
    float4 c0 = palette.read(uint2(joint * 3 + 0, row));
    float4 c1 = palette.read(uint2(joint * 3 + 1, row));
    float4 c2 = palette.read(uint2(joint * 3 + 2, row));
    position += weight * float3(dot(c0, p), dot(c1, p), dot(c2, p));
    normal += weight * float3(dot(c0, n), dot(c1, n), dot(c2, n));
}

// A normal by one joint of its own set (SkinnedMesh.SkinNormal sums the same): one for a whole plane.
static float3 turned(texture2d<float> palette, int row, int packed_joint, float4 n)
{
    int weight = (packed_joint >> 16) & 255;
    if (weight == 0)
        return float3(0.0, 0.0, 0.0);
    uint at = uint((packed_joint >> 8) & 255) * 3;
    return (float(weight) / 255.0) * float3(dot(palette.read(uint2(at, row)), n), dot(palette.read(uint2(at + 1, row)), n), dot(palette.read(uint2(at + 2, row)), n));
}

vertex VertexOutput vs_main(VertexInput input [[stage_in]],
                            constant Globals& globals [[buffer(0)]],
                            texture2d<float> joint_palette [[texture(5)]])
{
    int row = (int)globals.skin.x;
    float4 p = float4(input.position, 1.0);
    float4 n = float4(input.normal, 0.0);
    float3 position = float3(0.0, 0.0, 0.0);
    float3 normal = float3(0.0, 0.0, 0.0);
    accumulate(joint_palette, row, input.joints.x & 255, input.weights.x, p, n, position, normal);
    accumulate(joint_palette, row, input.joints.y & 255, input.weights.y, p, n, position, normal);
    accumulate(joint_palette, row, input.joints.z & 255, input.weights.z, p, n, position, normal);
    accumulate(joint_palette, row, input.joints.w & 255, input.weights.w, p, n, position, normal);
    if (globals.skin.y > 0.5 && input.joints.x > 255)
        normal = turned(joint_palette, row, input.joints.x, n) + turned(joint_palette, row, input.joints.y, n) + turned(joint_palette, row, input.joints.z, n) + turned(joint_palette, row, input.joints.w, n);

    VertexOutput output;
    output.position = globals.projection * float4(position, 1.0);
    output.world_normal = (globals.normal_to_world * float4(normal, 0.0)).xyz;
    output.uv = input.uv0 + float2(0.0, globals.surface.w);
    output.color = input.color;
    output.world_position = (globals.model * float4(position, 1.0)).xyz;
#ifdef LIT3D_DISSOLVE
    output.object_position = input.position;
#endif
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        constant Environment& environment [[buffer(2)]],
                        texture2d<float> base_color_texture [[texture(1)]],
                        sampler base_color_sampler [[sampler(2)]],
                        texture2d<float> light_data [[texture(7)]],
                        depth2d<float> shadow_map [[texture(8)]],
                        sampler shadow_sampler [[sampler(9)]],
                        depth2d<float> shadow_base [[texture(11)]],
                        texture2d<float> shadow_blocks [[texture(15)]],
                        texture2d<float> sun_shafts [[texture(12)]],
                        sampler sun_shafts_sampler [[sampler(13)]],
                        texture2d<float> ssao_texture [[texture(14)]])
{
#ifdef LIT3D_DISSOLVE
    // A dissolve (Shapes3D.Dissolve): cut before anything is lit.
    float dissolve_v = 1.0;
    if (globals.dissolve.x > 0.0)
    {
        dissolve_v = dissolve_value(input.object_position, globals.dissolve, globals.dissolve_axis);
        if (dissolve_v < dissolve_cut(globals.dissolve) - globals.dissolve.y)
            discard_fragment();
    }
#endif

    float3 light_dir = globals.light_direction.xyz;
    float3 light_rgb = globals.light_color.rgb;
    float4 amb = globals.ambient;
    if (dot(light_dir, light_dir) < 1e-8 && !env_active(environment))
    {
        light_dir = normalize(float3(-0.35, -1.0, -0.55));
        light_rgb = float3(0.75, 0.72, 0.66);
        amb = float4(0.42, 0.46, 0.52, 0.55);
    }

    float4 base = base_color_texture.sample(base_color_sampler, input.uv);
    float gloss = (1.0 - base.a) * globals.surface.z;     // lighting3d.metali env_gloss
    base *= input.color;
    base.rgb *= mix(float3(1.0, 1.0, 1.0), globals.tint.rgb, saturate(globals.tint.a));

    float3 n = normalize(input.world_normal);
    float spread = gloss_spread(n, input.world_position);
    float ndl = saturate(dot(n, -light_dir));
    float hemi = n.y * 0.5 + 0.5;
    // Occlusion (lighting3d.hlsli occ): x on the ambient, y on direct light; open = (1, 1).
    float2 occ = float2(1.0, 1.0);
    occ.x *= env_ssao(environment, ssao_texture, input.position);   // what moves, on the ambient alone (Ssao3D; 1 on a body unless asked)
    // The light that does not come straight from the sun or a lamp: the environment's ambient, or
    // what the level's probes say where this stands (BakedLight3D, lighting3d.hlsli).
    float3 shade = env_own_colours(environment, env_ambient(environment, n));
    float4 lamps = float4(1.0, 1.0, 1.0, 1.0);
    BakedProbe probe;
    probe.on = globals.probe_xp.w > 0.5;
    probe.key = float3(0.0, 0.0, 0.0);
    if (probe.on)
    {
        shade = baked_cube(n, globals.probe_xp, globals.probe_xn, globals.probe_yp, globals.probe_yn, globals.probe_zp, globals.probe_zn);
        probe.key = baked_key(environment, globals.probe_xp, globals.probe_xn, globals.probe_yp, globals.probe_yn, globals.probe_zp, globals.probe_zn);
        lamps = globals.probe_lamps;
    }
    float3 lit = base.rgb * (amb.rgb * mix(amb.a, 1.0, hemi) * occ.x + light_rgb * ndl * occ.y);
    float sun_shadow = 1.0;
    float3 to_sun = -light_dir;
    float3 sun = light_rgb;
    if (env_active(environment))
    {
        sun_shadow = env_sun_shadow_skin(environment, shadow_map, shadow_base, shadow_blocks, shadow_sampler, input.world_position, n, globals.light_color.w);
        to_sun = -environment.env_sun_direction.xyz;
        sun = environment.env_sun_color.rgb * sun_shadow;
        lit += env_surface_shade_ao(environment, base.rgb, n, sun_shadow, occ, globals.light_color.w,
            env_character_shade(environment, shadow_map, shadow_base, shadow_sampler, input.world_position, globals.light_color.w, globals.surface.y), shade, probe);   // in the sun's shadow it keeps its form
    }
    if (environment.env_clusters.w > 0.5)
        lit += base.rgb * point_lights(environment, light_data, input.world_position, n, lamps, globals.light_color.w) * occ.y;
    // The palette's materials, on a draw that asks (Materials3D): the highlights.
    if (globals.shine.w > 0.0 && dot(environment.env_material_on, float4(1.0, 0.0, 0.0, 1.0)) > 0.0)
    {
        if (environment.env_material_on.w > 0.5)
            return float4(env_material_facet(environment, n, input.uv), 1.0);
        lit += env_material_light(environment, light_data, env_material(environment, input.uv), base.rgb, n, globals.shine, sun_shadow,
            lamps, globals.light_color.w);
    }
    lit = env_rim_light(environment, lit, base.rgb, n, input.world_position, globals.light_color.w, shade, globals.rim_from);
    lit = env_gloss(environment, lit, base.rgb, n, input.world_position, gloss, spread, to_sun, sun, occ);
    float3 rgb = lit;
    rgb = env_finish(environment, rgb, input.world_position, 0.0, sun_shafts, sun_shafts_sampler);
    // A hit flash (Shapes3D.Flash): toward its color, a little of the sun's shape kept.
    float flash_form = 0.8 + 0.2 * saturate(dot(n, -light_dir));
    rgb = mix(rgb, globals.flash.rgb * flash_form, saturate(globals.flash.a));
#ifdef LIT3D_DISSOLVE
    if (globals.dissolve.x > 0.0)
        rgb = dissolve_shade(rgb, dissolve_v, globals.dissolve, globals.dissolve_color);
#endif
    return float4(rgb, 1.0);
}
