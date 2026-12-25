//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  3D particles (VfxWorld3D): vs_instanced draws one VfxParticleInstance3D per instance
//  (slot 1, locations 5..10) on a quad or a mesh, its axes scaled by the particle's size;
//  vs_main draws trail strips already in world space (MeshVertex3D).
//
//  Unlit by default (the color as it is), or lit like lit3d with the level environment and
//  point lights (lighting3d.hlsli). Fog and grade apply to all: alpha and premultiplied
//  particles fog toward the fog color, additive ones fade into it.
//
//  A vector shape (vfx_shape.w): a diamond, an octagon, a chip, a cross or a round one in the particle's one colour,
//  its edge worked out here (one pixel wide at any size), no texture; uv carries the particle's
//  seed (x: how it is cut) and how much of its middle is gone (y).
//
//  Soft particles (vfx_soft.y > 0): scene_depth is a copy of the depth drawn before the
//  particles (Graphics.CopyPassDepth); a fragment fades out as it nears the surface behind it,
//  gone within vfx_soft.x meters of it and whole from vfx_soft.y on (along the view ray).
//

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(particle_texture, 1)
NOZ_SAMPLER(particle_sampler, 2)
NOZ_TEXTURE_DEPTH(scene_depth, 3)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)
NOZ_TEXTURE_DEPTH(shadow_map, 8)
NOZ_SAMPLER(shadow_sampler, 9)
NOZ_TEXTURE_DEPTH(shadow_base, 11)
NOZ_TEXTURE2D(shadow_blocks, 12)

#define LIGHTING3D_SHADOWS
#define LIGHTING3D_SHADOW_BLOCKS

#include "../../engine/shader/lighting3d.hlsli"

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 vfx_settings;    // x: lit, y: blend (0 alpha, 1 additive, 2 premultiply), z/w: camera fade near/far (m)
    float4 vfx_shape;       // x: 1 textured, 0 the soft round particle; y: 1 trail strip; z: 1 mesh; w: a vector shape: 1 diamond, 2 octagon, 3 chip, 4 cross, 5 round, 6 flat strip
    float4 vfx_camera;      // xyz: camera position, w: the sides of a round shape
    float4x4 inv_view_projection;   // clip -> world (soft particles)
    float4 vfx_soft;        // x/y: soft particles near/far (m); 0 0: off
    float4 vfx_forward;     // xyz: camera forward (soft particles: which side of the fragment the scene is), w: 1 orthographic
    float4 vfx_probe_xp;    // the baked light of open air round the particles' middle (BakedLight3D), from +x; w: 1 = there is any
    float4 vfx_probe_xn;    // ... from -x, and so on
    float4 vfx_probe_yp;
    float4 vfx_probe_yn;
    float4 vfx_probe_zp;
    float4 vfx_probe_zn;
    float4 vfx_probe_lamps; // how much of each lamp channel reaches it
};

struct VertexInput
{
    float3 position : LOC0;
    float3 normal : LOC1;
    float4 tangent : LOC2;
    float2 uv : LOC3;
    float4 color : LOC4;
    float emission : LOC14;
    float4 uv12 : LOC15;
};

struct Particle
{
    float3 position : LOC5;
    float3 axis_x : LOC6;
    float3 axis_y : LOC7;
    float3 axis_z : LOC8;
    float4 color : LOC9;
    float4 uv : LOC10;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
    float4 color : TEXCOORD1;
    float3 world : TEXCOORD2;
    float3 normal : TEXCOORD3;
    float2 local : TEXCOORD4;   // -1..1 across the quad (the soft round particle)
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 1.0));
    output.uv = input.uv;
    output.color = input.color;
    output.world = input.position;
    output.normal = input.normal;
    output.local = float2(0.0, input.uv.y * 2.0 - 1.0);
    return output;
}

