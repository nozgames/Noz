//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Projected ground decals (Decals3D.cs). Each decal is a box around its center: the box's
//  back faces cover every pixel whose view ray passes through it (front faces are collapsed in
//  the vertex stage, so each pixel is shaded once, camera inside the box or not). The pixel
//  stage reads the depth drawn so far (Graphics.CopyPassDepth, bound as scene_depth),
//  rebuilds the world position, and shades only where that surface lies inside the box and
//  faces up (its normal from the neighbouring depths, the nearer side of each edge, so stair
//  noses and ledges don't smear), or is a step's short riser (free air just above it, solid
//  just below; riser()), so stairs still read from below. The pattern is evaluated in the decal's own XZ plane in
//  meters, so it lies on stair treads, slopes and the floor under a ledge and stays crisp at
//  any resolution.
//
//  Up to 6 layers composited bottom to top, each with a colour, an emission (1: the colour
//  unlit, above: brighter, as lit3d's), a feather (soft edges, m), a minimum width in pixels
//  (thin parts stay visible far away and at grazing angles) and its own pattern (DecalPattern):
//    0 Rings: a band from inner to outer radius (inner 0: a disc), optional dashes (count, duty,
//      rotation); a decal-wide value noise can roughen every ring radius (a scorch);
//    1 Cracks: jagged radial cracks grown to a length (spawn marks);
//    2 ClawGouges: three tapered parallel slashes along local +x (a wolf's mark);
//    3 EarthHole: a ragged dark disc with a churned texture;
//    4 Box: a rectangle, 5 Sector: a slice of a disc; for both the band is an inset from the
//      shape's boundary (0 to a width: its border, 0 to more: all of it);
//    6 Burst: a blast's soot, darkest in the middle, out along uneven soft rays, broken at the rim;
//    7 Star: a blast's mark as flat shapes: straight-sided rays of uneven length, loose diamonds beyond them.
//  Unlit (telegraphs read the same everywhere), but paint on the surface (decal_light, Decals3D.
//  Painted) takes the light there in a level with baked light; the level's fog and grade apply as to lit3d's emissive draws (less fog the more
//  emissive).
//
//  New patterns: add a case to pattern_coverage below (and a value to DecalPattern); the
//  layer's shape.xyz are its parameters, band/style keep their meaning where they apply.
//

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE_DEPTH(scene_depth, 1)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)
NOZ_TEXTURE_DEPTH(shadow_map, 8)
NOZ_SAMPLER(shadow_sampler, 9)
NOZ_TEXTURE_DEPTH(shadow_base, 11)
NOZ_TEXTURE2D(shadow_blocks, 12)

#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SHADOW_BLOCKS

#include "../../engine/shader/lighting3d.hlsli"

#define DECAL_MAX_LAYERS 6

struct DecalLayer
{
    float4 color;       // rgb, a
    float4 band;        // x: inner radius (m), y: outer radius (m), z: emission, w: feather (m)
    float4 style;       // x: dashes (0 = solid), y: dash duty 0..1, z: dash rotation (rad), w: min width (px)
    float4 shape;       // xyz: the pattern's parameters, w: the pattern (DecalPattern)
};

cbuffer globals : register(b0)
{
    float4x4 projection;            // the view-projection
    float time;
    float3 globals_pad;
    float4x4 inv_view_projection;   // byte 80: clip -> world
    float4 decal_center;            // xyz: center (on the surface), w: half extent of the box in x/z (m)
    float4 decal_box;               // x: below the center (m), y: above (m), z: cos yaw, w: sin yaw
    float4 decal_shape;             // x: noise amount (fraction of the radius), y: noise scale (1/m), z: seed, w: layer count
    float4 decal_view;              // xyz: camera position, w: pattern
    float4 decal_up;                // xyz: the box's up (a surface normal), w: 1 oriented (any surface), 0 a ground decal (world up, stair risers)
    float4 decal_light;             // painted on the surface (Decals3D.Painted): the baked light there, w: 1 = take it; 0: the colours as they are
    float4 decal_lamps;             // ... and how much of each lamp channel reaches it
    DecalLayer layers[DECAL_MAX_LAYERS];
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
};

