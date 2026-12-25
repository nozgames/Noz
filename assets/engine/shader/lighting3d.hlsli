//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shared 3D lighting for lit shaders: the level environment (sun, hemisphere ambient, fog,
//  color grade; Environment3D.cs) and clustered point/spot lights (Lights3D.cs).
//
//  A shader that uses it declares the two bindings in its own source (the editor reads
//  bindings from the shader file, not from includes), after its other bindings, then
//  includes this file:
//
//      NOZ_UNIFORM(environment, 6)
//      NOZ_TEXTURE2D(light_data, 7)
//      #include "lighting3d.hlsli"
//
//  `environment` must be the shader's first named uniform (register b2). On the C# side the
//  draw binds Lights3D.Texture to light_data's texture slot (Shapes3D does).
//
//  Sun shadows (Shadows3D) are optional: a shader that takes them also declares, before the
//  include,
//      NOZ_TEXTURE_DEPTH(shadow_map, 8)
//      NOZ_SAMPLER(shadow_sampler, 9)
//      #define LIGHTING3D_SHADOWS
//  and, to know from one read where all is lit or all is dark (Shadows3D.Blocks.cs; without it
//  the same picture, slower),
//      #define LIGHTING3D_SHADOW_BLOCKS
//      NOZ_TEXTURE2D(shadow_blocks, <a free one>)
//  and multiplies the sun term by env_sun_shadow(world_position, n) (in uniform control flow:
//  it takes screen derivatives), or, when it draws characters too, by
//  env_sun_shadow_skin(world_position, n, draw_rim), the same where draw_rim is 0; Shapes3D
//  binds the shadow map to shadow_map's slot. Only the sun is shadowed: ambient (the level's
//  shadow color) and point lights are not.
//
//  In the pixel shader, with the world position and normal:
//      ndl = saturate(dot(n, -light));                            // per-draw light
//      if (env_active()) lit = env_surface(base, n, shadow) + base * (per-draw light);
//  With occlusion (occ, open = (1, 1): the contact shadows and the screen-space occlusion below),
//  the ambient times occ.x, every direct light (per-draw, sun through env_surface_ao, point
//  lights) times occ.y.
//      else              lit = (the shader's own light, unchanged);
//      lit += base * point_lights(world_position, n);
//      rgb = env_emissive(lit, color, emission);
//      rgb = env_finish(rgb, world_position, emission);   // fog and grade; identity without an environment
//
//  Characters in sun shadow (Environment3D.ShadeForm*): a character's draw (draw_rim > 0) asks
//  env_character_shade(world_position, draw_rim, reach) how far it stands in the sun's shadow and
//  passes that to env_surface_shade_ao in place of env_surface_ao: in shade a second, softer light
//  from the sun's side (lifted toward the sky) keeps its form.
//
//  Contact shadows (CapsuleShadows3D): a receiver (the world) also declares, before the include,
//      NOZ_UNIFORM(capsules, 10)
//      #define LIGHTING3D_CAPSULES
//  and multiplies its occ by env_capsule_occlusion(world_position, n) (ambient, and a share of
//  direct light) where draw_rim is 0: soft occlusion under and around the characters.
//
//  Screen-space occlusion from what moves (Ssao3D: characters, corpses, kegs on the world round
//  them): a shader that takes it declares, before the include,
//      NOZ_TEXTURE2D(ssao_texture, n)
//      #define LIGHTING3D_SSAO
//  and multiplies occ.x (the ambient alone: the environment's, the baked light, the probes;
//  never the sun, a lamp or emission) by env_ssao(the pixel's SV_Position); Shapes3D binds
//  Ssao3D's texture there, white when it is off.
//

#ifndef NOZ_LIGHTING3D_HLSLI
#define NOZ_LIGHTING3D_HLSLI

cbuffer environment : register(b2)
{
    float4 env_sun_direction;   // xyz: direction the sun's light travels; w: 1 = environment active
    float4 env_sun_color;       // rgb: color * intensity; w: 1 = fog on
    float4 env_ambient_up;      // rgb; w: sky zenith curve
    float4 env_ambient_down;    // rgb; w: cos of the sun disc radius
    float4 env_sky_zenith;      // rgb; w: sun glow
    float4 env_sky_horizon;     // rgb; w: saturation
    float4 env_sky_ground;      // rgb; w: fog sun scatter
    float4 env_fog_color;       // rgb; w: distance fog density (1/m)
    float4 env_fog;             // x: start (m), y: height fog density, z: height fog base (y), w: height falloff
    float4 env_grade;           // rgb: tint * exposure; w: 1 = sky on
    float4 env_camera;          // xyz: camera position; w: time (s)
    float4 env_clusters;        // x: tiles x, y: tiles y, z: slices, w: light count
    float4 env_cluster_depth;   // x: cluster near (m), y: slice scale, z: max lights per pixel, w: grade contrast
    float4x4 env_view_projection;
    float4 env_cloud_color;     // rgb: sunlit clouds; w: coverage
    float4 env_cloud_shade;     // rgb: shaded clouds; w: scale
    float4x4 env_shadow_matrix[4];  // world -> each cascade's light clip (Shadows3D)
    float4 env_shadow;          // x: strength (0 = no shadows), y: distance (view depth, m), z: cascade blend band, w: 1 = shadow_blocks is this frame's, + 2 the small filter, + 4 the single read (Shadows3D.Filter)
    float4 env_shadow_splits;   // far view depth of cascades 0..3
    float4 env_shadow_cascade[4];   // x: texel (m), y: depth range (m), z: normal offset (m), w: depth bias (depth units)
    float4 env_shadow_filter;   // x: smallest penumbra (m), y: largest (m), z: penumbra per meter of blocker distance, w: 1 / atlas width
    float4 env_shadow_tile[4]; // where each cascade, or each tile of the static scene's map, lies in its atlas: xy: first texel, z: texels a side, w: 1 / atlas height
    float4 env_shadow_static;  // x: 1 = the static scene's fixed map (Shadows3D.Static.cs; 0 = cascades), y: texels a pixel covers before the coarser tile, z: smallest filter half width (texels), w: width of the blend at a tile's edge (texels)
    uint4 env_shadow_live[4];  // a bit for each of 16 x 16 cells of a tile that the live map holds anything in: [0..1] tiles 0 and 1, [2..3] tile 2
    float4 env_shadow_skin;    // x: how far toward the sun a character's draw looks its shadow up (m, Shadows3D.OwnSkin; 0 = where it is); yzw: free
    // Look (LevelEnvironment's look fields; all zero but the knee = the plain look):
    float4 env_shade_tone;      // rgb: shadow tone (split-tone target); w: shade desaturation
    float4 env_tone;            // x: split-tone amount, y: share of a level lamp's colour cast characters lose (point_lights), z: tonemap knee, w: 1 = hue-preserving tonemap
    float4 env_sky_look;        // x: sky mid desaturation, y: sun disc tint, z: share of the ambient's and the sun's colour cast that models lose (env_own_colours), w: how much of the pale band over the horizon is left out
    // The rim on characters and held weapons (Environment3D.Rim*; zero = off):
    float4 env_rim;             // x: rim strength (0 = off), y: rim width (fresnel), z: rim floor (away from the backlight), w: how far the pale edge goes toward white
    // Screen-space occlusion from what moves (Ssao3D):
    float4 env_ssao_on;         // x: 1 = screen-space occlusion this frame (env_ssao), y, z: metres between the strong lines of env_grid, across and up (0: 4 and 3), w: 0 the occlusion at the scene's size, else at half (1 + 1 when the scene is an odd number across + 2 when down)
    // Characters in sun shadow (Environment3D.ShadeForm*; zero = off):
    float4 env_shade_form;      // x: strength of the shade light (0 = off), y: its lift from the sun's direction toward straight up (0..1), z: warmth (0 the sky's ambient colour .. 1 the sun's), w: reach (m) when a draw gives none
    // The sun in the air (SunShafts3D; zero = off):
    float4 env_shafts;          // rgb: their light; w: how far they reach (m), 0 = off
    float4 env_shafts_look;     // x: haze a metre of sun, y: metres of shade before a sunny stretch that show half of it, z: how much they gather toward the sun, w: what that is where the view turns away from it (none from there)
    float4 env_sky_low;         // rgb: the last light low in the sky (0 = none); w: where, radians round Y from -Z to -X
    float4 env_sky_low_look;    // x: how high it reaches (the sine of the angle), y: how much of it falls on the level above Shapes3D.LevelUpper, z: 1 = grain on the sky
    // The palette's materials (Materials3D; zero = off):
    float4 env_material_on;     // x: the sun's and the lamps' shine (0 off), yz: free, w: 1 = facets drawn as ids
    float4 env_material_shape;  // x: highlight power at tight 0, y: at tight 1, z: columns of the palette's gradients, w: its rows
    uint4 env_materials[32];    // a slot's material, shine | metal << 8 | tight << 16, four slots a uint4 (MATERIAL_SLOTS)
};

#define LIGHT_TEXTURE_WIDTH 1024u
#define LIGHT_CLUSTER_ROW 1u
#define LIGHT_INDEX_ROW 3u
// Wrapped diffuse for point lights: softer, rounder pools that suit the flat-color art.
#define LIGHT_WRAP 0.3