VertexOutput vs_instanced(VertexInput input, Particle particle)
{
    VertexOutput output;
    float3 world = particle.position + particle.axis_x * input.position.x + particle.axis_y * input.position.y + particle.axis_z * input.position.z;
    output.position = mul(projection, float4(world, 1.0));
    output.uv = vfx_shape.w > 0.5 ? particle.uv.xy : particle.uv.xy + input.uv * particle.uv.zw;
    output.color = particle.color * input.color;
    output.world = world;
    output.normal = particle.axis_x * input.normal.x + particle.axis_y * input.normal.y + particle.axis_z * input.normal.z;
    output.local = input.position.xy * 2.0;
    return output;
}

// 0..1: how far this fragment stands in front of the surface drawn behind it (soft particles).
float soft_fade(float4 position, float3 world)
{
    uint w, h;
    scene_depth().GetDimensions(w, h);
    int2 pixel = int2(position.xy);
    if (w == 0 || h == 0 || pixel.x < 0 || pixel.y < 0 || pixel.x >= (int)w || pixel.y >= (int)h)
        return 1.0;
    float depth = scene_depth().Load(int3(pixel, 0));
    if (depth <= 0.0)
        return 1.0;     // reversed-Z: nothing drawn behind
    float2 ndc = float2((pixel.x + 0.5) / w * 2.0 - 1.0, 1.0 - (pixel.y + 0.5) / h * 2.0);
    float4 s = mul(inv_view_projection, float4(ndc, depth, 1.0));
    if (abs(s.w) < 1e-6)
        return 1.0;
    // The scene point and this fragment lie on the same view ray (this pixel's), so the gap is
    // the distance between them, whatever the projection: a perspective ray from the eye or an
    // orthographic one along forward (where distances from an eye point would shrink off
    // centre). Forward only says whether the scene is behind the fragment (+) or in front (-).
    float3 d = s.xyz / s.w - world;
    float gap = length(d) * sign(dot(d, vfx_forward.xyz));
    return saturate((gap - vfx_soft.x) / max(vfx_soft.y - vfx_soft.x, 1e-4));
}

// A vector shape: 0 at its middle, 1 on its edge, in the quad's -1..1. One shape in one
// colour; `seed` cuts each octagon and each chip a little differently, a round one has `sides` even sides.
float shape_gauge(float2 p, float shape, float seed, float sides)
{
    float2 a = abs(p);
    if (shape < 1.5) return a.x + a.y;
    if (shape < 2.5)
    {
        // Its eight sides, two opposite ones to a component, each up to a sixth nearer the middle.
        float4 d = float4(p.x, p.y, (p.x + p.y) * 0.70710678, (p.x - p.y) * 0.70710678);
        float4 near = 1.0 - 0.17 * frac(seed * float4(37.3, 71.9, 113.7, 157.1));
        float4 far = 1.0 - 0.17 * frac(seed * float4(53.1, 97.3, 131.3, 179.9));
        float4 side = max(d / near, -d / far);
        return max(max(side.x, side.y), max(side.z, side.w));
    }
    if (shape > 4.5)
    {
        // Even sides, one of them flat at the top, its corners on the circle.
        float r = length(p);
        if (r < 1e-6) return 0.0;
        float turn = 6.2831853 / sides;
        float a_side = atan2(p.x, p.y) / turn + 0.5;
        return r * cos((a_side - floor(a_side) - 0.5) * turn) / cos(0.5 * turn);
    }
    if (shape > 3.5) return min(max(a.x, a.y / 0.36), max(a.y, a.x / 0.36));
    float g = 0.0;
    for (int i = 0; i < 5; i++)
    {
        float r = frac(sin(seed * 91.7 + i * 47.3) * 437.585);
        float q = frac(r * 57.31);
        float angle = (i + 0.72 * (r - 0.5)) * 1.2566371;
        g = max(g, dot(p, float2(cos(angle), sin(angle))) / (0.5 + 0.4 * q));
    }
    return g;
}

