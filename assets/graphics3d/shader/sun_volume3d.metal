//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much of the sun reaches each part of the air of a still scene, the Metal twin of
//  sun_volume3d.hlsl.

#include "../../engine/shader/noz.metali"

constant int VolumeColumns = 256;
constant int VolumeTiles = 4;
constant int VolumeSlices = 64;
constant int Taps = 6;

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 source;      // byte 80: xy: 1 / the shadow atlas's size, z: the focus tile's texels a side
    float4 depths;      // xy: the light's clip depth where the first slice starts and the last ends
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

fragment float4 fs_main(VertexOutput input [[stage_in]],
                        constant Globals& globals [[buffer(0)]],
                        depth2d<float> shadow_base [[texture(1)]],
                        sampler shadow_sampler [[sampler(2)]])
{
    int2 pixel = int2(input.position.xy);
    int2 tile = pixel / VolumeColumns;
    float2 column = float2(pixel - tile * VolumeColumns) + 0.5;
    float first = float(tile.y * VolumeTiles + tile.x) * 4.0;
    float slice = (globals.depths.y - globals.depths.x) / float(VolumeSlices);
    float4 at = globals.depths.x + (first + float4(0.5, 1.5, 2.5, 3.5)) * slice;

    float block = globals.source.z / float(VolumeColumns);      // map texels a column is wide
    float stride = block * 1.5 / float(Taps);
    float4 lit = float4(0.0);
    for (int y = 0; y < Taps; y++)
    {
        for (int x = 0; x < Taps; x++)
        {
            float2 texel = column * block + (float2(x, y) - float(Taps - 1) * 0.5) * stride;
            texel = clamp(texel, 1.0, globals.source.z - 1.0);
            // The focus is the atlas's first tile. The map is reversed: 1 at the sun.
            float4 depth = 1.0 - shadow_base.gather(shadow_sampler, texel * globals.source.xy);
            lit += saturate((depth.x - at) / slice + 0.5);
            lit += saturate((depth.y - at) / slice + 0.5);
            lit += saturate((depth.z - at) / slice + 0.5);
            lit += saturate((depth.w - at) / slice + 0.5);
        }
    }
    return lit / float(Taps * Taps * 4);
}
