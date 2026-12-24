//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A refracting window in a world-space disc. flow.xy shifts the view,
//  z is the simulation time in seconds and w is the reveal: the alpha the picture
//  fades in with over what is behind it (drawn alpha blended until it is 1).

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(view_texture, 1)
NOZ_SAMPLER(view_sampler, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 flow;
};

struct VertexInput
{
    float2 position : LOC0;
    float2 uv : LOC1;
    float2 normal : LOC2;
    float4 color : LOC3;
    int bone : LOC4;
    int atlas : LOC5;
    int frame_count : LOC6;
    float frame_width : LOC7;
    float frame_rate : LOC8;
    float frame_time : LOC9;
    float4 overlay_color : LOC10;
};

struct VertexOutput
{
    float4 position : SV_Position;
    float2 uv : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.uv = input.uv * 2.0 - 1.0;
    output.position = mul(projection, float4(output.uv.x, -output.uv.y, 0.0, 1.0));
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float2 d = input.uv;
    float rr = dot(d, d);
    clip(1.0 - rr);

    // Broad travelling folds carry the whole view. A smaller crossing wave
    // breaks up straight silhouettes without losing the destination's landmarks.
    float t = flow.z;
    float openAmount = flow.w;
    float rim = smoothstep(0.33, 1.02, rr);
    float swell = sin(11.0 * rr - 2.7 * t + 2.6 * d.x);
    float2 fold = sin(float2(d.y * 6.2 - t * 1.9 + d.x * 1.2,
                             d.x * 5.5 + t * 1.7 + d.y * 2.0) + swell * 0.43);
    float2 wave = sin(float2(d.y * 17.0 + d.x * 2.5 + t * 2.9,
                             d.x * 13.0 - d.y * 7.0 - t * 2.3) + swell * 0.8);
    float2 uv = 0.5 + d * (0.403 + rim * 0.012 * swell);
    float tide = 0.85 + 0.15 * sin(3.0 * d.y + 1.1 * t);
    uv += float2(0.020, 0.014) * fold * tide + (0.0065 + rim * 0.014) * wave;
    uv += flow.xy * (1.0 - 0.53 * rr);
    float3 scene = view_texture().Sample(view_sampler(), uv).rgb;
    float3 blue = float3(0.025, 0.105, 0.32);
    float3 sky = float3(0.15, 0.84, 1.0);
    // Let the destination read as a cool echo in the glass. Keep the
    // broad light and dark shapes, with a trace of the original hue.
    float luminance = dot(scene, float3(0.2126, 0.7152, 0.0722));
    float3 echo = lerp(float3(0.02, 0.085, 0.185), float3(0.42, 0.84, 0.94), luminance);
    float3 image = lerp(echo, scene, 0.19);
    float edge = smoothstep(0.44, 0.99, rr + 0.064 * swell);
    float3 color = lerp(image, blue, edge * 0.94);
    float glint = smoothstep(0.83, 0.99, swell + wave.y * 0.15);
    color += sky * (0.026 + 0.11 * rim + (0.066 + 0.19 * rim) * glint);
    return float4(color, saturate(openAmount));
}