bool env_active()
{
    return env_sun_direction.w > 0.5;
}

// The way the sky's last light comes from, flat on the ground.
float2 env_low_from()
{
    return float2(-sin(env_sky_low.w), -cos(env_sky_low.w));
}

// What of it falls on the high parts of a level that face it (lit3d).
float3 env_low_light(float2 facing)
{
    return env_sky_low.rgb * (env_sky_low_look.y * saturate(dot(facing, env_low_from())));
}

float3 env_ambient(float3 n)
{
    return lerp(env_ambient_down.rgb, env_ambient_up.rgb, n.y * 0.5 + 0.5);
}

// A model (lit3d_textured, lit3d_skinned) keeps its own colours in a place whose light has one: the ambient and
// the sun lose this share of their colour cast on it (env_sky_look.z). What is left is the mean of its
// channels, not its luminance: a violet light's luminance is low, and everybody would stand darker in it.
float3 env_own_colours(float3 light)
{
    float white = dot(light, float3(1.0, 1.0, 1.0) / 3.0);
    return lerp(light, float3(white, white, white), env_sky_look.z);
}

float3 env_sun(float3 n)
{
    return env_sun_color.rgb * saturate(dot(n, -env_sun_direction.xyz));
}

// Baked light (docs/BakedLight.md) in place of the environment's two ambient colours: the
// level's own surfaces read it from textures (lit3d), everything else has it in its draw's
// parameters, from the probes round its middle (BakedLight3D): the light from six sides, and how
// much of each lamp channel gets there (point_lights).
struct BakedProbe
{
    bool on;        // this draw has it
    float3 key;     // the light from the side the shade form comes from (env_surface_shade_ao)
};

// Six sides by the normal's share of each (an ambient cube).
float3 baked_cube(float3 n, float4 xp, float4 xn, float4 yp, float4 yn, float4 zp, float4 zn)
{
    float3 n2 = n * n;
    return (n.x < 0.0 ? xn.rgb : xp.rgb) * n2.x + (n.y < 0.0 ? yn.rgb : yp.rgb) * n2.y + (n.z < 0.0 ? zn.rgb : zp.rgb) * n2.z;
}

// What a thing in the shade has from its brightest sides: the middle of the cube's light from
// the sun's side lifted toward the sky, warmed as the shade form is, the luminance kept.
float3 baked_key(float4 xp, float4 xn, float4 yp, float4 yn, float4 zp, float4 zn)
{
    float3 d = normalize(lerp(-env_sun_direction.xyz, float3(0.0, 1.0, 0.0), env_shade_form.y));
    float3 light = baked_cube(d, xp, xn, yp, yn, zp, zn);
    float3 warm = env_sun_color.rgb / max(dot(env_sun_color.rgb, float3(0.2126, 0.7152, 0.0722)), 1e-3);
    return light * lerp(float3(1.0, 1.0, 1.0), warm, env_shade_form.z);
}

// The shade sees the base partly desaturated (the level's shade desaturation), so shadows lean
// to the ambient's hue.
float3 env_shade_base(float3 base, float draw_rim)
{
    float luma = dot(base, float3(0.2126, 0.7152, 0.0722));
    return lerp(base, float3(luma, luma, luma), env_shade_tone.w);
}

// Rim: light wrapping round the silhouette of a draw that asks for it (Shapes3D.Rim:
// characters and held weapons). Continuous, no band: it rises smoothly where the surface
// grazes the view (fresnel from 1 - width to 1), strongest when the camera looks toward the sun
// (backlight), with a floor elsewhere. It does not add light: the pixel moves toward the colour
// the surface would have fully sunlit, so a rim on a lit surface barely changes and on the
// shade side it lifts the edge; never a highlight. lit: the pixel's light so far. draw_rim:
// the draw's Shapes3D.Rim (light_color.w), 0 for the world: lit unchanged. Above 1 the draw has a pale edge
// too (1 to 2: how strong), for a body before a dark or busy ground.
#define RIM_PALE_NEAR 0.3
#define RIM_PALE_FAR 0.75
#define RIM_PALE_REACH 60.0
float3 env_rim_light(float3 lit, float3 base, float3 n, float3 world_position, float draw_rim, float3 shade)
{
    if (draw_rim <= 0.0 || env_rim.x <= 0.0)
        return lit;
    float3 to_camera = env_camera.xyz - world_position;
    float3 v = to_camera * rsqrt(max(dot(to_camera, to_camera), 1e-8));
    float fresnel = 1.0 - saturate(dot(n, v));
    float rim = smoothstep(1.0 - env_rim.y, 1.0, fresnel);
    float backlight = saturate(dot(-v, -env_sun_direction.xyz));    // 1: the camera looks into the sun
    float mask = lerp(env_rim.z, 1.0, backlight);
    float3 target = env_shade_base(base, draw_rim) * shade + base * env_own_colours(env_sun_color.rgb);
    lit = lerp(lit, max(lit, target), saturate(rim * mask * env_rim.x * min(draw_rim, 1.0)));
    float lift = draw_rim - 1.0;
    if (lift <= 0.0)
        return lit;
    // The pale edge: the draw's own colour made lighter, whichever way the light comes. A far body's edge is
    // thinner than a pixel, so it reaches further in there.
    float inward = lerp(RIM_PALE_NEAR, RIM_PALE_FAR, saturate(length(to_camera) / RIM_PALE_REACH));
    float3 pale = lerp(target, float3(1.0, 1.0, 1.0), env_rim.w);
    return lerp(lit, max(lit, pale), smoothstep(1.0 - inward, 1.0, fresnel) * saturate(lift));
}

// Light on a surface from the environment: ambient (the shade) plus the shadowed sun. The
// shade sees the base partly desaturated (shade desaturation), so every material's shadow
// leans to the ambient's hue (one uniform cool shade) instead of its own saturated dark.
float3 env_surface_ao(float3 base, float3 n, float sun_shadow, float2 occ, float draw_rim, float3 shade)
{
    float sun = saturate(dot(n, -env_sun_direction.xyz)) * sun_shadow;
    return env_shade_base(base, draw_rim) * shade * occ.x + base * env_sun_color.rgb * sun * occ.y;
}

float3 env_surface(float3 base, float3 n, float sun_shadow, float draw_rim = 0.0)
{
    return env_surface_ao(base, n, sun_shadow, float2(1.0, 1.0), draw_rim, env_ambient(n));
}

// The mean over a body of the shade form's light (key), taken back from the light it is made of.
#define SHADE_FORM_MEAN 0.3
// A character's light: env_surface_ao, plus the shade light where it stands in the sun's
// shadow (shaded: 0 in the sun .. 1 in shadow, env_character_shade; shade: the light it has there
// without the sun, the ambient's or the probes'). There the sun is gone and a character would
// be lit by the ambient alone, flat. The shade light keeps its form: a second light from the
// sun's side lifted toward the sky (env_shade_form.y), in the sky's ambient colour (warmed
// toward the sun's by env_shade_form.z), env_shade_form.x as strong, continuous like the sun,
// only where the sun isn't. Its lit side stays well under a sunlit one (and cool where the sun
// is warm), so the sun / shade line still reads on the body.
float3 env_surface_shade_ao(float3 base, float3 n, float sun_shadow, float2 occ, float draw_rim, float shaded, float3 shade, BakedProbe probe)
{
    float sun = saturate(dot(n, -env_sun_direction.xyz)) * sun_shadow;
    float3 key_dir = normalize(lerp(-env_sun_direction.xyz, float3(0.0, 1.0, 0.0), env_shade_form.y));
    float key = saturate(dot(n, key_dir));
    float amount = env_shade_form.x * shaded * saturate(1.0 - sun);
    float3 sun_color = env_own_colours(env_sun_color.rgb);
    float3 key_color = lerp(env_own_colours(env_ambient_up.rgb), sun_color, env_shade_form.z);
    if (probe.on)
    {
        // The probes say what light there is here: the form is made of it, not added to it.
        key_color = probe.key;
        shade *= 1.0 - SHADE_FORM_MEAN * amount;
    }
    float3 rgb = env_shade_base(base, draw_rim) * shade * occ.x + base * sun_color * sun * occ.y;
    return rgb + base * key_color * (key * amount * occ.y);
}

#ifdef LIGHTING3D_SHADOWS
// Sun shadows (Shadows3D.cs): four cascades side by side in one depth map, filtered smoothly
// and deterministically (no per-pixel noise or rotation, so no grain and nothing crawls).
//
// Around the pixel's shadow-map position, 16 gathers read an 8 x 8 block of depths. Each depth
// texel is a small square of "blocked or not"; the filter integrates a tent kernel over those
// squares, so the result is continuous as the surface or the camera moves by a fraction of a
// texel. The kernel's half width (1 .. 3.5 texels) comes from a blocker search over the same
// block: the average distance from blocker to receiver sets the penumbra, narrow at contact
// and growing slowly with distance (Shadows3D's MinPenumbra, PenumbraPerMeter, MaxPenumbra).
//
// Biases: every texel is compared against the receiver's plane at that texel (the plane from
// the screen derivatives of the world position, so it is the triangle actually drawn), plus
// a constant of about a texel and a normal offset of about a texel, both per cascade.
//
// With a static scene (env_shadow_static.x, Shadows3D.Static.cs) the matrices are not cascades but
// tiles that don't move: 0 and 1 the room at two texel sizes, 2 the whole level. The level is
// drawn in shadow_base, all that moves in shadow_map, texel for texel alike: the nearer depth of
// the two goes into the one filter. The tile comes from where the pixel is and from how many
// texels it covers, never from its distance or the way the camera looks.

