//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mown field (Grass3D.cs): its surface and the blades that stand on it near the eye. Both take their
//  colour from the same drawing, field_color: wide mown bands and painted lines, worked out from the place
//  on the field with the width a pixel covers there, so nothing shimmers far away. A blade has the colour of
//  the ground it is rooted in (a painted line is painted blades), darker at its root, paler at its tip; the
//  ground between is as dark as the roots where blades stand and the blades' middle tone where none do, so
//  the blades end without an edge. Both are lit as one flat floor.
//
//  A vertex is a place and what it is: a corner of the ground, or of a blade in a patch that repeats
//  (cells of it stand wherever they are nearest to the eye). Metal twin: grass3d.metal.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(ssao_texture, 5)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)
NOZ_TEXTURE_DEPTH(shadow_map, 8)
NOZ_SAMPLER(shadow_sampler, 9)
NOZ_UNIFORM(capsules, 10)
NOZ_TEXTURE_DEPTH(shadow_base, 11)
NOZ_TEXTURE2D(sun_shafts, 12)
NOZ_SAMPLER(shafts_sampler, 13)

#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SSAO
#define LIGHTING3D_CAPSULES
#define LIGHTING3D_SHAFTS
#define LIGHTING3D_SHAFTS_SAMPLER shafts_sampler

#include "../../engine/shader/lighting3d.hlsli"

#define GRASS_WALLS 12
#define GRASS_PRESSED 8
#define BANDS_PLAIN 5.0      // metres from the eye: how far the bands are at their plainest
#define BANDS_FAR 16.0       // and from where on they are as given

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 eye;             // xyz; w: metres a pixel covers one metre away
    float4 dark;            // rgb of one band; w: a band's width
    float4 light;           // rgb of the next; w: how much paler the middle of the field is
    float4 paint;           // rgb of the lines; w: a line's width
    float4 blade;           // x: height, y: width, z: how far the wind moves a tip (share of the height), w: the ground's height
    float4 patch_;          // x: size, y: a cell's, z: how far its blades reach, w: 1 = blades stand near the eye at all
    float4 tone;            // x: a root's, y: a tip's (of the ground's colour), z: how much blades differ, w: how far any blades reach
    float4 circle;          // xy: the field's middle, z: the circle's radius, w: the spot's
    float4 box_a;           // xy: least, zw: most
    float4 box_b;
    float4 border;          // x: the line round the field, metres from the walls (0: none), y: walls, z: pressed, w: how far from a wall the ground is in its soft shadow (0: none)
    float4 mown;            // x: how far a band leans back to the sides of the middle line (m a metre): an arrow to each end; how much darker, 0..1, y: the boxes are, z: the circle; w: how much plainer the bands are near the eye (0: not)
    float4 walls[GRASS_WALLS];      // xy: inward, z: distance
    float4 pressed[GRASS_PRESSED];  // xy: the place, z: radius, w: how far down 0..1
};

struct VertexInput
{
    float4 place : LOC0;    // xy: the place, z: 0 left foot, 1 right foot, 2 tip, 3 the ground, w: the blade's own number 0..1
};

struct VertexOutput
{
    float4 position : SV_Position;
    float3 world_position : TEXCOORD0;
    float3 color : TEXCOORD1;       // a blade's
    float ground : TEXCOORD2;       // 1: the ground, its colour is worked out per pixel
};

// How much of a stretch w wide round x lies within half of the middle.
float inside(float x, float w, float half_width)
{
    return saturate((min(x + w * 0.5, half_width) - max(x - w * 0.5, -half_width)) / w);
}

// Below 0 inside.
float box_distance(float2 p, float4 b)
{
    float2 q = abs(p - (b.xy + b.zw) * 0.5) - (b.zw - b.xy) * 0.5;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
}

float wall_distance(float2 p)
{
    float d = 1e6;
    for (uint i = 0; i < uint(border.y); i++)
        d = min(d, dot(p, walls[i].xy) - walls[i].z);
    return d;
}

// The mean of a wave of 0 and 1 (each `width` long) over a stretch w wide round x.
float band_sum(float x)
{
    return floor(x * 0.5) + saturate(frac(x * 0.5) * 2.0 - 1.0);
}

float bands(float x, float w, float width)
{
    float a = (x - w * 0.5) / width;
    float b = (x + w * 0.5) / width;
    return saturate((band_sum(b) - band_sum(a)) * width / w);
}

// A line of the paint's width whose outer edge is at distance 0, on the side below it.
float painted(float d, float w)
{
    return inside(d + paint.w * 0.5, w, paint.w * 0.5);
}

// across: how wide a pixel is on the ground along x and z.
// w: how much of it is paint.
float4 field_color(float2 p, float2 across)
{
    float2 m = p - circle.xy;
    // Near the eye the bands are plainer, the light one growing lighter: there they lie behind nobody.
    float band = bands(abs(m.x) + abs(m.y) * mown.x, max(across.x + across.y * mown.x, 0.12), dark.w);
    float plain = 1.0 + mown.w * (1.0 - smoothstep(BANDS_PLAIN, BANDS_FAR, length(eye.xz - p)));
    float3 c = lerp(dark.rgb, light.rgb, band * plain);
    c *= 1.0 + light.w * (0.5 - smoothstep(0.0, 1.0, length(m) / 38.0));
    float w = max(length(across), 0.004);
    float a = box_distance(p, box_a);
    float b = box_distance(p, box_b);
    float wx = max(across.x, 0.004);
    float r = length(m);
    float2 away = m / max(r, 1e-3);
    float wr = max(length(away * across), 0.004);
    c *= 1.0 - mown.y * saturate(0.5 - min(a, b) / w) - mown.z * saturate(0.5 - (r - circle.z) / wr);
    float lines = inside(m.x, wx, paint.w * 0.5);
    lines = max(lines, painted(r - circle.z, wr));
    lines = max(lines, inside(r, wr, circle.w));
    lines = max(lines, max(painted(a, w), painted(b, w)));
    if (border.x > 0.0 && min(a, b) > 0.0)       // the line round the field stops at the boxes
        lines = max(lines, painted(border.x - wall_distance(p), w));
    c = lerp(c, paint.rgb, lines);
    if (border.w > 0.0)
    {
        float open = saturate(wall_distance(p) / border.w);
        c *= lerp(0.62, 1.0, open * (2.0 - open));
    }
    return float4(c, lines);
}