float2 to_decal(float2 v)
{
    // World x/z -> the decal's turned frame (yaw: the pattern's rotation).
    return float2(v.x * decal_box.z + v.y * decal_box.w, -v.x * decal_box.w + v.y * decal_box.z);
}

float2 from_decal(float2 v)
{
    return float2(v.x * decal_box.z - v.y * decal_box.w, v.x * decal_box.w + v.y * decal_box.z);
}

// The decal box's axes: world x, y, z for a ground decal; for an oriented one (a bullet hole on
// a wall) y is decal_up and x, z any two axes across it (yaw turns the pattern within them).
void decal_frame(out float3 ax, out float3 ay, out float3 az)
{
    if (decal_up.w < 0.5)
    {
        ax = float3(1.0, 0.0, 0.0); ay = float3(0.0, 1.0, 0.0); az = float3(0.0, 0.0, 1.0);
        return;
    }
    ay = normalize(decal_up.xyz);
    float3 r = abs(ay.y) < 0.95 ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0);
    ax = normalize(cross(r, ay));
    az = cross(ax, ay);
}

VertexOutput vs_main(VertexInput input)
{
    // The unit cube (24 vertices, a normal per face) onto the decal's box.
    float3 p = input.position;
    float3 ax, ay, az;
    decal_frame(ax, ay, az);
    float2 xz = from_decal(p.xz * decal_center.w);
    float3 world = decal_center.xyz + ax * xz.x + ay * (p.y < 0.0 ? -decal_box.x : decal_box.y) + az * xz.y;
    float2 nxz = from_decal(input.normal.xz);
    float3 n = ax * nxz.x + ay * input.normal.y + az * nxz.y;

    VertexOutput output;
    if (dot(n, decal_view.xyz - world) > 0.0)
        output.position = float4(2.0, 2.0, 2.0, 1.0);   // a front face: outside the clip volume
    else
        output.position = mul(projection, float4(world, 1.0));
    return output;
}

float3 world_at(int2 pixel, float2 size, out float depth)
{
    depth = scene_depth().Load(int3(pixel, 0));
    float2 ndc = float2((pixel.x + 0.5) / size.x * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / size.y * 2.0);
    float4 w = mul(inv_view_projection, float4(ndc, depth, 1.0));
    return w.xyz / w.w;
}

// The world point at the depth drawn where q projects, and q's own distance from the camera:
// false when q is off screen or behind the camera.
bool scene_behind(float3 q, float2 size, out float scene_distance, out float q_distance)
{
    scene_distance = 0.0;
    q_distance = 0.0;
    float4 c = mul(projection, float4(q, 1.0));
    if (c.w <= 1e-4)
        return false;
    float2 ndc = c.xy / c.w;
    int2 pixel = int2((ndc.x * 0.5 + 0.5) * size.x, (0.5 - ndc.y * 0.5) * size.y);
    if (any(pixel < 0) || any(pixel >= int2(size)))
        return false;
    float depth;
    float3 s = world_at(pixel, size, depth);
    scene_distance = depth > 0.0 ? length(s - decal_view.xyz) : 1e6;
    q_distance = length(q - decal_view.xyz);
    return true;
}

// 0..1: a steep surface that is a step's riser, not a wall: free air a little above it and
// solid a little below it (a wall goes on up; the bottom of a wall has the floor in front).
#define RISER_HEIGHT 0.32
float riser(float3 p, float2 size)
{
    float scene_up, q_up, scene_down, q_down;
    if (!scene_behind(p + float3(0.0, RISER_HEIGHT, 0.0), size, scene_up, q_up) ||
        !scene_behind(p - float3(0.0, RISER_HEIGHT, 0.0), size, scene_down, q_down))
        return 0.0;
    float free_above = saturate((scene_up - q_up - 0.04) / 0.08);
    float solid_below = saturate((q_down - scene_down - 0.04) / 0.08);
    return free_above * solid_below;
}

float hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

// A grid corner's value, by integers: hash21 multiplies rounding up so far that the cells either
// side of a corner could get different values for it, a straight seam through the noise.
float hash_corner(int2 c)
{
    uint h = uint(c.x) * 0x9E3779B1u ^ uint(c.y) * 0x85EBCA77u;
    h = (h ^ h >> 15) * 0x2C1B3C6Du;
    h = (h ^ h >> 12) * 0x297A2D39u;
    return float((h ^ h >> 15) & 0xFFFFFFu) / 16777216.0;
}

