//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mown field, its surface and its blades (Metal twin of grass3d.hlsl).

#define LIGHTING3D_SHAFTS
#define LIGHTING3D_SSAO
#define LIGHTING3D_SHADOWS
#define LIGHTING3D_CAPSULES
#include "../../engine/shader/lighting3d.metali"

#define GRASS_WALLS 12
#define GRASS_PRESSED 8
#define BANDS_PLAIN 5.0      // metres from the eye: how far the bands are at their plainest
#define BANDS_FAR 16.0       // and from where on they are as given

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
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
    float4 place [[attribute(0)]];    // xy: the place, z: 0 left foot, 1 right foot, 2 tip, 3 the ground, w: the blade's own number 0..1
};

struct VertexOutput
{
    float4 position [[position]];
    float3 world_position;
    float3 color;       // a blade's
    float ground;       // 1: the ground, its colour is worked out per pixel
};

// How much of a stretch w wide round x lies within half of the middle.
static float inside(float x, float w, float half_width)
{
    return saturate((min(x + w * 0.5, half_width) - max(x - w * 0.5, -half_width)) / w);
}

// Below 0 inside.
static float box_distance(float2 p, float4 b)
{
    float2 q = abs(p - (b.xy + b.zw) * 0.5) - (b.zw - b.xy) * 0.5;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
}

static float wall_distance(constant Globals& g, float2 p)
{
    float d = 1e6;
    for (uint i = 0; i < uint(g.border.y); i++)
        d = min(d, dot(p, g.walls[i].xy) - g.walls[i].z);
    return d;
}

// The mean of a wave of 0 and 1 (each `width` long) over a stretch w wide round x.
static float band_sum(float x)
{
    return floor(x * 0.5) + saturate(fract(x * 0.5) * 2.0 - 1.0);
}

static float bands(float x, float w, float width)
{
    float a = (x - w * 0.5) / width;
    float b = (x + w * 0.5) / width;
    return saturate((band_sum(b) - band_sum(a)) * width / w);
}

// A line of the paint's width whose outer edge is at distance 0, on the side below it.
static float painted(constant Globals& g, float d, float w)
{
    return inside(d + g.paint.w * 0.5, w, g.paint.w * 0.5);
}

// across: how wide a pixel is on the ground along x and z.
// w: how much of it is paint.
static float4 field_color(constant Globals& g, float2 p, float2 across)
{
    float2 m = p - g.circle.xy;
    // Near the eye the bands are plainer, the light one growing lighter: there they lie behind nobody.
    float band = bands(abs(m.x) + abs(m.y) * g.mown.x, max(across.x + across.y * g.mown.x, 0.12), g.dark.w);
    float plain = 1.0 + g.mown.w * (1.0 - smoothstep(BANDS_PLAIN, BANDS_FAR, length(g.eye.xz - p)));
    float3 c = mix(g.dark.rgb, g.light.rgb, band * plain);
    c *= 1.0 + g.light.w * (0.5 - smoothstep(0.0, 1.0, length(m) / 38.0));
    float w = max(length(across), 0.004);
    float a = box_distance(p, g.box_a);
    float b = box_distance(p, g.box_b);
    float wx = max(across.x, 0.004);
    float r = length(m);
    float2 away = m / max(r, 1e-3);
    float wr = max(length(away * across), 0.004);
    c *= 1.0 - g.mown.y * saturate(0.5 - min(a, b) / w) - g.mown.z * saturate(0.5 - (r - g.circle.z) / wr);
    float lines = inside(m.x, wx, g.paint.w * 0.5);
    lines = max(lines, painted(g, r - g.circle.z, wr));
    lines = max(lines, inside(r, wr, g.circle.w));
    lines = max(lines, max(painted(g, a, w), painted(g, b, w)));
    if (g.border.x > 0.0 && min(a, b) > 0.0)       // the line round the field stops at the boxes
        lines = max(lines, painted(g, g.border.x - wall_distance(g, p), w));
    c = mix(c, g.paint.rgb, lines);
    if (g.border.w > 0.0)
    {
        float open = saturate(wall_distance(g, p) / g.border.w);
        c *= mix(0.62, 1.0, open * (2.0 - open));
    }
    return float4(c, lines);
}

// Metres to the nearest paint, below 0 on it.
static float paint_distance(constant Globals& g, float2 p)
{
    float2 m = p - g.circle.xy;
    float half_width = g.paint.w * 0.5;
    float a = box_distance(p, g.box_a);
    float b = box_distance(p, g.box_b);
    float r = length(m);
    float d = min(abs(m.x), min(abs(r - g.circle.z + half_width), min(abs(a + half_width), abs(b + half_width))));
    if (g.border.x > 0.0 && min(a, b) > 0.0)
        d = min(d, abs(g.border.x - wall_distance(g, p) + half_width));
    return min(d - half_width, r - g.circle.w);
}