#define SHADOW_CASCADES 4u

// Integral of a unit tent over [-1, t] (t clamped to -1 .. 1).
float shadow_tent_cdf(float t)
{
    t = clamp(t, -1.0, 1.0);
    return t < 0.0 ? 0.5 * (1.0 + t) * (1.0 + t) : 1.0 - 0.5 * (1.0 - t) * (1.0 - t);
}

// The shadow filter of the lower qualities (Shadows3D.Quality): no search for how far off the blocker is, so an
// edge is as soft everywhere. A tent 3 texels wide over 4 x 4 depths, 4 gathers in place of 16 (Medium), or the
// 2 x 2 depths round the pixel, one gather (`one`, Low). Compared with the receiver's plane like the full one.
float shadow_small(uint c, float2 tc, float z0, float2 slope, bool one)
{
    float4 tile = env_shadow_tile[c];
    float2 atlas = float2(env_shadow_filter.w, tile.w);
    uint2 cell = uint2(saturate(tc / tile.z) * 15.999);
    uint bit = cell.y * 16u + cell.x;
    bool moving = ((env_shadow_live[(c < 2u ? 0u : 2u) + (bit >> 7)][(bit >> 5) & 3u] >> (bit & 31u)) & 1u) != 0u;
    float2 base = floor(tc) - (one ? 0.0 : 1.0);
    float2 off = base - tc;         // the first texel's center from the pixel
    float4 wx;                      // how much each column counts, and each row
    float4 wy;
    if (one)
    {
        wx = float4(1.0 + off.x, -off.x, 0.0, 0.0);
        wy = float4(1.0 + off.y, -off.y, 0.0, 0.0);
    }
    else
    {
        float2 before = float2(shadow_tent_cdf((off.x - 0.5) / 1.5), shadow_tent_cdf((off.y - 0.5) / 1.5));
        [unroll]
        for (uint k = 0; k < 4; k++)
        {
            float2 upto = float2(shadow_tent_cdf((off.x + k + 0.5) / 1.5), shadow_tent_cdf((off.y + k + 0.5) / 1.5));
            wx[k] = upto.x - before.x;
            wy[k] = upto.y - before.y;
            before = upto;
        }
    }
    float4 zx = slope.x * (off.x + float4(0.0, 1.0, 2.0, 3.0));
    float4 zy = slope.y * (off.y + float4(0.0, 1.0, 2.0, 3.0));
    float lit = 0.0;
    [unroll]
    for (uint g = 0; g < 4; g++)
    {
        uint i = (g & 1u) * 2u;
        uint j = (g >> 1) * 2u;
        [branch]
        if (g == 0u || !one)
        {
            float2 at = (tile.xy + base + 1.0 + float2(i, j)) * atlas;
            float4 depth = shadow_base().GatherRed(shadow_sampler(), at);
            if (moving)
                depth = max(depth, shadow_map().GatherRed(shadow_sampler(), at));
            float4 z = z0 + float4(zx[i] + zy[j + 1], zx[i + 1] + zy[j + 1], zx[i + 1] + zy[j], zx[i] + zy[j]);
            float4 w = float4(wx[i] * wy[j + 1], wx[i + 1] * wy[j + 1], wx[i + 1] * wy[j], wx[i] * wy[j]);
            lit += dot(w, step(z, 1.0 - depth));
        }
    }
    return saturate(lit);
}

// 1 lit .. 0 in shadow, from cascade c, or tile c of the fixed map. dpdx, dpdy: screen derivatives
// of the world position.
float shadow_cascade(uint c, float3 world_position, float3 n, float ndl, float3 dpdx, float3 dpdy)
{
    float4 cascade = env_shadow_cascade[c];     // texel (m), depth range (m), normal offset (m), depth bias
    float4x4 light = env_shadow_matrix[c];
    float4 tile = env_shadow_tile[c];
    float res = tile.z;

    float3 p = world_position + n * (cascade.z * (0.5 + sqrt(saturate(1.0 - ndl * ndl))));
    float3 s = mul(light, float4(p, 1.0)).xyz;
    float2 tc = float2(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5) * res - 0.5;     // texel centers at integers
    float z0 = s.z - cascade.w;

    // Receiver plane: depth change per texel of offset in the map.
    float3 sx = mul(light, float4(dpdx, 0.0)).xyz;
    float3 sy = mul(light, float4(dpdy, 0.0)).xyz;
    float2 ux = float2(sx.x, -sx.y) * (0.5 * res);
    float2 uy = float2(sy.x, -sy.y) * (0.5 * res);
    float det = ux.x * uy.y - ux.y * uy.x;
    float2 slope = abs(det) > 1e-8 ? float2(sx.z * uy.y - ux.y * sy.z, ux.x * sy.z - uy.x * sx.z) / det : float2(0.0, 0.0);
    // At most a 76 degree slope (tan 4): steeper, and the sun barely lights the surface anyway.
    // In the fixed map 86 degrees: its texels are small enough for what is cast on such a wall to show.
    float max_slope = (env_shadow_static.x > 0.0 ? 14.0 : 4.0) * cascade.x / cascade.y;
    float slope_len = length(slope);
    if (slope_len > max_slope)
        slope *= max_slope / slope_len;

    // The 8 x 8 block of texels base .. base + 7 (cell k's center is k texels from base).
    float2 base = floor(tc) - 3.0;
    float2 off = base - tc;                     // offset of cell 0's center from the pixel (texels)
    float2 origin = tile.xy + base + 1.0;
    float2 atlas = float2(env_shadow_filter.w, tile.w);

#ifdef LIGHTING3D_SHADOW_BLOCKS
    // Wholly lit or wholly in shadow, told by what the map holds round this block (Shadows3D.Blocks.cs): a plane its
    // depths lie near, and how far from it at most. That plane against the receiver's: the difference is a plane too, so
    // its least and its greatest over the block are at corners. The filter below would say the same; this leaves its
    // gathers. The margin is for rounding: a tenth of a millimetre and less.
    int2 first_texel = int2(tile.xy + base);
    int2 block = first_texel >> 3;
    if ((uint(env_shadow.w) & 1u) != 0u && all(first_texel >= 0) && all(block < (int2(round(1.0 / atlas)) >> 3)))
    {
        float4 held = shadow_blocks().Load(int3(block, 0));
        float2 rise = (slope - held.xy) * 7.0;
        float first = z0 + dot(slope, off) - dot(held.xy, float2(first_texel - block * 8));     // at the block's first texel
        if (first + max(rise.x, 0.0) + max(rise.y, 0.0) < held.z - 1.0e-6)
            return 1.0;
        if (first + min(rise.x, 0.0) + min(rise.y, 0.0) > held.w + 1.0e-6)
            return 0.0;
    }
#endif

    [branch]
    if (env_shadow.w >= 2.0)
        return shadow_small(c, tc, z0, slope, env_shadow.w >= 4.0);

    Texture2D<float> map = shadow_map();
    Texture2D<float> base_map = shadow_base();
    SamplerState point_sampler = shadow_sampler();

    float zx[8];
    float zy[8];
    [unroll]
    for (uint k = 0; k < 8; k++)
    {
        zx[k] = slope.x * (off.x + k);
        zy[k] = slope.y * (off.y + k);
    }

    // Depths, in cell order: d[j * 4 + i] holds cells (2i, 2j) w, (2i+1, 2j) z, (2i, 2j+1) x, (2i+1, 2j+1) y.
    // The map is reversed-Z like every depth target (Shadows3D); 1 - depth is the standard 0..1
    // depth of env_shadow_matrix that everything here compares with.
    // shadow_base is the map that is always read: the fixed one, or the cascades'. The fixed map
    // and the live one match texel for texel, so the nearer of the two counts (reversed: the
    // larger); the live one is read only in the cells something was drawn in (none with cascades),
    // gather by gather: two whole blocks of depths at once cost every lit pixel registers.
    uint2 cell = uint2(saturate(tc / res) * 15.999);
    uint bit = cell.y * 16u + cell.x;
    bool moving = ((env_shadow_live[(c < 2u ? 0u : 2u) + (bit >> 7)][(bit >> 5) & 3u] >> (bit & 31u)) & 1u) != 0u;
    float4 d[16];
    [unroll]
    for (uint g = 0; g < 16; g++)
    {
        float2 at = (origin + float2((g & 3u) * 2.0, (g >> 2) * 2.0)) * atlas;
        float4 depth = base_map.GatherRed(point_sampler, at);
        [branch]
        if (moving)
            depth = max(depth, map.GatherRed(point_sampler, at));
        d[g] = 1.0 - depth;
    }

    // Blocker search over the block (tent of half width 3.5 texels).
    float wx[8];
    float wy[8];
    float prev_x = shadow_tent_cdf((off.x - 0.5) / 3.5);
    float prev_y = shadow_tent_cdf((off.y - 0.5) / 3.5);
    [unroll]
    for (uint k2 = 0; k2 < 8; k2++)
    {
        float nx = shadow_tent_cdf((off.x + k2 + 0.5) / 3.5);
        float ny = shadow_tent_cdf((off.y + k2 + 0.5) / 3.5);
        wx[k2] = nx - prev_x;
        wy[k2] = ny - prev_y;
        prev_x = nx;
        prev_y = ny;
    }
    float blocked = 0.0;
    float blocker_distance = 0.0;
    [unroll]
    for (uint b = 0; b < 16; b++)
    {
        uint i0 = (b & 3u) * 2u;
        uint j0 = (b >> 2) * 2u;
        float4 z = z0 + float4(zx[i0] + zy[j0 + 1], zx[i0 + 1] + zy[j0 + 1], zx[i0 + 1] + zy[j0], zx[i0] + zy[j0]);
        float4 w = float4(wx[i0] * wy[j0 + 1], wx[i0 + 1] * wy[j0 + 1], wx[i0 + 1] * wy[j0], wx[i0] * wy[j0]);
        float4 wb = w * (1.0 - step(z, d[b]));
        blocked += dot(wb, 1.0);
        blocker_distance += dot(wb, z - d[b]);
    }
    if (blocked < 1e-4)
        return 1.0;
    if (blocked > 0.9999)
        return 0.0;

    float meters = blocker_distance / blocked * cascade.y;
    float width = clamp(env_shadow_filter.x + meters * env_shadow_filter.z, env_shadow_filter.x, env_shadow_filter.y);
    // At least env_shadow_static.z texels each side (Shadows3D.MinFilterTexels): coarser maps more,
    // so their texel steps stay blurred instead of showing as blocks.
    float h = clamp(0.5 * width / cascade.x, env_shadow_static.z, 3.5);
    float2 hh = float2(h, h);
    if (env_shadow_static.x > 0.0)
    {
        // A pixel that covers more than that is filtered over what it covers. On a surface the sun
        // only grazes a texel is drawn out into a long stripe, so its steps show as teeth along a
        // straight edge unless the filter is wider.
        float least = max(h, lerp(2.5, 1.0, saturate(ndl * 2.5 - 0.875)));
        hh = clamp(max(max(hh, least), 0.5 * (abs(ux) + abs(uy))), h, 3.5);
    }

    prev_x = shadow_tent_cdf((off.x - 0.5) / hh.x);
    prev_y = shadow_tent_cdf((off.y - 0.5) / hh.y);
    [unroll]
    for (uint k3 = 0; k3 < 8; k3++)
    {
        float nx = shadow_tent_cdf((off.x + k3 + 0.5) / hh.x);
        float ny = shadow_tent_cdf((off.y + k3 + 0.5) / hh.y);
        wx[k3] = nx - prev_x;
        wy[k3] = ny - prev_y;
        prev_x = nx;
        prev_y = ny;
    }
    float lit = 0.0;
    [unroll]
    for (uint f = 0; f < 16; f++)
    {
        uint i0 = (f & 3u) * 2u;
        uint j0 = (f >> 2) * 2u;
        float4 z = z0 + float4(zx[i0] + zy[j0 + 1], zx[i0 + 1] + zy[j0 + 1], zx[i0 + 1] + zy[j0], zx[i0] + zy[j0]);
        float4 w = float4(wx[i0] * wy[j0 + 1], wx[i0 + 1] * wy[j0 + 1], wx[i0 + 1] * wy[j0], wx[i0] * wy[j0]);
        lit += dot(w, step(z, d[f]));
    }
    return saturate(lit);
}