float value_noise(float2 p)
{
    int2 i = int2(floor(p));
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = hash_corner(i);
    float b = hash_corner(i + int2(1, 0));
    float c = hash_corner(i + int2(0, 1));
    float d = hash_corner(i + int2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// 0..1: how much of layer covers the point at radius r (m), angle a (rad), with px meters
// of radius per pixel (antialiasing and the minimum width).
float ring_coverage(DecalLayer layer, float r, float a, float px)
{
    float inner = layer.band.x;
    float outer = layer.band.y;
    float min_width = layer.style.w * px;
    if (inner > 0.0 && outer - inner < min_width)
    {
        float mid = (inner + outer) * 0.5;
        inner = max(mid - min_width * 0.5, 0.0);
        outer = mid + min_width * 0.5;
    }
    float soft = layer.band.w + px;
    float cover = 1.0 - smoothstep(outer - soft * 0.5, outer + soft * 0.5, r);
    if (inner > 0.0)
        cover *= smoothstep(inner - soft * 0.5, inner + soft * 0.5, r);
    if (layer.style.x > 0.0)
    {
        // Dashes round the circle: duty of each of style.x cycles is on.
        float cycles = layer.style.x;
        float t = frac((a + layer.style.z) * (cycles / 6.2831853));
        float aa = max(px / max(r, 1e-3) * cycles / 6.2831853, 1e-4);
        float duty = layer.style.y;
        cover *= saturate((duty - t) / aa + 0.5) * saturate(t / aa + 0.5);
    }
    return cover;
}

// The pixel's footprint (m) along unit direction d of the decal's frame: how far one pixel
// step on screen moves along d (fdx, fdy: the pixel's neighbours' offsets in the decal frame).
float footprint(float2 d, float2 fdx, float2 fdy)
{
    return clamp(abs(dot(d, fdx)) + abs(dot(d, fdy)), 1e-4, 0.25);
}

// Distance from p to segment ab, t: where along it (0..1) the nearest point lies.
float segment_distance(float2 p, float2 a, float2 b, out float t)
{
    float2 ab = b - a;
    t = saturate(dot(p - a, ab) / max(dot(ab, ab), 1e-8));
    return length(p - a - ab * t);
}

// 0..1 across a line of half width hw at distance d, soft (m) wide edges.
float line_cover(float d, float hw, float soft)
{
    return 1.0 - smoothstep(hw - soft * 0.5, hw + soft * 0.5, d);
}

// Cracks (DecalPattern.Cracks): band.x the start radius, band.y the full reach (1.06 of the
// mark's footprint radius), shape.x the grown length (m), shape.y seed, shape.z width (m).
float cracks_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float start = layer.band.x;
    float reach = layer.band.y;
    float grown = layer.shape.x;
    float seed = layer.shape.y;
    float width = layer.shape.z;
    if (grown <= start)
        return 0.0;
    float fr = reach / 1.06;                        // the footprint radius
    float count = 6.0 + round(2.0 * fr);
    float sector = 6.2831853 / count;
    float a = atan2(q.y, q.x);
    float ks = floor(a / sector);
    float best = 0.0;
    [unroll]
    for (int n = -1; n <= 1; n++)
    {
        float k = ks + n;
        k = k - count * floor(k / count);           // 0..count-1
        float h0 = hash21(float2(k * 1.37 + 0.11, seed));
        float h1 = hash21(float2(k * 2.11 + 17.3, seed));
        float h2 = hash21(float2(k * 3.07 + 41.7, seed));
        float ang = (k + 0.35 * h0) * sector;
        float2 dir = float2(cos(ang), sin(ang));
        float2 across = float2(-dir.y, dir.x);
        float along = dot(q, dir);
        // Grown up to `grown` along its direction (and never past the reach).
        float grow = saturate((min(grown, reach) - along) / footprint(dir, fdx, fdy) + 0.5);
        if (grow <= 0.0)
            continue;
        float step = (reach - start) / 3.0;
        float2 p0 = dir * start;
        float2 p1 = dir * (start + step) + across * ((h1 - 0.5) * 0.22 * fr);
        float2 p2 = dir * (start + step * 2.0) + across * ((h2 - 0.5) * 0.22 * fr);
        float2 p3 = dir * reach;
        float t;
        float2 sd;
        float c = 0.0;
        // Each segment thinner outward (0.9, 0.65, 0.4 of width), never under the minimum.
        float d0 = segment_distance(q, p0, p1, t);
        sd = normalize(p1 - p0);
        float f0 = footprint(float2(-sd.y, sd.x), fdx, fdy);
        c = max(c, line_cover(d0, max(width * 0.45, layer.style.w * f0 * 0.5), layer.band.w + f0));
        float d1 = segment_distance(q, p1, p2, t);
        sd = normalize(p2 - p1);
        float f1 = footprint(float2(-sd.y, sd.x), fdx, fdy);
        c = max(c, line_cover(d1, max(width * lerp(0.45, 0.325, t), layer.style.w * f1 * 0.5), layer.band.w + f1));
        float d2 = segment_distance(q, p2, p3, t);
        sd = normalize(p3 - p2);
        float f2 = footprint(float2(-sd.y, sd.x), fdx, fdy);
        c = max(c, line_cover(d2, max(width * lerp(0.325, 0.2, t), layer.style.w * f2 * 0.5), layer.band.w + f2));
        best = max(best, c * grow);
    }
    return best;
}

// Claw gouges (DecalPattern.ClawGouges): band.y the mark's radius r, shape.x reach 0..1,
// shape.y width (m) at the middle, shape.z seed.
float gouges_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float r = layer.band.y;
    float reach = layer.shape.x;
    float width = layer.shape.y;
    if (reach <= 0.0)
        return 0.0;
    float fy = footprint(float2(0.0, 1.0), fdx, fdy);
    float fx = footprint(float2(1.0, 0.0), fdx, fdy);
    float hw = max(width * 0.5, layer.style.w * fy * 0.5);
    float soft = layer.band.w + fy;
    float best = 0.0;
    [unroll]
    for (int k = -1; k <= 1; k++)
    {
        float ak = abs((float)k);
        float back = -(0.85 - 0.1 * ak) * r;
        float len = (1.7 - 0.2 * ak) * r * reach;
        float t = (q.x - back) / max(len, 1e-3);
        if (t < -0.05 || t > 1.05)
            continue;
        // A slight rake bow (all the same way), a little different per claw.
        float h = hash21(float2(k + 3.0, layer.shape.z));
        float y = k * 0.26 * r + (0.03 + 0.03 * h) * r * (1.0 - 4.0 * (t - 0.5) * (t - 0.5));
        float profile = sqrt(saturate(4.0 * t * (1.0 - t)));
        float ends = saturate(t * len / fx + 0.5) * saturate((1.0 - t) * len / fx + 0.5);
        best = max(best, line_cover(abs(q.y - y), hw * profile, soft) * ends);
    }
    return best;
}