// Metres to the nearest paint, below 0 on it.
float paint_distance(float2 p)
{
    float2 m = p - circle.xy;
    float half_width = paint.w * 0.5;
    float a = box_distance(p, box_a);
    float b = box_distance(p, box_b);
    float r = length(m);
    float d = min(abs(m.x), min(abs(r - circle.z + half_width), min(abs(a + half_width), abs(b + half_width))));
    if (border.x > 0.0 && min(a, b) > 0.0)
        d = min(d, abs(border.x - wall_distance(p) + half_width));
    return min(d - half_width, r - circle.w);
}

float number(float seed, float k)
{
    return frac(sin(seed * 91.345 + k * 47.853) * 43758.5453);
}

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    float3 at;
    if (input.place.z > 2.5)
    {
        at = float3(input.place.x, blade.w, input.place.y);
        output.color = 0.0;
        output.ground = 1.0;
        output.world_position = at;
        output.position = mul(projection, float4(at, 1.0));
        return output;
    }

    // The patch's cell, where it is nearest to the eye.
    float2 cell = (floor(input.place.xy / patch_.y) + 0.5) * patch_.y;
    float2 root = input.place.xy + patch_.x * round((eye.xz - cell) / patch_.x);
    float seed = input.place.w;
    float3 to_eye = eye.xyz - float3(root.x, blade.w, root.y);
    float far = length(to_eye);
    float size = 1.0 - smoothstep(0.62, 1.0, far / patch_.z);
    float height = blade.x * (0.65 + 0.6 * number(seed, 1.0)) * size;
    float grow = wall_distance(root);
    if (size <= 0.02 || grow < 0.01)
    {
        output = (VertexOutput)0;
        output.position = float4(0.0, 0.0, -1.0, 1.0);      // out of the picture
        return output;
    }

    float4 field = field_color(root, (float2)0.03);
    height *= lerp(0.25, 1.0, smoothstep(0.0, 0.14, paint_distance(root)));     // painted grass lies flat, and what stands beside it is short: a line has a clean edge

    float turn = number(seed, 2.0) * 6.2831853;
    float2 side = float2(cos(turn), sin(turn));
    float lean_way = number(seed, 3.0) * 6.2831853;
    float2 lean = float2(cos(lean_way), sin(lean_way)) * (height * 0.55 * number(seed, 4.0));
    float wave = sin(time * 1.1 + root.x * 0.35 + root.y * 0.22) + 0.5 * sin(time * 2.3 + root.x * 0.9 - root.y * 0.7 + seed * 2.0);
    lean += float2(0.8, 0.6) * (wave * blade.z * height);
    for (uint i = 0; i < uint(border.z); i++)
    {
        float2 d = root - pressed[i].xy;
        float reach = length(d) / pressed[i].z;
        float down = saturate(1.6 - 1.6 * reach) * pressed[i].w;
        lean += d / max(length(d), 1e-3) * (down * height * 0.9);
        height *= 1.0 - 0.8 * down;
    }

    // Never thinner than most of a pixel: what is thinner flickers.
    float width = max(blade.y * (0.75 + 0.5 * number(seed, 5.0)), eye.w * far * 0.9) * lerp(0.6, 1.0, size);
    at = float3(root.x, blade.w, root.y);
    float up = 0.0;
    if (input.place.z > 1.5)
    {
        at += float3(lean.x, height, lean.y);
        up = 1.0;
    }
    else
        at.xz += side * (width * (input.place.z - 0.5));
    // A blade's colour is its root's. It goes over into the ground's middle tone where blades end.
    float3 c = field.rgb;
    float shade = lerp(lerp(tone.x, tone.y, up) + (number(seed, 6.0) - 0.5) * tone.z, 1.0, field.w);
    float near = 1.0 - smoothstep(0.45, 0.95, far / tone.w);
    output.color = c * lerp(1.0, shade, near);
    output.ground = 0.0;
    output.world_position = at;
    output.position = mul(projection, float4(at, 1.0));
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float3 at = input.world_position;
    float2 across = sqrt(ddx(at.xz) * ddx(at.xz) + ddy(at.xz) * ddy(at.xz));
    float3 n = float3(0.0, 1.0, 0.0);
    float shadow = env_sun_shadow(at, n);
    float3 base = input.color;
    if (input.ground > 0.5)
    {
        float4 field = field_color(at.xz, across);
        base = field.rgb;
        float near = 1.0 - smoothstep(0.45, 0.95, length(eye.xyz - at) / tone.w);
        base *= lerp(1.0, tone.x, near * patch_.w * (1.0 - field.w));
    }
    float2 occ = env_capsule_occlusion(at, n);
    occ.x *= env_ssao(input.position.xy);
    float3 shade = env_ambient(n);
    float3 lit = env_surface_ao(base, n, shadow, occ, 0.0, shade);
    if (env_clusters.w > 0.5)
        lit += base * point_lights(at, n) * occ.y;
    return float4(env_finish(lit, at, 0.0), 1.0);
}