// env_sun_shadow for a surface whose screen derivatives are dpdx, dpdy.
float env_sun_shadow_over(float3 world_position, float3 n, float3 dpdx, float3 dpdy)
{
    if (env_shadow.x <= 0.0)
        return 1.0;
    float ndl = dot(n, -env_sun_direction.xyz);
    if (ndl <= 0.0)
        return 1.0;     // facing away: no sun to shadow
    // One map nearly everywhere, and a second one blended in where one gives way to the next.
    uint first = 0;
    uint second = 1;
    float t = 0.0;      // how much of the second
    float there = 1.0;  // how much of both; the rest is lit
    [branch]
    if (env_shadow_static.x > 0.0)
    {
        // The room's tile where the pixel lies in it, the whole level's outside.
        float3 p = mul(env_shadow_matrix[0], float4(world_position, 1.0)).xyz;
        float2 edge = (0.5 - 0.5 * abs(p.xy)) * env_shadow_tile[0].z - 8.0;
        float room = saturate(min(edge.x, edge.y) / env_shadow_static.w);
        // Its coarser twin where the pixel covers many texels.
        float2 px = mul(env_shadow_matrix[0], float4(dpdx, 0.0)).xy;
        float2 py = mul(env_shadow_matrix[0], float4(dpdy, 0.0)).xy;
        float covers = sqrt(max(dot(px, px), dot(py, py))) * 0.5 * env_shadow_tile[0].z;
        float coarser = saturate(covers / env_shadow_static.y * 5.0 - 4.0);
        first = coarser < 1.0 ? 0u : 1u;
        t = coarser < 1.0 ? coarser : 0.0;
        if (room < 1.0)
        {
            first = coarser < 0.5 ? 0u : 1u;
            second = 2u;
            t = 1.0 - room;
        }
        // Outside the whole level's tile nothing can be in shadow (ShadowSceneFit.ShadowedArea).
        if (room <= 0.0)
        {
            float3 q = mul(env_shadow_matrix[2], float4(world_position, 1.0)).xyz;
            float2 inside = (0.5 - 0.5 * abs(q.xy)) * env_shadow_tile[2].z - 8.0;
            if (min(inside.x, inside.y) <= 0.0)
                return 1.0;
            first = 2u;
            t = 0.0;
        }
    }
    else
    {
        float d = mul(env_view_projection, float4(world_position, 1.0)).w;
        float distance = env_shadow.y;
        if (d >= distance)
            return 1.0;

        // The first cascade that reaches d; near its far end, blend into the next one.
        [unroll]
        for (uint i = 0; i < SHADOW_CASCADES - 1; i++)
            first += d >= env_shadow_splits[i] ? 1u : 0u;
        if (first < SHADOW_CASCADES - 1)
        {
            float far = env_shadow_splits[first];
            float near = first > 0 ? env_shadow_splits[first - 1] : 0.0;
            float band = env_shadow.z * (far - near);
            t = saturate((d - (far - band)) / max(band, 1e-3));
            second = first + 1;
        }
        there = 1.0 - saturate((d - distance * 0.85) / (distance * 0.15));
    }
    float s = shadow_cascade(first, world_position, n, ndl, dpdx, dpdy);
    [branch]
    if (t > 0.0)
        s = lerp(s, shadow_cascade(second, world_position, n, ndl, dpdx, dpdy), t);
    s = lerp(1.0, s, there);
    return lerp(1.0, s, env_shadow.x);
}

// How much of the sun reaches a surface: 1 .. 0 (the environment's strength applied). Call it
// in uniform control flow (it takes screen derivatives).
float env_sun_shadow(float3 world_position, float3 n)
{
    return env_sun_shadow_over(world_position, n, ddx(world_position), ddy(world_position));
}

// The same on a character's draw (draw_rim > 0; Shadows3D.OwnSkin). Its light goes by the normals, which may hold a whole
// plane of the form in one tone; the map holds the real triangles, and some of such a plane turn from the sun. They must not
// show one by one in what is lit as one: looked up env_shadow_skin.x metres toward the sun, off its own skin, and straight
// across the sun's ray, not by the triangle's slope. What is farther off (an arm, a cap's bill) casts as before.
float env_sun_shadow_skin(float3 world_position, float3 n, float draw_rim)
{
    float3 dpdx = ddx(world_position);
    float3 dpdy = ddy(world_position);
    if (draw_rim > 0.0 && env_shadow_skin.x > 0.0)
    {
        float3 to_sun = -env_sun_direction.xyz;
        dpdx -= to_sun * dot(to_sun, dpdx);
        dpdy -= to_sun * dot(to_sun, dpdy);
        world_position += to_sun * env_shadow_skin.x;
    }
    return env_sun_shadow_over(world_position, n, dpdx, dpdy);
}

// The tile of the shadow map that holds a point, and how much of its shadow counts there (cascades fade out
// near the distance). False: the sun reaches it.
bool sun_map_tile(float3 p, out uint c, out float there)
{
    c = 0;
    there = 1.0;
    if (env_shadow.x <= 0.0)
        return false;
    if (env_shadow_static.x > 0.0)
    {
        float3 q = mul(env_shadow_matrix[0], float4(p, 1.0)).xyz;
        c = max(abs(q.x), abs(q.y)) < 0.99 ? 0u : 2u;
        return true;
    }
    float d = mul(env_view_projection, float4(p, 1.0)).w;
    float distance = env_shadow.y;
    if (d <= 0.0 || d >= distance)
        return false;
    [unroll]
    for (uint i = 0; i < SHADOW_CASCADES - 1; i++)
        c += d >= env_shadow_splits[i] ? 1u : 0u;
    there = 1.0 - saturate((d - distance * 0.85) / (distance * 0.15));
    return true;
}