// The earth hole (DecalPattern.EarthHole): band.y radius, shape.x stretch along local +x,
// shape.y seed, shape.z the churn's rotation (rad).
float hole_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float radius = layer.band.y;
    float seed = layer.shape.y;
    float2 s = float2(q.x / max(layer.shape.x, 0.1), q.y);
    float r = length(s);
    float2 dir = r > 1e-4 ? s / r : float2(1.0, 0.0);
    float edge = radius * (0.92 + 0.14 * value_noise(dir * 2.3 + seed));     // ragged
    float x = r / edge;
    float px = footprint(dir, fdx, fdy) / edge;
    float soft = layer.band.w / edge + px;
    return 1.0 - smoothstep(1.0 - soft * 0.5, 1.0 + soft * 0.5, x);        // one flat tone up to its ragged edge
}

// The insets (DecalPattern.Box, DecalPattern.Sector): sd is the signed distance (m) to the
// shape's boundary, negative inside; the layer covers what lies band.x to band.y inside it (0 to a
// width: its border; 0 to more than the shape: all of it), never thinner than style.w pixels.
float inset_coverage(DecalLayer layer, float sd, float px)
{
    float e = -sd;
    float inner = layer.band.x;
    float outer = layer.band.y;
    float min_width = layer.style.w * px;
    if (outer - inner < min_width)
        outer = inner + min_width;
    float soft = layer.band.w + px;
    return smoothstep(inner - soft * 0.5, inner + soft * 0.5, e) * (1.0 - smoothstep(outer - soft * 0.5, outer + soft * 0.5, e));
}