static float number(float seed, float k)
{
    return fract(sin(seed * 91.345 + k * 47.853) * 43758.5453);
}

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& g [[buffer(0)]])
{
    VertexOutput output;
    float3 at;
    if (input.place.z > 2.5)
    {
        at = float3(input.place.x, g.blade.w, input.place.y);
        output.color = float3(0.0);
        output.ground = 1.0;
        output.world_position = at;
        output.position = g.projection * float4(at, 1.0);
        return output;
    }

    // The patch's cell, where it is nearest to the eye.
    float2 cell = (floor(input.place.xy / g.patch_.y) + 0.5) * g.patch_.y;
    float2 root = input.place.xy + g.patch_.x * round((g.eye.xz - cell) / g.patch_.x);
    float seed = input.place.w;
    float3 to_eye = g.eye.xyz - float3(root.x, g.blade.w, root.y);
    float distance_ = length(to_eye);
    float size = 1.0 - smoothstep(0.62, 1.0, distance_ / g.patch_.z);
    float height = g.blade.x * (0.65 + 0.6 * number(seed, 1.0)) * size;
    float grow = wall_distance(g, root);
    if (size <= 0.02 || grow < 0.01)
    {
        output.color = float3(0.0);
        output.ground = 0.0;
        output.world_position = float3(0.0);
        output.position = float4(0.0, 0.0, -1.0, 1.0);      // out of the picture
        return output;
    }

    float4 field = field_color(g, root, float2(0.03));
    height *= mix(0.25, 1.0, smoothstep(0.0, 0.14, paint_distance(g, root)));     // painted grass lies flat, and what stands beside it is short: a line has a clean edge

    float turn = number(seed, 2.0) * 6.2831853;
    float2 side = float2(cos(turn), sin(turn));
    float lean_way = number(seed, 3.0) * 6.2831853;
    float2 lean = float2(cos(lean_way), sin(lean_way)) * (height * 0.55 * number(seed, 4.0));
    float wave = sin(g.time * 1.1 + root.x * 0.35 + root.y * 0.22) + 0.5 * sin(g.time * 2.3 + root.x * 0.9 - root.y * 0.7 + seed * 2.0);
    lean += float2(0.8, 0.6) * (wave * g.blade.z * height);
    for (uint i = 0; i < uint(g.border.z); i++)
    {
        float2 d = root - g.pressed[i].xy;
        float reach = length(d) / g.pressed[i].z;
        float down = saturate(1.6 - 1.6 * reach) * g.pressed[i].w;
        lean += d / max(length(d), 1e-3) * (down * height * 0.9);
        height *= 1.0 - 0.8 * down;
    }

    // Never thinner than most of a pixel: what is thinner flickers.
    float width = max(g.blade.y * (0.75 + 0.5 * number(seed, 5.0)), g.eye.w * distance_ * 0.9) * mix(0.6, 1.0, size);
    at = float3(root.x, g.blade.w, root.y);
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
    float shade = mix(mix(g.tone.x, g.tone.y, up) + (number(seed, 6.0) - 0.5) * g.tone.z, 1.0, field.w);
    float near_ = 1.0 - smoothstep(0.45, 0.95, distance_ / g.tone.w);
    output.color = c * mix(1.0, shade, near_);
    output.ground = 0.0;
    output.world_position = at;
    output.position = g.projection * float4(at, 1.0);
    return output;
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& g [[buffer(0)]],
                        constant Environment& environment [[buffer(2)]],
                        constant Capsules& capsules [[buffer(3)]],
                        texture2d<float> ssao_texture [[texture(5)]],
                        texture2d<float> light_data [[texture(7)]],
                        depth2d<float> shadow_map [[texture(8)]],
                        sampler shadow_sampler [[sampler(9)]],
                        depth2d<float> shadow_base [[texture(11)]],
                        texture2d<float> sun_shafts [[texture(12)]],
                        sampler shafts_sampler [[sampler(13)]])
{
    float3 at = input.world_position;
    float2 across = sqrt(dfdx(at.xz) * dfdx(at.xz) + dfdy(at.xz) * dfdy(at.xz));
    float3 n = float3(0.0, 1.0, 0.0);
    float shadow = env_sun_shadow(environment, shadow_map, shadow_base, shadow_sampler, at, n);
    float3 base = input.color;
    if (input.ground > 0.5)
    {
        float4 field = field_color(g, at.xz, across);
        base = field.rgb;
        float near_ = 1.0 - smoothstep(0.45, 0.95, length(g.eye.xyz - at) / g.tone.w);
        base *= mix(1.0, g.tone.x, near_ * g.patch_.w * (1.0 - field.w));
    }
    float2 occ = env_capsule_occlusion(environment, capsules, at, n);
    occ.x *= env_ssao(environment, ssao_texture, input.position.xy);
    float3 shade = env_ambient(environment, n);
    float3 lit = env_surface_ao(environment, base, n, shadow, occ, 0.0, shade);
    if (environment.env_clusters.w > 0.5)
        lit += base * point_lights(environment, light_data, at, n) * occ.y;
    return float4(env_finish(environment, lit, at, 0.0, sun_shafts, shafts_sampler), 1.0);
}