// 1 lit .. 0 in shadow at a point in the light's clip space, from one 2 x 2 gather of tile c, blended
// bilinearly. The live map's only where something that moves was drawn.
float sun_map_lit(uint c, float3 s)
{
    float4 tile = env_shadow_tile[c];
    float res = tile.z;
    float2 tc = float2(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5) * res - 0.5;
    float2 base = floor(tc);
    if (base.x < 0.0 || base.y < 0.0 || base.x >= res - 1.0 || base.y >= res - 1.0)
        return 1.0;
    float2 f = tc - base;
    // Texels (base, base + 1): w (0, 0), z (1, 0), x (0, 1), y (1, 1) (shadow_cascade's order).
    float2 at = (tile.xy + base + 1.0) * float2(env_shadow_filter.w, tile.w);
    float4 depth = shadow_base().GatherRed(shadow_sampler(), at);
    uint2 cell = uint2(saturate(tc / res) * 15.999);
    uint bit = cell.y * 16u + cell.x;
    if (((env_shadow_live[(c < 2u ? 0u : 2u) + (bit >> 7)][(bit >> 5) & 3u] >> (bit & 31u)) & 1u) != 0u)
        depth = max(depth, shadow_map().GatherRed(shadow_sampler(), at));
    float4 lit = step(s.z - env_shadow_cascade[c].w, 1.0 - depth);
    return dot(lit, float4((1.0 - f.x) * f.y, f.x * f.y, f.x * (1.0 - f.y), (1.0 - f.x) * (1.0 - f.y)));
}

// Whether the sun reaches a point in open air (no surface: no receiver plane, no normal
// offset): 1 lit .. 0 in shadow. No screen derivatives: callable anywhere.
float env_sun_visible_at(float3 p)
{
    uint c;
    float there;
    if (!sun_map_tile(p, c, there))
        return 1.0;
    float v = sun_map_lit(c, mul(env_shadow_matrix[c], float4(p, 1.0)).xyz);
    return lerp(1.0, v, there * env_shadow.x);
}

// The plain shadow for grass, leaves and the like, in place of env_sun_shadow: four points round p, `apart` meters from
// one to the next, in the plane across n; a thin edge as soft as that wide. It takes no screen derivatives, which on a
// blade a few pixels wide say nothing of the ground round it: the full filter then finds the ground in the blade's
// plane and draws dark flecks. A quarter of its reads and less. 2 cm (0.02) looks like the full one's narrowest.
float env_sun_shadow_plain(float3 p, float3 n, float apart)
{
    uint c;
    float there;
    float ndl = dot(n, -env_sun_direction.xyz);
    if (ndl <= 0.0 || !sun_map_tile(p, c, there))
        return 1.0;     // facing away: no sun to shadow
    float4x4 light = env_shadow_matrix[c];
    p += n * (env_shadow_cascade[c].z * (0.5 + sqrt(saturate(1.0 - ndl * ndl))));      // as shadow_cascade's
    float3 across = normalize(abs(n.y) > 0.7 ? cross(n, float3(1.0, 0.0, 0.0)) : cross(n, float3(0.0, 1.0, 0.0)));
    float3 s = mul(light, float4(p, 1.0)).xyz;
    float3 a = mul(light, float4(across * (0.5 * apart), 0.0)).xyz;
    float3 b = mul(light, float4(cross(n, across) * (0.5 * apart), 0.0)).xyz;
#ifdef LIGHTING3D_SHADOW_BLOCKS
    // Wholly lit or wholly in shadow, told by one read (as in shadow_cascade): the 2 x 2 texels round each of the four
    // points against the plane the block's depths lie near. How far a point lies before that plane is itself a plane over
    // the four, so its least and its greatest are the middle's less and more what a, b and a texel each way make of it.
    float4 tile = env_shadow_tile[c];
    float2 tc = float2(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5) * tile.z - 0.5;
    float2 ta = float2(a.x, -a.y) * (0.5 * tile.z);
    float2 tb = float2(b.x, -b.y) * (0.5 * tile.z);
    float2 wide = abs(ta) + abs(tb);
    float2 least = floor(tc - wide);
    float2 most = floor(tc + wide) + 1.0;
    if ((uint(env_shadow.w) & 1u) != 0u && all(least >= 0.0) && all(most < tile.z) && all(most - least < 9.0))
    {
        int2 block = int2(tile.xy + least) >> 3;
        float4 held = shadow_blocks().Load(int3(block, 0));
        float before = dot(held.xy, tile.xy + tc - float2(block * 8)) - (s.z - env_shadow_cascade[c].w);
        float round_it = abs(dot(held.xy, ta) - a.z) + abs(dot(held.xy, tb) - b.z) + abs(held.x) + abs(held.y) + 1.0e-6;
        if (before + held.z > round_it)
            return 1.0;
        if (before + held.w < -round_it)
            return lerp(1.0, 0.0, there * env_shadow.x);
    }
#endif
    float v = sun_map_lit(c, s + a + b) + sun_map_lit(c, s + a - b)
        + sun_map_lit(c, s - a + b) + sun_map_lit(c, s - a - b);
    return lerp(1.0, 0.25 * v, there * env_shadow.x);
}

// How far a character's draw stands in the sun's shadow (Environment3D.ShadeForm): 0 sunlit ..
// 1 shaded, 0 for the world (draw_rim 0) or with the shade light off. Tested reach metres
// toward the sun from the surface (the draw's Shapes3D.ShadeReach, else env_shade_form.w): past
// the character's own body, which casts into the same map, so its back isn't "in shade" in the
// sun, while along the sun's ray the shadow of anything farther than reach stays the same.
float env_character_shade(float3 world_position, float draw_rim, float reach)
{
    if (draw_rim <= 0.0 || env_shade_form.x <= 0.0 || !env_active())
        return 0.0;
    float r = reach > 0.0 ? reach : env_shade_form.w;
    return 1.0 - env_sun_visible_at(world_position - env_sun_direction.xyz * r);
}
#endif

#ifdef LIGHTING3D_CAPSULES
// Soft contact shadows from characters on what they stand on and next to (CapsuleShadows3D):
// capsule ambient occlusion (The Last of Us' and Unreal's capsule shadows, Genshin Impact's
// character AO). The frame's capsules (segment ends, radius, strength) are a named uniform. For
// each, the closest point of its segment is a sphere of its radius; the occlusion of a sphere
// at distance d seen from a surface is about (r / d)^2 times the cosine to it, windowed to zero
// at reach radii, times the strength. Products of (1 - each). A pixel visits only the capsules
// whose reach touches its screen tile (a CAPSULE_TILES_X x CAPSULE_TILES_Y grid, a 64-bit mask
// a tile, built on the CPU from the frame's camera): open floor away from every character costs
// a projection and a load. Returns factors for occ: x on the ambient, y on direct light
// (capsule_params.w of it): only the ambient by default, so in the sun, where the real shadow
// is, it only gives it a contact core, and in shade it is the shadow. No derivatives.
#define CAPSULES_MAX 64
#define CAPSULE_TILES_X 16
#define CAPSULE_TILES_Y 8
#define CAPSULE_TILES (CAPSULE_TILES_X * CAPSULE_TILES_Y)
cbuffer capsules : register(b3)
{
    float4 capsule_params;      // x: count, y: strength (a scale on each capsule's occlusion; 0 = off), z: reach (radii), w: share on direct light
    float4 capsule_data[CAPSULES_MAX * 2];      // per capsule: (a, radius), (b, its own strength 0..1)
    uint4 capsule_tiles[CAPSULE_TILES / 2];     // per screen tile (CAPSULE_TILES_X x CAPSULE_TILES_Y): a 64-bit mask of the capsules reaching into it
};

float capsule_one(float3 p, float3 n, uint i, float reach, float strength)
{
    float4 a = capsule_data[i * 2];
    float4 b = capsule_data[i * 2 + 1];
    float3 ab = b.xyz - a.xyz;
    float t = saturate(dot(p - a.xyz, ab) / max(dot(ab, ab), 1e-6));
    float3 to = a.xyz + ab * t - p;
    float d2 = dot(to, to);
    float r2 = a.w * a.w;
    float reach2 = r2 * reach * reach;
    if (d2 >= reach2)
        return 1.0;
    float cosine = saturate(dot(n, to) * rsqrt(max(d2, 1e-8)));
    float window = 1.0 - d2 / reach2;
    float occlusion = r2 / max(d2, r2) * cosine * window * window;
    return 1.0 - saturate(occlusion * b.w * strength);
}

float2 env_capsule_occlusion(float3 p, float3 n)
{
    if (capsule_params.x < 0.5 || capsule_params.y <= 0.0 || !env_active())
        return float2(1.0, 1.0);
    // The capsules reaching this pixel's screen tile (CapsuleShadows3D, with the same camera).
    float4 clip = mul(env_view_projection, float4(p, 1.0));
    float2 ndc = clip.xy / max(clip.w, 1e-4);
    uint tx = (uint)clamp(floor((ndc.x * 0.5 + 0.5) * CAPSULE_TILES_X), 0.0, CAPSULE_TILES_X - 1.0);
    uint ty = (uint)clamp(floor((ndc.y * 0.5 + 0.5) * CAPSULE_TILES_Y), 0.0, CAPSULE_TILES_Y - 1.0);
    uint tile = ty * CAPSULE_TILES_X + tx;
    uint4 cell = capsule_tiles[tile >> 1];
    uint2 mask = (tile & 1) != 0 ? cell.zw : cell.xy;
    float reach = capsule_params.z;
    float strength = capsule_params.y;
    float vis = 1.0;
    while (mask.x != 0u)
    {
        uint i = firstbitlow(mask.x);
        mask.x &= mask.x - 1u;
        vis *= capsule_one(p, n, i, reach, strength);
    }
    while (mask.y != 0u)
    {
        uint i = 32u + firstbitlow(mask.y);
        mask.y &= mask.y - 1u;
        vis *= capsule_one(p, n, i, reach, strength);
    }
    return float2(vis, lerp(1.0, vis, capsule_params.w));
}
#endif