// A rectangle (DecalPattern.Box): shape.x half its length along local +x, shape.y half its
// width, shape.z its centre along local +x.
float box_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float2 d = abs(q - float2(layer.shape.z, 0.0)) - layer.shape.xy;
    float sd = length(max(d, float2(0.0, 0.0))) + min(max(d.x, d.y), 0.0);
    float2 dir = d.x > d.y ? float2(1.0, 0.0) : float2(0.0, 1.0);
    return inset_coverage(layer, sd, footprint(dir, fdx, fdy));
}

// A sector round the centre (DecalPattern.Sector) facing local +x: shape.x its half angle (rad,
// under pi), shape.y its radius.
float sector_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float radius = layer.shape.y;
    float2 c = float2(sin(layer.shape.x), cos(layer.shape.x));
    float2 p = float2(abs(q.y), q.x);
    float l = length(p) - radius;
    float m = length(p - c * clamp(dot(p, c), 0.0, radius));
    float sd = max(l, m * sign(c.y * p.x - c.x * p.y));
    float r = length(q);
    float2 dir = r > 1e-4 ? q / r : float2(1.0, 0.0);
    return inset_coverage(layer, sd, footprint(dir, fdx, fdy));
}

// The blast (DecalPattern.Burst): band.y its reach (m), shape.x how far it has grown (0..1),
// shape.y seed, shape.z stretch along local +x (1: round). Darkest in the middle, thinning out
// along soft rays of uneven length (noise round a circle, so no seam), the rim broken into specks.
float burst_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float reach = layer.band.y * saturate(layer.shape.x);
    if (reach <= 1e-3)
        return 0.0;
    float seed = layer.shape.y;
    float2 s = float2(q.x / max(layer.shape.z, 0.1), q.y);
    float r = length(s);
    // How far it reaches each way: lobes and rays of sines with whole frequencies (so no seam), each
    // at its own seeded phase; value noise round a circle would step, flat at each line of its grid.
    float th = atan2(s.y, s.x);
    float edge = 0.38
        + 0.18 * (0.5 + 0.5 * sin(2.0 * th + 6.2832 * hash21(float2(seed, 1.7))))
        + 0.12 * (0.5 + 0.5 * sin(3.0 * th + 6.2832 * hash21(float2(seed, 2.9))))
        + 0.24 * pow(0.5 + 0.5 * sin(7.0 * th + 6.2832 * hash21(float2(seed, 4.3))), 2.0)
        + 0.16 * pow(0.5 + 0.5 * sin(11.0 * th + 6.2832 * hash21(float2(seed, 5.1))), 3.0);
    edge *= reach;
    float2 dir = r > 1e-4 ? s / r : float2(1.0, 0.0);
    float x = r / edge;
    float soft = (layer.band.w + footprint(dir, fdx, fdy)) / edge;
    float fall = saturate(1.0 - x);
    float cover = fall * fall * (3.0 - 2.0 * fall) * (1.0 - smoothstep(1.0 - soft, 1.0, x));
    // Broken toward the rim: crossed waves at seeded phases (value noise shows its grid here).
    float2 t = s / reach;
    float speck = 0.5 + 0.17 * (sin(dot(t, float2(9.1, 4.3)) + 6.2832 * hash21(float2(seed, 9.3)))
                              + sin(dot(t, float2(-3.7, 10.2)) + 6.2832 * hash21(float2(seed, 11.9)))
                              + sin(dot(t, float2(13.3, -8.9)) + 6.2832 * hash21(float2(seed, 13.1))));
    cover *= saturate(0.35 + 1.4 * fall + (speck - 0.5) * 1.2);
    return cover;
}

#define STAR_CORNERS 18.0
#define STAR_SECTOR 0.34906585