// How much of this pixel the shape covers: its edge is one pixel wide at any size, so nothing in
// it is soft and nothing shimmers. hollow: the share of the shape, from its middle, that is gone.
float shape_coverage(float2 p, float shape, float seed, float sides, float hollow)
{
    float g = shape > 5.5 ? abs(p.y) : shape_gauge(p, shape, seed, sides);
    float pixel = max(fwidth(g), 1e-5);
    float a = saturate((1.0 - g) / pixel + 0.5);
    if (hollow > 0.0) a *= saturate((g - hollow) / pixel + 0.5);
    return a;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float4 tex;
    if (vfx_shape.w > 0.5)
        tex = float4(1.0, 1.0, 1.0, shape_coverage(input.local, vfx_shape.w, input.uv.x, vfx_camera.w, vfx_shape.w > 5.5 ? 0.0 : input.uv.y));
    else if (vfx_shape.x > 0.5)
        tex = particle_texture().Sample(particle_sampler(), input.uv);
    else
    {
        // Unity's Default-Particle: a soft round spot (across the strip for trails).
        float r = vfx_shape.y > 0.5 ? abs(input.local.y) : length(input.local);
        float a = saturate(1.0 - r);
        tex = float4(1.0, 1.0, 1.0, a * a * (3.0 - 2.0 * a));
    }
    float4 c = tex * input.color;
    float3 rgb = c.rgb;

    if (vfx_settings.x > 0.5)
    {
        float3 n = normalize(input.normal);
        // Toward the viewer: the eye, or back along the rays in an orthographic view.
        float3 to_camera = vfx_forward.w > 0.5 ? -vfx_forward.xyz : vfx_camera.xyz - input.world;
        if (dot(n, to_camera) < 0.0) n = -n;
        // A billboard is a volume (smoke, dust) more than a card: its light comes half from above.
        if (vfx_shape.z < 0.5) n = normalize(n + float3(0.0, 1.0, 0.0));
        float3 lit;
        float4 lamps = float4(1.0, 1.0, 1.0, 1.0);
        if (env_active() && vfx_probe_xp.w > 0.5)
        {
            // A level with baked light: what the probes say of this place, and the sun only where it comes.
            float3 shade = baked_cube(n, vfx_probe_xp, vfx_probe_xn, vfx_probe_yp, vfx_probe_yn, vfx_probe_zp, vfx_probe_zn);
            lit = env_surface_ao(rgb, n, env_sun_shadow(input.world, n), float2(1.0, 1.0), 0.0, shade);
            lamps = vfx_probe_lamps;
        }
        else if (env_active())
            lit = env_surface(rgb, n, 1.0);
        else
        {
            float3 l = normalize(float3(-0.35, -1.0, -0.55));
            lit = rgb * (float3(0.42, 0.46, 0.52) * lerp(0.55, 1.0, n.y * 0.5 + 0.5) + float3(0.75, 0.72, 0.66) * saturate(dot(n, -l)));
        }
        if (env_clusters.w > 0.5)
            lit += rgb * point_lights(input.world, n, lamps);
        rgb = lit;
    }

    float fade = 1.0;
    if (vfx_settings.w > vfx_settings.z)
        fade = saturate((length(vfx_camera.xyz - input.world) - vfx_settings.z) / (vfx_settings.w - vfx_settings.z));
    if (vfx_soft.y > 0.0)
        fade *= soft_fade(input.position, input.world);
    float alpha = c.a * fade;

    if (vfx_settings.y > 1.5)
    {
        // Premultiplied: the texture carries alpha in its color; color times alpha.
        float3 p = rgb * c.a;
        if (env_active())
        {
            float fog = env_sun_color.w > 0.5 ? env_fog_amount(input.world) : 0.0;
            p = lerp(p, env_fog_tint(normalize(input.world - env_camera.xyz)) * c.a, fog);
            p = env_grade_color(p);
        }
        return float4(p * fade, alpha);
    }
    if (vfx_settings.y > 0.5)
    {
        // Additive: fog fades the light out; exposure and tint, no tone curve on a sum.
        if (env_active())
        {
            if (env_sun_color.w > 0.5)
                alpha *= 1.0 - env_fog_amount(input.world);
            rgb *= env_grade.rgb;
        }
        return float4(rgb, alpha);
    }
    rgb = env_finish(rgb, input.world, 0.0);
    return float4(rgb, alpha);
}