#ifdef LIGHTING3D_SSAO
// The occlusion of this pixel by what moves (Ssao3D.cs: computed before the scene pass from the occluders'
// depth, blurred): 1 open. Only while the frame has it (env_ssao_on.x) and the texture bound is its own
// (white, 1 x 1, otherwise: an editor, a view model). `position` is SV_Position, `rise` how its z changes a
// pixel across and down: at half size (Ssao3D.HalfSize) it is what lies between the four texels round the
// pixel, each counting as far as its depth lies in the plane of the surface drawn here. So a figure's outline
// stays as sharp as the scene draws it, and where none of the four is this surface it is open.
float env_ssao_plane(float4 position, float2 rise)
{
    if (env_ssao_on.x < 0.5)
        return 1.0;
    float2 size;
    ssao_texture().GetDimensions(size.x, size.y);
    if (size.x < 2.0)
        return 1.0;
    if (env_ssao_on.w < 0.5)
        return ssao_texture().Load(int3(min(int2(position.xy), int2(size) - 1), 0)).r;
    int odd = int(env_ssao_on.w) - 1;            // the scene's size is twice this one, or one less
    float2 step = (2.0 * size - float2(odd & 1, odd >> 1)) / size;      // pixels a texel
    float2 at = position.xy / step - 0.5;
    float2 base = floor(at);
    float2 f = at - base;
    float sum = 500.0;
    float weight = 500.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float2 corner = float2(i & 1, i >> 1);
        float2 p = clamp(base + corner, float2(0.0, 0.0), size - 1.0);
        float4 tap = ssao_texture().Load(int3(int2(p), 0));
        float off = (tap.b - position.z - dot(rise, (p + 0.5) * step - position.xy)) / max(position.z, 1.0e-6);
        float2 near = lerp(1.0 - f, f, corner);
        float w = near.x * near.y / (1.0e-5 + off * off);
        sum += tap.r * w;
        weight += w;
    }
    return sum / weight;
}

// As a lit shader calls it, in uniform control flow (it takes screen derivatives): with the whole SV_Position,
// whose depth finds the texels of the same surface. Its .xy alone does not compile.
float env_ssao(float4 position)
{
    return env_ssao_plane(position, float2(ddx(position.z), ddy(position.z)));
}
#endif

float4 light_texel(uint linear_index)
{
    return light_data().Load(int3(linear_index % LIGHT_TEXTURE_WIDTH, linear_index / LIGHT_TEXTURE_WIDTH, 0));
}

// The cluster of a world point, seen by the world camera (Lights3D.ClusterOf).
uint light_cluster(float3 world_position)
{
    float4 clip = mul(env_view_projection, float4(world_position, 1.0));
    float w = max(clip.w, 1e-4);
    float2 ndc = clip.xy / w;
    uint tx = (uint)clamp(floor((ndc.x * 0.5 + 0.5) * env_clusters.x), 0.0, env_clusters.x - 1.0);
    uint ty = (uint)clamp(floor((ndc.y * 0.5 + 0.5) * env_clusters.y), 0.0, env_clusters.y - 1.0);
    uint slice = 0;
    if (clip.w >= env_cluster_depth.x)
        slice = (uint)min(env_clusters.z - 1.0, 1.0 + floor(log(clip.w / env_cluster_depth.x) * env_cluster_depth.y));
    return (slice * (uint)env_clusters.y + ty) * (uint)env_clusters.x + tx;
}

// Sum of the point and spot lights reaching a surface (multiply by the base color).
float3 point_lights(float3 world_position, float3 n, float4 lamps = float4(1.0, 1.0, 1.0, 1.0), float draw_rim = 0.0)
{
    float3 sum = float3(0.0, 0.0, 0.0);
    if (env_clusters.w < 0.5)
        return sum;

    uint cluster = light_cluster(world_position);
    float4 cell = light_texel(LIGHT_TEXTURE_WIDTH * LIGHT_CLUSTER_ROW + (cluster >> 1));
    float2 range = (cluster & 1) != 0 ? cell.zw : cell.xy;
    uint offset = (uint)range.x;
    uint count = min((uint)range.y, (uint)env_cluster_depth.z);

    for (uint i = 0; i < count; i++)
    {
        uint k = offset + i;
        float4 packed = light_texel(LIGHT_TEXTURE_WIDTH * LIGHT_INDEX_ROW + (k >> 2));
        uint c = k & 3;
        uint index = (uint)(c == 0 ? packed.x : c == 1 ? packed.y : c == 2 ? packed.z : packed.w);
        float4 a = light_texel(index * 3);          // position, radius
        float3 to_light = a.xyz - world_position;
        float d2 = dot(to_light, to_light);
        float r2 = a.w * a.w;
        if (d2 >= r2)
            continue;
        float4 b = light_texel(index * 3 + 1);      // color * intensity, spot cos inner + 4 * lamp channel + Lights3D.LevelFlag for a level's lamp
        float4 s = light_texel(index * 3 + 2);      // spot direction, spot cos outer
        bool level = b.w > 24.0;
        float inner = level ? b.w - 32.0 : b.w;
        float channel = floor((inner + 2.0) * 0.25);  // 0: shines through walls, 1..4: how much gets here is in lamps
        float x = d2 / r2;
        float falloff = (1.0 - x) * (1.0 - x);
        float3 l = to_light * rsqrt(max(d2, 1e-6));
        float diffuse = saturate((dot(n, l) + LIGHT_WRAP) / (1.0 + LIGHT_WRAP));
        float cone = 1.0;
        if (s.w > -1.5)
            cone = smoothstep(s.w, inner - 4.0 * channel, dot(-l, s.xyz));
        float amount = falloff * diffuse * cone;
        if (channel > 0.5)
            amount *= lamps[(uint)channel - 1u];
        float3 rgb = b.rgb;
        if (level && draw_rim > 0.0)     // a level's lamp on a character: part of its colour cast goes (Environment3D.CharacterLampNeutral)
            rgb = lerp(rgb, dot(rgb, float3(0.2126, 0.7152, 0.0722)), env_tone.y);
        sum += rgb * amount;
    }
    return sum;
}

// ---- Materials (Materials3D.cs): how a colour of the palette answers light ----
//
// A draw that asks (its `shine`: xyz a world point, w a strength; Shapes3D.Shine) under an
// environment adds, for each pixel's material (found from its UV on the palette: one lookup in the
// constants above), the sun's highlight and the lamps'. The view and the lamps are taken from the draw's one point, not from the pixel: with
// flat normals every term is one value a facet, so a flat facet keeps one tone and two neighbours in
// one plane never split. A facet turned into the light brightens as a whole, and as it turns away
// it dims again continuously (a power curve, no step).
#define MATERIAL_SLOTS 128u

struct Material3D
{
    float shine;    // the highlight's brightness, 0 .. 1 the light's own colour
    float metal;    // 0 polymer .. 1 bare metal: its highlight takes its colour
    float tight;    // 0 broad .. 1 small highlight
};

uint env_material_slot(float2 uv)
{
    uint2 grid = uint2(max(env_material_shape.zw, float2(1.0, 1.0)));
    uint2 cell = min(uint2(saturate(uv) * float2(grid)), grid - 1u);
    return cell.y * grid.x + cell.x;
}

Material3D env_material(float2 uv)
{
    uint slot = env_material_slot(uv);
    uint packed = slot < MATERIAL_SLOTS ? env_materials[slot >> 2][slot & 3u] : 0u;
    Material3D m;
    m.shine = (packed & 255u) / 255.0;
    m.metal = ((packed >> 8) & 255u) / 255.0;
    m.tight = ((packed >> 16) & 255u) / 255.0;
    return m;
}

// The facet as an id (Materials3D.Facets): its normal and its slot, the same for every pixel of
// one flat facet of one colour.
float3 env_material_facet(float3 n, float2 uv)
{
    uint slot = env_material_slot(uv);
    return float3(n.x * 0.5 + 0.5, n.y * 0.5 + 0.5, ((slot & 127u) * 2u + (n.z < 0.0 ? 1u : 0u)) / 255.0);
}

// A highlight: how far a facet's normal is turned toward halfway between the light and the eye,
// to the power; only on a facet that faces the light (faded in over its first 14 degrees).
float material_lobe(float3 n, float3 v, float3 l, float power)
{
    float3 h = v + l;
    h *= rsqrt(max(dot(h, h), 1e-8));
    return pow(saturate(dot(n, h)), power) * saturate(dot(n, l) * 4.0);
}