// One corner of the star, of a reach of 1: ray tips (odd) of uneven length and the notches between them.
float2 star_corner(float k, float seed)
{
    k = k - STAR_CORNERS * floor(k / STAR_CORNERS);
    float h = hash21(float2(k * 1.31 + 0.7, seed));
    float far = frac(k * 0.5) > 0.25 ? 0.46 + 0.34 * h : 0.24 + 0.14 * h;
    float a = k * STAR_SECTOR;
    return far * float2(cos(a), sin(a));
}

// The star (DecalPattern.Star): a blast's mark as flat shapes with hard straight sides: nine rays of uneven length
// round one body, and beyond each ray a loose diamond or two. band.y its reach (m), shape.x how far it has grown
// (0..1), shape.y seed, shape.z stretch along local +x (1: round).
float star_coverage(DecalLayer layer, float2 q, float2 fdx, float2 fdy)
{
    float reach = layer.band.y * saturate(layer.shape.x);
    if (reach <= 1e-3)
        return 0.0;
    float seed = layer.shape.y;
    float2 s = float2(q.x / max(layer.shape.z, 0.1), q.y) / reach;
    float a = atan2(s.y, s.x);
    float k = floor(a / STAR_SECTOR);
    float2 from = star_corner(k, seed);
    float2 along = normalize(star_corner(k + 1.0, seed) - from);
    float2 out_of = float2(along.y, -along.x);
    float cover = saturate(0.5 - dot(s - from, out_of) * reach / footprint(out_of, fdx, fdy));
    // The loose ones, one to a sector: |along| / length + |across| / width = 1 is a diamond's edge.
    float h = hash21(float2(k * 2.17 + 5.3, seed + 3.1));
    float ray = (k + 0.3 + 0.4 * h) * STAR_SECTOR;
    float2 dir = float2(cos(ray), sin(ray));
    float2 p = float2(dot(s, dir) - (0.62 + 0.3 * frac(h * 7.3)), dot(s, float2(-dir.y, dir.x)));
    float size = 0.05 + 0.07 * frac(h * 13.7);
    float gauge = abs(p.x) / size + abs(p.y) / (size * 0.42);
    float px = footprint(dir, fdx, fdy) / (reach * size * 0.4);
    return max(cover, saturate(0.5 - (gauge - 1.0) / px));
}

// q: the point in the decal's frame (m), r/a its radius and angle there, px meters of radius
// per pixel; fdx/fdy the neighbouring pixels' offsets in the decal's frame.
float pattern_coverage(DecalLayer layer, float2 q, float r, float a, float px, float2 fdx, float2 fdy)
{
    switch ((int)layer.shape.w)
    {
        case 1:
            return cracks_coverage(layer, q, fdx, fdy);
        case 2:
            return gouges_coverage(layer, q, fdx, fdy);
        case 3:
            return hole_coverage(layer, q, fdx, fdy);
        case 4:
            return box_coverage(layer, q, fdx, fdy);
        case 5:
            return sector_coverage(layer, q, fdx, fdy);
        case 6:
            return burst_coverage(layer, q, fdx, fdy);
        case 7:
            return star_coverage(layer, q, fdx, fdy);
        default:
            return ring_coverage(layer, r, a, px);
    }
}

// env_finish with the fog amount and tint worked out once for the pixel.
float3 decal_finish(float3 rgb, float fog, float3 fog_tint, float emission)
{
    if (!env_active())
        return rgb;
    rgb = lerp(rgb, fog_tint, fog * (1.0 - 0.6 * saturate(emission)));
    return env_grade_color(rgb);
}

