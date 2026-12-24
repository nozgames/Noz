//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The sun in the air before the camera (SunShafts3D.cs): for each of a coarse screen's rays, 16
//  stretches of it, four to a texel, from the still scene's volume (sun_volume3d). A ray goes only
//  as far as what it meets (shaft_depth, this frame's opaque draws at the rays' own size): a
//  stretch keeps how much of it the ray crossed (the lower row of 4 x 2 tiles) and its lit share
//  times that (the upper row). lighting3d's env_sun_shafts divides one by the other after the
//  linear filter, so a pixel only counts air its neighbouring rays really crossed: beside a near
//  wall's edge a far pixel never takes the wall's inside for shade (the halo round silhouettes).
//  The same SHAFT_* numbers are there.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(sun_volume, 1)
NOZ_SAMPLER(sun_volume_sampler, 2)
NOZ_TEXTURE_DEPTH(shaft_depth, 3)

#define VOLUME_COLUMNS 256.0
#define VOLUME_TILES 4.0
#define VOLUME_SLICES 64.0
#define SHAFT_WIDTH 320
#define SHAFT_HEIGHT 180
#define SHAFT_SLICES 16.0
#define SHAFT_CURVE 1.5
#define STEPS 4
#define NOWHERE 1e9

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 inverse_view_projection;   // byte 80
    float4x4 sun_matrix;                // world -> the focus tile's light clip
    float4 camera;                      // xyz; w: how far the shafts reach (m)
    float4 depths;                      // xy: as sun_volume3d's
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

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    return output;
}

float volume_slice(float2 column, float slice)
{
    float texel = floor(slice / 4.0);
    float2 tile = float2(fmod(texel, VOLUME_TILES), floor(texel / VOLUME_TILES));
    float4 v = sun_volume().SampleLevel(sun_volume_sampler(), (tile + column) / VOLUME_TILES, 0.0);
    return v[(int)(slice - texel * 4.0)];
}

// 0 in shade .. 1 in the sun; outside the volume the air counts as lit.
float sun_at(float3 p)
{
    float3 s = mul(sun_matrix, float4(p, 1.0)).xyz;
    if (max(abs(s.x), abs(s.y)) >= 1.0)
        return 1.0;
    float2 column = clamp(float2(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5), 0.5 / VOLUME_COLUMNS, 1.0 - 0.5 / VOLUME_COLUMNS);
    float slice = clamp((s.z - depths.x) / (depths.y - depths.x) * VOLUME_SLICES - 0.5, 0.0, VOLUME_SLICES - 1.0);
    float a = floor(slice);
    return lerp(volume_slice(column, a), volume_slice(column, min(a + 1.0, VOLUME_SLICES - 1.0)), slice - a);
}

// How far the ray through a coarse pixel goes before it meets something (NOWHERE: the sky).
float ray_end(int2 pixel, float2 ndc)
{
    float depth = shaft_depth().Load(int3(pixel, 0));
    if (depth <= 0.0)
        return NOWHERE;
    float4 p = mul(inverse_view_projection, float4(ndc, depth, 1.0));
    return length(p.xyz / p.w - camera.xyz);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    int2 pixel = int2(input.position.xy);
    int2 size = int2(SHAFT_WIDTH, SHAFT_HEIGHT);
    int2 tile = pixel / size;
    int2 ray = pixel - tile * size;
    float2 uv = (float2(ray) + 0.5) / float2(size);
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    // Reversed-Z: depth 0 is the far plane.
    float4 far_point = mul(inverse_view_projection, float4(ndc, 0.0, 1.0));
    float3 dir = normalize(far_point.xyz / far_point.w - camera.xyz);
    float end = ray_end(ray, ndc);
    float first = tile.x * 4.0;
    float4 crossed = float4(0.0, 0.0, 0.0, 0.0);
    float4 lit = float4(0.0, 0.0, 0.0, 0.0);
    [unroll]
    for (int c = 0; c < 4; c++)
    {
        float near = camera.w * pow((first + c) / SHAFT_SLICES, SHAFT_CURVE);
        float far = camera.w * pow((first + c + 1.0) / SHAFT_SLICES, SHAFT_CURVE);
        float to = min(far, end);
        if (to <= near)
            continue;
        crossed[c] = (to - near) / (far - near);
        if (tile.y == 1)
            continue;
        float sum = 0.0;
        [loop]
        for (int i = 0; i < STEPS; i++)
            sum += sun_at(camera.xyz + dir * lerp(near, to, (i + 0.5) / STEPS));
        lit[c] = sum / STEPS * crossed[c];
    }
    return tile.y == 1 ? crossed : lit;
}