// The lamps' highlights at the draw's point (point_lights' lamps, seen from there).
float3 material_lamps(float3 at, float3 n, float3 v, float power, float4 lamps, float draw_rim)
{
    float3 sum = float3(0.0, 0.0, 0.0);
    uint cluster = light_cluster(at);
    float4 cell = light_texel(LIGHT_TEXTURE_WIDTH * LIGHT_CLUSTER_ROW + (cluster >> 1));
    float2 range = (cluster & 1) != 0 ? cell.zw : cell.xy;
    uint offset = (uint)range.x;
    uint count = min((uint)range.y, (uint)env_cluster_depth.z);
    for (uint i = 0; i < count; i++)
    {
        uint k = offset + i;
        float4 packed = light_texel(LIGHT_TEXTURE_WIDTH * LIGHT_INDEX_ROW + (k >> 2));
        uint c = k & 3;
        uint index = (uint)(c == 0 ? packed.x : c == 1 ? packed.y : c == 2 ? packed.z : packed.w);
        float4 a = light_texel(index * 3);
        float3 to_light = a.xyz - at;
        float d2 = dot(to_light, to_light);
        float r2 = a.w * a.w;
        if (d2 >= r2)
            continue;
        float4 b = light_texel(index * 3 + 1);
        float4 s = light_texel(index * 3 + 2);
        bool level = b.w > 24.0;
        float inner = level ? b.w - 32.0 : b.w;
        float channel = floor((inner + 2.0) * 0.25);
        float x = d2 / r2;
        float3 l = to_light * rsqrt(max(d2, 1e-6));
        float cone = 1.0;
        if (s.w > -1.5)
            cone = smoothstep(s.w, inner - 4.0 * channel, dot(-l, s.xyz));
        float amount = (1.0 - x) * (1.0 - x) * cone * material_lobe(n, v, l, power);
        if (channel > 0.5)
            amount *= lamps[(uint)channel - 1u];
        float3 rgb = b.rgb;
        if (level && draw_rim > 0.0)
            rgb = lerp(rgb, dot(rgb, float3(0.2126, 0.7152, 0.0722)), env_tone.y);
        sum += rgb * amount;
    }
    return sum;
}

// What a material adds to a pixel's light (before emission, fog and grade). base: the pixel's
// colour; n: its (flat) normal; shine: the draw's point and strength; sun_shadow: the sun's share
// at the pixel (the highlight goes with the sun, as its light does); lamps, draw_rim: as for
// point_lights.
float3 env_material_light(Material3D m, float3 base, float3 n, float4 shine, float sun_shadow, float4 lamps, float draw_rim)
{
    float3 to_eye = env_camera.xyz - shine.xyz;
    float3 v = to_eye * rsqrt(max(dot(to_eye, to_eye), 1e-8));
    float3 add = float3(0.0, 0.0, 0.0);
    if (env_material_on.x > 0.0 && m.shine > 0.0)
    {
        // A metal's highlight takes its hue, a polymer's is the light's.
        float3 hue = base / max(max(base.r, max(base.g, base.b)), 0.02);
        float power = lerp(env_material_shape.x, env_material_shape.y, m.tight);
        float3 light = env_own_colours(env_sun_color.rgb) * (material_lobe(n, v, -env_sun_direction.xyz, power) * sun_shadow);
        if (env_clusters.w > 0.5)
            light += material_lamps(shine.xyz, n, v, power, lamps, draw_rim);
        add += light * lerp(float3(1.0, 1.0, 1.0), hue, m.metal) * (m.shine * env_material_on.x);
    }
    return add * shine.w;
}

// Gloss: the sheen of painted or bare metal, for a surface whose texture asks for it (a palette's
// gradient, `gloss`; the texture's alpha is 1 - gloss, so an opaque texture has none) where the game has it on
// (Shapes3D.Gloss, 0 at first; the draw's surface.z): without either the colour is
// returned as it came. Stylised: the diffuse light gives way a little, and over it go the sun in a wide,
// faint lobe, that brightens a flat plate as it turns to the light, and in a narrow one, for bevels and
// round edges, and the sky over a line of ground by the reflected direction, stronger where the
// surface grazes the view. sun: the light's colour, shadowed; to_sun: the way to it; spread: gloss_spread.
#define GLOSS_DARKEN 0.42       // how much of the diffuse light gives way, times gloss squared: paint little, bare metal more
#define GLOSS_WIDE 1.5          // the sun's two lobes
#define GLOSS_NARROW 1.8
#define GLOSS_SKY 0.22          // the share of the reflected sky, seen straight on
#define GLOSS_SKY_EDGE 0.8      // ... and at a grazing angle

// How far the normal may turn within a pixel (squared): by its derivatives, and, as a flat facet has none,
// by the pixel's size in the world. It widens and dims the narrow lobe, so that what is small far off
// doesn't sparkle. Takes derivatives: call it outside of any branch.
float gloss_spread(float3 n, float3 world_position)
{
    float3 nx = ddx(n);
    float3 ny = ddy(n);
    float3 px = ddx(world_position);
    return min(dot(nx, nx) + dot(ny, ny) + 40.0 * dot(px, px), 0.5);
}

float gloss_lobe(float nh, float a2)
{
    float d = a2 / (nh * nh * (a2 - 1.0) + 1.0);
    return d * d;               // 1 where the half vector meets the normal
}

float3 env_gloss(float3 lit, float3 base, float3 n, float3 world_position, float gloss, float spread, float3 to_sun, float3 sun, float2 occ)
{
    // Without a camera (a thumbnail's Graphics3D.Draw) there is nothing to reflect toward.
    if (gloss <= 0.002 || dot(env_camera.xyz, env_camera.xyz) < 1e-6)
        return lit;
    const float3 LUMA = float3(0.2126, 0.7152, 0.0722);
    const float3 WHITE = float3(1.0, 1.0, 1.0);
    float3 v = normalize(env_camera.xyz - world_position);
    float peak = max(base.r, max(base.g, base.b));
    float3 own = base / max(peak, 0.05);

    float3 r = reflect(-v, n);
    float3 zenith = float3(0.45, 0.58, 0.75);       // no environment (the editor's studio, the HUD's pictures): a plain sky
    float3 horizon = float3(0.88, 0.90, 0.92);
    float3 ground = float3(0.50, 0.48, 0.52);
    if (env_active())
    {
        zenith = env_sky_zenith.rgb;
        horizon = env_sky_horizon.rgb;
        ground = env_sky_ground.rgb;
    }
    float soft = lerp(0.5, 0.2, gloss) + spread;
    float3 sky = lerp(ground * 0.65, lerp(horizon, zenith, sqrt(saturate(r.y))), smoothstep(-soft, soft, r.y));
    // In the surface's hue: a blue sky as it is would turn orange paint grey. What has little hue of its own,
    // steel and grey paint, shows the sky's.
    float colour = 1.0 - min(own.r, min(own.g, own.b));
    sky = lerp(dot(sky, LUMA) * WHITE, sky, lerp(0.9, 0.1, saturate(colour * 2.0))) * own * lerp(own, WHITE, 0.6) * lerp(0.4, 1.0, saturate(peak * 1.4));
    float graze = 1.0 - saturate(dot(n, v));
    graze *= graze * graze;
    lit = lerp(lit * (1.0 - GLOSS_DARKEN * gloss * gloss), sky, gloss * lerp(GLOSS_SKY, GLOSS_SKY_EDGE, graze) * occ.x);

    float nh = saturate(dot(n, normalize(v + to_sun)));
    float rough = lerp(0.6, 0.36, gloss);
    float narrow = rough * rough * rough * rough;
    float widened = min(narrow + spread, 0.5);
    float light = GLOSS_WIDE * gloss_lobe(nh, 0.2) + GLOSS_NARROW * gloss_lobe(nh, widened) * (narrow / widened);
    light *= gloss * saturate(dot(n, to_sun) * 4.0) * occ.y;
    light /= 1.0 + 0.45 * light;                    // never blown out
    light *= saturate(1.15 - dot(lit, LUMA));       // what is light already has less room: a white thing keeps its edges
    if (!env_active())
        light *= 0.45;                              // ... and no tone curve to take it
    return lit + lerp(sun, dot(sun, LUMA) * WHITE, 0.4) * lerp(own, WHITE, 0.6) * light;
}

// Emission: 0 lit, 1 the color unlit, above 1 the color brighter than itself (overbright,
// softened by env_finish's tone curve with an environment, clamped without one).
float3 env_emissive(float3 lit, float3 color, float emission)
{
    return lerp(lit, color * max(emission, 1.0), saturate(emission));
}

// 0..1: how much fog lies between the camera and a world point.
float env_fog_amount(float3 world_position)
{
    float3 v = world_position - env_camera.xyz;
    float dist = length(v);
    float depth = env_fog_color.w * max(dist - env_fog.x, 0.0);
    if (env_fog.y > 0.0)
    {
        // Exponential height fog integrated along the ray.
        float falloff = env_fog.w;
        float h0 = max(env_camera.y - env_fog.z, -20.0);
        float k = falloff * v.y;
        float f = abs(k) > 1e-4 ? (1.0 - exp(-k)) / k : 1.0 - 0.5 * k;
        depth += env_fog.y * exp(-falloff * h0) * dist * f;
    }
    return 1.0 - exp(-depth);
}