// Paint on the surface (blood, a scorch, a bullet hole) is as dark as the surface is: its light over
// that of an open sunlit floor, which the colours are picked on.
float3 painted_light(float3 p, float3 n)
{
    float3 light = decal_light.rgb + env_sun_color.rgb * saturate(dot(n, -env_sun_direction.xyz)) * env_sun_shadow(p, n);
    if (env_clusters.w > 0.5)
        light += point_lights(p, n, decal_lamps);
    float3 open = env_ambient_up.rgb + env_sun_color.rgb * saturate(-env_sun_direction.y);
    return min(light / max(open, 1e-3), 1.25);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    uint w, h;
    scene_depth().GetDimensions(w, h);
    float2 size = float2(w, h);
    int2 pixel = int2(input.position.xy);

    float depth;
    float3 p = world_at(pixel, size, depth);
    if (depth <= 0.0)
        discard;                                    // sky: nothing drawn there

    float3 ax, ay, az;
    decal_frame(ax, ay, az);
    float3 offset = p - decal_center.xyz;
    float3 local = float3(dot(offset, ax), dot(offset, ay), dot(offset, az));
    float below = decal_box.x;
    float above = decal_box.y;
    float2 lxz = to_decal(local.xz);
    if (local.y < -below || local.y > above || abs(lxz.x) > decal_center.w || abs(lxz.y) > decal_center.w)
        discard;

    // The surface normal from the neighbours: on each axis the nearer one in depth, so a
    // pixel at a stair nose or a ledge uses its own surface, not the one beyond the edge.
    float dl, dr, dd, du;
    float3 pl = world_at(pixel + int2(-1, 0), size, dl);
    float3 pr = world_at(pixel + int2(1, 0), size, dr);
    float3 pu = world_at(pixel + int2(0, -1), size, du);
    float3 pd = world_at(pixel + int2(0, 1), size, dd);
    float3 dx = abs(dr - depth) < abs(depth - dl) ? pr - p : p - pl;
    float3 dy = abs(dd - depth) < abs(depth - du) ? pd - p : p - pu;
    float2 dxp = float2(dot(dx, ax), dot(dx, az));     // the neighbours' offsets across the decal
    float2 dyp = float2(dot(dy, ax), dot(dy, az));
    float3 n = normalize(cross(dy, dx));
    if (dot(n, decal_view.xyz - p) < 0.0)
        n = -n;
    float ny = dot(n, ay);
    float facing = smoothstep(0.42, 0.62, ny);      // floors and slopes, not walls (oriented: the surface it was put on)
    if (facing < 1.0 && abs(ny) < 0.62 && decal_up.w < 0.5)
        facing = max(facing, riser(p, size));       // ...but a stair's risers, so steps read from below
    float fade = facing * saturate((local.y + below) / 0.12) * saturate((above - local.y) / 0.12);
    if (fade <= 0.0)
        discard;

    // Radius in meters (roughened by the noise), its size per pixel, the angle.
    float r = length(local.xz);
    float2 radial = r > 1e-4 ? local.xz / r : float2(1.0, 0.0);
    float px = abs(dot(radial, dxp)) + abs(dot(radial, dyp));
    px = clamp(px, 1e-4, 0.25);
    if (decal_shape.x > 0.0)
        r *= 1.0 + decal_shape.x * (value_noise(float2(dot(p, ax), dot(p, az)) * decal_shape.y + decal_shape.z) * 2.0 - 1.0);
    float a = atan2(lxz.y, lxz.x);

    float fog = 0.0;
    float3 fog_tint = float3(0.0, 0.0, 0.0);
    if (env_active() && env_sun_color.w > 0.5)
    {
        fog = env_fog_amount(p);
        fog_tint = env_fog_tint(normalize(p - env_camera.xyz));
    }

    float3 paint = float3(1.0, 1.0, 1.0);
    if (decal_light.w > 0.5)
        paint = painted_light(p, ay);

    // Layers bottom to top, "over", premultiplied.
    int count = min((int)decal_shape.w, DECAL_MAX_LAYERS);
    float2 fdx = to_decal(dxp);
    float2 fdy = to_decal(dyp);
    float3 rgb = float3(0.0, 0.0, 0.0);
    float alpha = 0.0;
    for (int i = 0; i < count; i++)
    {
        DecalLayer layer = layers[i];
        float cover = layer.color.a * pattern_coverage(layer, lxz, r, a, px, fdx, fdy) * fade;
        if (cover <= 0.0)
            continue;
        float emission = layer.band.z;
        float3 c = decal_finish(layer.color.rgb * paint * max(emission, 1.0), fog, fog_tint, emission);
        rgb = c * cover + rgb * (1.0 - cover);
        alpha = cover + alpha * (1.0 - cover);
    }
    if (alpha <= 0.0)
        discard;
    return float4(rgb, alpha);
}
