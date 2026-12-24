//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The sun in the air before the camera, the Metal twin of sun_shafts3d.hlsl (see there).

#include "../../engine/shader/noz.metali"

constant float VolumeColumns = 256.0;
constant float VolumeTiles = 4.0;
constant float VolumeSlices = 64.0;
constant int ShaftWidth = 320;
constant int ShaftHeight = 180;
constant float ShaftSlices = 16.0;
constant float ShaftCurve = 1.5;
constant int Steps = 4;
constant float Nowhere = 1e9;

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4x4 inverse_view_projection;   // byte 80
    float4x4 sun_matrix;                // world -> the focus tile's light clip
    float4 camera;                      // xyz; w: how far the shafts reach (m)
    float4 depths;                      // xy: as sun_volume3d's
};

struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]])
{
    VertexOutput output;
    output.position = float4(input.position.xy, 0.0, 1.0);
    return output;
}

static float volume_slice(texture2d<float> sun_volume, sampler volume_sampler, float2 column, float slice)
{
    float texel = floor(slice / 4.0);
    float2 tile = float2(fmod(texel, VolumeTiles), floor(texel / VolumeTiles));
    float4 v = sun_volume.sample(volume_sampler, (tile + column) / VolumeTiles, level(0.0));
    return v[int(slice - texel * 4.0)];
}

// 0 in shade .. 1 in the sun; outside the volume the air counts as lit.
static float sun_at(constant Globals& globals, texture2d<float> sun_volume, sampler volume_sampler, float3 p)
{
    float3 s = (globals.sun_matrix * float4(p, 1.0)).xyz;
    if (max(abs(s.x), abs(s.y)) >= 1.0)
        return 1.0;
    float2 column = clamp(float2(s.x * 0.5 + 0.5, 0.5 - s.y * 0.5), 0.5 / VolumeColumns, 1.0 - 0.5 / VolumeColumns);
    float slice = clamp((s.z - globals.depths.x) / (globals.depths.y - globals.depths.x) * VolumeSlices - 0.5, 0.0, VolumeSlices - 1.0);
    float a = floor(slice);
    return mix(volume_slice(sun_volume, volume_sampler, column, a),
               volume_slice(sun_volume, volume_sampler, column, min(a + 1.0, VolumeSlices - 1.0)), slice - a);
}

// How far the ray through a coarse pixel goes before it meets something (Nowhere: the sky).
static float ray_end(constant Globals& globals, depth2d<float> shaft_depth, int2 pixel, float2 ndc)
{
    float depth = shaft_depth.read(uint2(pixel));
    if (depth <= 0.0)
        return Nowhere;
    float4 p = globals.inverse_view_projection * float4(ndc, depth, 1.0);
    return length(p.xyz / p.w - globals.camera.xyz);
}

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        texture2d<float> sun_volume [[texture(1)]],
                        sampler sun_volume_sampler [[sampler(2)]],
                        depth2d<float> shaft_depth [[texture(3)]])
{
    int2 pixel = int2(input.position.xy);
    int2 size = int2(ShaftWidth, ShaftHeight);
    int2 tile = pixel / size;
    int2 ray = pixel - tile * size;
    float2 uv = (float2(ray) + 0.5) / float2(size);
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    // Reversed-Z: depth 0 is the far plane.
    float4 far_point = globals.inverse_view_projection * float4(ndc, 0.0, 1.0);
    float3 dir = normalize(far_point.xyz / far_point.w - globals.camera.xyz);
    float end = ray_end(globals, shaft_depth, ray, ndc);
    float first = float(tile.x) * 4.0;
    float4 crossed = float4(0.0);
    float4 lit = float4(0.0);
    for (int c = 0; c < 4; c++)
    {
        float from = globals.camera.w * pow((first + float(c)) / ShaftSlices, ShaftCurve);
        float far = globals.camera.w * pow((first + float(c) + 1.0) / ShaftSlices, ShaftCurve);
        float to = min(far, end);
        if (to <= from)
            continue;
        crossed[c] = (to - from) / (far - from);
        if (tile.y == 1)
            continue;
        float sum = 0.0;
        for (int i = 0; i < Steps; i++)
            sum += sun_at(globals, sun_volume, sun_volume_sampler, globals.camera.xyz + dir * mix(from, to, (float(i) + 0.5) / float(Steps)));
        lit[c] = sum / float(Steps) * crossed[c];
    }
    return tile.y == 1 ? crossed : lit;
}
