//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An energy shell hugging a posed skinned mesh (Shells3D.cs): the body's own surface, welded
//  and pushed out along smooth normals, posed by the palette row the body was drawn with this
//  frame. Premultiplied, unlit, depth tested against the body and the world, no depth write.
//
//  Standing it is two flat tones with a hard line between them: a thin see-through fill and a
//  rim along the silhouette. Only faces turned to the eye are drawn. A third, hot tone:
//    grow      0..1: the shell spreads over the body from shell_grow.xyz, its front in it;
//    hits      up to 4 rings running out over the surface from a point, thinning;
//    flash     above 0.5 the whole shell in it;
//    shatter   0..1: the surface breaks into its shards (groups of triangles made with the
//              mesh, each turning and flying out from the body), opaque, hot at first,
//              which shrink to nothing.
//
//  Draw parameters: Shell3DParams (Shells3D.cs). The level's fog and grade apply as to
//  vfx3d's premultiplied particles. Twin: shell3d.metal.
//

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(joint_palette, 1)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)

#include "../../engine/shader/lighting3d.hlsli"

#define SHELL_MAX_HITS 4

cbuffer globals : register(b0)
{
    float4x4 projection;            // the model-view-projection
    float time;
    float3 globals_pad;
    float4x4 model;                 // byte 80: the body's model matrix
    float4 shell_color;             // rgb, a: how much the fill covers the body
    float4 shell_rim;               // rgb, a: how far in from the silhouette it reaches, 0..1
    float4 shell_shape;             // x: distance off the surface (m), y: at least this per metre from the eye, z: grow 0..1, w: shatter 0..1
    float4 shell_grow;              // xyz: where it grows from (posed model space), w: the reach of grow 1 (m)
    float4 shell_hot;               // rgb: hits, the growing front, the shards' first moment
    float4 shell_state;             // x: flash 0..1, y: how far a hit's ring runs (m), z: hits, w: joint palette row
    float4 shell_camera;            // xyz: the eye (world), w: opacity of the whole shell
    float4 shell_burst;             // xyz: the middle the shards fly from (posed model space), w: how far they fly (m)
    float4 shell_hits[SHELL_MAX_HITS];  // xyz: the point (posed model space), w: age 0..1
};

struct VertexInput
{
    float3 position : LOC0;         // bind pose
    float3 normal : LOC1;           // smooth
    float4 shard : LOC4;            // xyz: the middle of its shard (bind pose), w: the shard's own random number
    int4 joints : LOC5;
    float4 weights : LOC6;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float3 normal : TEXCOORD0;      // world
    float3 world : TEXCOORD1;
    float3 posed : TEXCOORD3;       // model space, posed (grow, hits)
    float seed : TEXCOORD4;
};

void accumulate(int row, int joint, float weight, float4 p, float4 n, float4 s, inout float3 position, inout float3 normal, inout float3 shard)
{
    if (weight <= 0.0)
        return;
    Texture2D<float4> palette = joint_palette();
    float4 c0 = palette.Load(int3(joint * 3 + 0, row, 0));
    float4 c1 = palette.Load(int3(joint * 3 + 1, row, 0));
    float4 c2 = palette.Load(int3(joint * 3 + 2, row, 0));
    position += weight * float3(dot(c0, p), dot(c1, p), dot(c2, p));
    normal += weight * float3(dot(c0, n), dot(c1, n), dot(c2, n));
    shard += weight * float3(dot(c0, s), dot(c1, s), dot(c2, s));
}

// v turned by angle about the unit axis.
float3 turned(float3 v, float3 axis, float angle)
{
    float s = sin(angle);
    float c = cos(angle);
    return v * c + cross(axis, v) * s + axis * (dot(axis, v) * (1.0 - c));
}