// The fog color looking along dir: the sun tints the fog toward it.
float3 env_fog_tint(float3 dir)
{
    float s = pow(saturate(dot(dir, -env_sun_direction.xyz)), 8.0) * env_sky_ground.w;
    return lerp(env_fog_color.rgb, saturate(env_sun_color.rgb), s);
}

// Exposure and tint, contrast around mid grey, saturation, split toning (dark tones lean toward
// the shadow tone, luminance kept), and a soft shoulder so
// bright sunlight and torchlight roll off instead of clipping flat: per channel (warm light
// slides toward yellow) or, with the hue tonemap, on the largest channel (hue kept).
float3 env_grade_color(float3 rgb)
{
    const float3 LUMA = float3(0.2126, 0.7152, 0.0722);
    rgb *= env_grade.rgb;
    rgb = max((rgb - 0.45) * env_cluster_depth.w + 0.45, 0.0);
    float luma = dot(rgb, LUMA);
    rgb = max(lerp(float3(luma, luma, luma), rgb, env_sky_horizon.w), 0.0);
    if (env_tone.x > 0.0)
    {
        float3 tone = env_shade_tone.rgb / max(dot(env_shade_tone.rgb, LUMA), 1e-3);
        float t = saturate(1.0 - luma / 0.6);
        rgb = lerp(rgb, luma * tone, t * t * env_tone.x);
    }
    float knee = env_tone.z > 0.0 ? env_tone.z : 0.8;
    if (env_tone.w > 0.5)
    {
        float m = max(rgb.r, max(rgb.g, rgb.b));
        float mc = m <= knee ? m : knee + (1.0 - knee) * (1.0 - exp(-(m - knee) / (1.0 - knee)));
        return rgb * (mc / max(m, 1e-4));
    }
    float3 over = max(rgb - knee, 0.0);
    return min(rgb, knee) + (1.0 - knee) * (1.0 - exp(-over / (1.0 - knee)));
}

#ifdef LIGHTING3D_SHAFTS
// The sun in the air between the camera and a world point (SunShafts3D): the lit metres of the ray
// from the shafts' target (sun_shafts3d: 16 stretches of it, four to a texel, longer ones farther
// away; as far as env_shafts.w), as light that comes off the haze there. The target keeps each
// stretch's lit share times how much of it its ray crossed (upper row of tiles) and that crossed
// part (lower row); filtered, their ratio is the lit share of the air the neighbouring rays
// really crossed, and air none of them crossed (behind a near edge) counts for nothing. Each
// sunny stretch counts by the shade the ray went through before it: shafts are seen from shade,
// or through it, and what is seen across open sunny ground, the shaded wall behind it too, keeps
// its contrast. A shader that takes them declares NOZ_TEXTURE2D(sun_shafts, n), defines
// LIGHTING3D_SHAFTS_SAMPLER as a linear sampler of its own and LIGHTING3D_SHAFTS, before the
// include.
#ifndef LIGHTING3D_SHAFTS_SHARE
#define LIGHTING3D_SHAFTS_SHARE 1.0     // characters and props take less: an enemy and its shield stay dark before a bright shaft
#endif
#define SHAFT_WIDTH 320.0
#define SHAFT_HEIGHT 180.0
#define SHAFT_KNOWN 4.0     // a stretch counts fully once its neighbouring rays crossed a quarter of it
#define SHAFT_FADE 8.0      // metres of sun after which the shade before it is remembered at a third
static const float4 SHAFT_FROM[4] = {
    float4(0.0000000, 0.0156250, 0.0441942, 0.0811899),
    float4(0.1250000, 0.1746928, 0.2296397, 0.2893790),
    float4(0.3535534, 0.4218750, 0.4941059, 0.5700449),
    float4(0.6495191, 0.7323776, 0.8184876, 0.9077305)
};
static const float4 SHAFT_LENGTH[4] = {
    float4(0.0156250, 0.0285692, 0.0369957, 0.0438101),
    float4(0.0496928, 0.0549469, 0.0597394, 0.0641743),
    float4(0.0683216, 0.0722309, 0.0759390, 0.0794742),
    float4(0.0828585, 0.0861100, 0.0892429, 0.0922695)
};
// How much of a sunny stretch shows by the shade the ray went through before it (metres): half
// at k metres. Thin shade counts for little (k > 0, squared): a ray that only grazes an edge, the
// volume's soft shade round every wall top, or one thin shadow, lights up nothing behind it, so no
// bright rim hugs a silhouette against the sunny air beyond it. k < 0: as before 2026-12-20, every
// metre alike (shafts old 1, comparisons).
float shaft_seen(float before, float k)
{
    if (k < 0.0)
        return before / (before - k);
    return before * before / (before * before + k * k);
}
float3 env_sun_shafts(float3 rgb, float3 world_position)
{
    float4 clip = mul(env_view_projection, float4(world_position, 1.0));
    if (env_shafts.w <= 0.0 || clip.w <= 0.0)
        return rgb;
    float2 uv = float2(clip.x / clip.w * 0.5 + 0.5, 0.5 - clip.y / clip.w * 0.5);
    float2 edge = 0.5 / float2(SHAFT_WIDTH, SHAFT_HEIGHT);
    uv = clamp(uv, edge, 1.0 - edge) * float2(0.25, 0.5);
    float3 ray = world_position - env_camera.xyz;
    float dist = length(ray);
    float toward = pow(saturate(dot(ray, -env_sun_direction.xyz) / max(dist, 1e-3) * 0.5 + 0.5), env_shafts_look.z);
    if (toward <= env_shafts_look.w)
        return rgb;
    float reach = min(dist / env_shafts.w, 1.0);
    float lit = 0.0;
    float shade = 0.0;
    // The shade is remembered less the farther the ray has gone in the sun since (SHAFT_FADE m):
    // a shaft is sunlit air with shade before it, not the open sun past the last wall a ray
    // crossed (the pale veil it laid on far mesas over every wall top). Not as before (old: k < 0).
    float fade = env_shafts_look.y < 0.0 ? 0.0 : 1.0 / SHAFT_FADE;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float4 held = sun_shafts().SampleLevel(LIGHTING3D_SHAFTS_SAMPLER(), uv + float2(0.25 * i, 0.0), 0.0);
        float4 crossed = sun_shafts().SampleLevel(LIGHTING3D_SHAFTS_SAMPLER(), uv + float2(0.25 * i, 0.5), 0.0);
        float4 share = saturate(held / max(crossed, 1e-3));
        float4 part = clamp(reach - SHAFT_FROM[i], 0.0, SHAFT_LENGTH[i]) * env_shafts.w * saturate(crossed * SHAFT_KNOWN);
        [unroll]
        for (int c = 0; c < 4; c++)
        {
            float sun = part[c] * share[c];
            float dark = part[c] - sun;
            lit += sun * shaft_seen(shade * exp(-0.5 * sun * fade) + 0.5 * dark, env_shafts_look.y);
            shade = shade * exp(-sun * fade) + dark;
        }
    }
    float amount = 1.0 - exp(-lit * env_shafts_look.x);
    amount *= (toward - env_shafts_look.w) / (1.0 - env_shafts_look.w);
    return rgb + env_shafts.rgb * (amount * LIGHTING3D_SHAFTS_SHARE) * saturate(1.0 - rgb);
}
#endif

// The greybox grid (docs/LevelFormat.md `grid`): lines at whole metres of the world on every face
// of a level, thin each metre, strong each Environment3D.GridAcross metres across and GridUp up, so
// they meet across pieces whatever their size or scale. How much darker the surface gets there, 0 to 1.
// A line is a pixel or two wide at least and fades out where a metre is only some pixels: no shimmer.
float env_grid(float3 p, float3 n)
{
    float3 pixel = max(fwidth(p), 1e-5);            // metres a pixel spans, per axis
    float3 lies = saturate((1.0 - abs(n)) * 3.0);   // the axes that lie in the surface
    float3 to_thin = abs(frac(p + 0.5) - 0.5);
    float3 thin = (1.0 - saturate(to_thin / pixel - 0.1)) * (1.0 - smoothstep(0.1, 0.3, pixel));
    float3 step = env_ssao_on.y > 0.0 ? env_ssao_on.yzy : float3(4.0, 3.0, 4.0);
    float3 to_strong = abs(frac(p / step + 0.5) - 0.5) * step;
    float3 strong = (1.0 - saturate((to_strong - 0.015) / pixel - 0.4)) * (1.0 - smoothstep(0.4, 1.2, pixel));
    float3 on = max(thin * 0.24, strong * 0.62) * lies;
    return max(on.x, max(on.y, on.z));
}

// Fog then grade; identity without an environment. Emissive surfaces keep some glow through fog.
float3 env_finish(float3 rgb, float3 world_position, float emission)
{
    if (!env_active())
        return rgb;
    if (env_sun_color.w > 0.5)
    {
        float fog = env_fog_amount(world_position) * (1.0 - 0.6 * saturate(emission));
        rgb = lerp(rgb, env_fog_tint(normalize(world_position - env_camera.xyz)), fog);
    }
#ifdef LIGHTING3D_SHAFTS
    rgb = env_sun_shafts(rgb, world_position);
#endif
    return env_grade_color(rgb);
}

#endif