VertexOutput vs_main(VertexInput input)
{
    int row = (int)shell_state.w;
    float4 p = float4(input.position, 1.0);
    float4 n = float4(input.normal, 0.0);
    float4 s = float4(input.shard.xyz, 1.0);
    float3 position = float3(0.0, 0.0, 0.0);
    float3 normal = float3(0.0, 0.0, 0.0);
    float3 shard = float3(0.0, 0.0, 0.0);
    accumulate(row, input.joints.x, input.weights.x, p, n, s, position, normal, shard);
    accumulate(row, input.joints.y, input.weights.y, p, n, s, position, normal, shard);
    accumulate(row, input.joints.z, input.weights.z, p, n, s, position, normal, shard);
    accumulate(row, input.joints.w, input.weights.w, p, n, s, position, normal, shard);
    normal = normalize(normal + float3(0.0, 1e-5, 0.0));

    // Thicker far away, so it never thins to nothing on screen.
    float3 at = mul(model, float4(position, 1.0)).xyz;
    float offset = max(shell_shape.x, shell_shape.y * length(shell_camera.xyz - at));
    position += normal * offset;
    shard += normal * offset;

    float shatter = shell_shape.w;
    if (shatter > 0.0)
    {
        float seed = input.shard.w;
        float seed2 = frac(seed * 7.31 + 0.17);
        float seed3 = frac(seed * 13.7 + 0.53);
        float3 away = shard - shell_burst.xyz;
        away.y *= 0.6;
        away = normalize(away + (float3(seed, seed2, seed3) - 0.5) * 0.25 + float3(0.0, 1e-4, 0.0));
        float gone = 1.0 - (1.0 - shatter) * (1.0 - shatter);       // fast out, then slowing
        float fly = shell_burst.w * (0.45 + 0.75 * seed) * gone;
        float3 axis = normalize(float3(seed2 - 0.5, seed3 - 0.5, seed - 0.5) + float3(1e-4, 0.0, 0.0));
        float spin = (2.5 + 5.0 * seed3) * gone;
        float size = 1.0 - smoothstep(0.3, 1.0, shatter);
        float3 local = turned(position - shard, axis, spin) * size;
        normal = turned(normal, axis, spin);
        float3 drop = float3(0.0, -0.9 * shatter * shatter * (0.6 + 0.8 * seed2), 0.0);
        position = shard + local + away * fly + drop;
    }

    VertexOutput output;
    output.position = mul(projection, float4(position, 1.0));
    output.normal = mul(model, float4(normal, 0.0)).xyz;
    output.world = mul(model, float4(position, 1.0)).xyz;
    output.posed = position;
    output.seed = input.shard.w;
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float3 to_eye = normalize(shell_camera.xyz - input.world);
    float3 n = normalize(input.normal);
    // The triangle's own plane, on the smooth normal's side: which way it faces, and its facet.
    float3 facet = cross(ddx(input.world), ddy(input.world));
    facet = facet / max(length(facet), 1e-12);
    if (dot(facet, n) < 0.0) facet = -facet;
    float turned_to = dot(facet, to_eye);
    float shatter = shell_shape.w;
    if (shatter <= 0.0 && turned_to <= 0.0)
        return float4(0.0, 0.0, 0.0, 0.0);

    // The rim: a hard line round the silhouette, on the smooth form with a little of the facets.
    float edge = 1.0 - saturate(abs(dot(normalize(n + facet * 0.12), to_eye)));
    float aa = max(fwidth(edge), 1e-4);
    float rim = shell_rim.a > 0.0 ? smoothstep(-aa, aa, edge - (1.0 - shell_rim.a)) : 0.0;
    float hot = shell_state.x > 0.5 ? 1.0 : 0.0;

    // Hits: a ring running out over the surface from the point, thinning.
    float px = max(length(fwidth(input.posed)) * 0.6, 1e-4);
    int hits = (int)shell_state.z;
    for (int i = 0; i < hits && i < SHELL_MAX_HITS; i++)
    {
        float age = shell_hits[i].w;
        if (age < 0.0 || age >= 1.0)
            continue;
        float d = length(input.posed - shell_hits[i].xyz);
        float reach = shell_state.y * (1.0 - (1.0 - age) * (1.0 - age));
        float wide = shell_state.y * 0.16 * (1.0 - age);
        hot = max(hot, 1.0 - smoothstep(wide - px, wide + px, abs(d - reach)));
    }

    // Growing over the body: nothing past the front, the front itself a band in the hot tone.
    if (shell_shape.z < 1.0)
    {
        float d = length(input.posed - shell_grow.xyz);
        float front = shell_shape.z * (shell_grow.w + 0.3);
        if (d > front)
            return float4(0.0, 0.0, 0.0, 0.0);
        hot = max(hot, front - d < 0.14 ? 1.0 : 0.0);
    }

    float3 tone = lerp(shell_color.rgb, shell_rim.rgb, rim);
    float alpha = lerp(shell_color.a, 0.92, rim);
    if (shatter > 0.0)
    {
        // Shards: whole, one tone each by the way it turns, the hot one at first.
        tone = abs(turned_to) > 0.72 ? shell_rim.rgb : shell_color.rgb;
        hot = shatter < 0.2 + 0.15 * input.seed ? 1.0 : 0.0;
        alpha = 1.0;
    }
    tone = lerp(tone, shell_hot.rgb, hot);
    alpha = max(alpha, hot * 0.92) * shell_camera.w;
    float3 rgb = tone * alpha;
    if (env_active())
    {
        float fog = env_sun_color.w > 0.5 ? env_fog_amount(input.world) * 0.6 : 0.0;
        rgb = lerp(rgb, env_fog_tint(normalize(input.world - env_camera.xyz)) * alpha, fog);
        rgb = env_grade_color(rgb);
    }
    return float4(rgb, alpha);
}
