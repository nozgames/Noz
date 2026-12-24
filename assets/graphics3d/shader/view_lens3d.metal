//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A lens that shows another view of the world (Metal twin of view_lens3d.hlsl): the picture
//  mapped by where the pixel is on the target, blurred by smooth taps off the eye, the glass's
//  grey, haze and sheen, the rim's shade, the crosshair.

#include "../../engine/shader/noz.metali"

struct Globals
{
    float4x4 projection;
    float time;
    packed_float3 globals_pad;
    float4 map;         // xy: the picture's centre on the target (pixels); z: picture widths a pixel; w: blur radius (picture widths)
    float4 look;        // x: the picture's share (0 the bare glass); y: where the rim's shade starts; z: its strength; w: the lens's radius (texture widths)
    float4 reticle;     // x: line half width, y: post half width, z: where the posts start (texture widths); w: opacity
    float4 ink;         // rgb: the reticle's colour
    float4 glass;       // rgb: the glass without a picture; w: the share of the target the picture fills
    float4 haze;        // x: grey (0..1); y: the sheen's strength; z: the haze (0..1); w: the target's texel (1 / its side, pixels)
};

struct VertexInput
{
    float3 position [[attribute(0)]];
};

struct VertexOutput
{
    float4 position [[position]];
};

vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]])
{
    VertexOutput output;
    output.position = globals.projection * float4(input.position, 1.0);
    return output;
}

// 1 on a band |x| < half, antialiased over the pixel's footprint w.
static float band(float x, float half_width, float w)
{
    return 1.0 - smoothstep(half_width - w, half_width + w, abs(x));
}

// The picture at d (picture widths from its centre), inside the part of the target it fills.
static float3 picture_at(float2 d, float share, texture2d<float> view_texture, sampler view_sampler)
{
    float2 uv = clamp(0.5 + d, 0.002, 0.998) * share;
    return view_texture.sample(view_sampler, uv).rgb;
}

// The same, smooth: a cubic B-spline over the texels round it (4 bilinear taps).
static float3 picture_smooth(float2 d, float share, float texel, texture2d<float> view_texture, sampler view_sampler)
{
    float size = 1.0 / max(texel, 1e-6);
    float2 p = clamp(0.5 + d, 0.002, 0.998) * share * size - 0.5;
    float2 i = floor(p);
    float2 f = p - i;
    float2 f2 = f * f, f3 = f2 * f;
    float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
    float2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    float2 w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0;
    float2 w3 = f3 / 6.0;
    float2 g0 = w0 + w1, g1 = w2 + w3;
    float2 h0 = (i - 0.5 + w1 / g0) * texel;
    float2 h1 = (i + 1.5 + w3 / g1) * texel;
    float3 a = view_texture.sample(view_sampler, float2(h0.x, h0.y)).rgb;
    float3 b = view_texture.sample(view_sampler, float2(h1.x, h0.y)).rgb;
    float3 c = view_texture.sample(view_sampler, float2(h0.x, h1.y)).rgb;
    float3 e = view_texture.sample(view_sampler, float2(h1.x, h1.y)).rgb;
    return g0.y * (g0.x * a + g1.x * b) + g1.y * (g0.x * c + g1.x * e);
}

fragment float4 fs_main(VertexOutput input [[stage_in]], constant Globals& globals [[buffer(0)]],
                        texture2d<float> view_texture [[texture(1)]], sampler view_sampler [[sampler(2)]])
{
    float2 d = (input.position.xy - globals.map.xy) * globals.map.z;
    float r = length(d) / max(globals.look.w, 1e-4);
    float share = globals.glass.w;
    float4 haze = globals.haze;
    float3 picture;
    if (globals.map.w > 0.0)
    {
        // A disc of 12 smooth taps on a golden-angle spiral and the centre.
        picture = picture_smooth(d, share, haze.w, view_texture, view_sampler);
        for (int i = 0; i < 12; i++)
        {
            float t = (float(i) + 0.5) / 12.0;
            float angle = float(i) * 2.39996323;
            picture += picture_smooth(d + float2(cos(angle), sin(angle)) * (sqrt(t) * globals.map.w), share, haze.w, view_texture, view_sampler);
        }
        picture /= 13.0;
    }
    else
        picture = picture_at(d, share, view_texture, view_sampler);
    // Off the eye: glass, not a picture. Its colour taken out, lifted toward a pale grey.
    float luma = dot(picture, float3(0.299, 0.587, 0.114));
    picture = mix(picture, float3(luma), saturate(haze.x));
    picture = mix(picture, float3(0.56, 0.6, 0.64), saturate(haze.z));
    float shade = 1.0 - globals.look.z * smoothstep(globals.look.y, 1.0, r);
    float3 rgb = mix(globals.glass.rgb, picture, saturate(globals.look.x)) * shade;
    // The sheen: a soft streak across the glass from its upper left and a brighter rim.
    float2 q = d / max(globals.look.w, 1e-4);
    float across = dot(q, float2(-0.7071, -0.7071));
    float streak = exp(-((across - 0.3) / 0.18) * ((across - 0.3) / 0.18)) + 0.6 * exp(-((across - 0.62) / 0.06) * ((across - 0.62) / 0.06));
    float rim = smoothstep(0.55, 0.97, r) * (1.0 - smoothstep(0.97, 1.0, r));
    rgb += haze.y * (0.55 * streak + 0.45 * rim) * float3(0.86, 0.92, 1.0);

    float w = max(globals.map.z, 1e-6) * 0.75;
    float4 reticle = globals.reticle;
    float lines = max(band(d.x, reticle.x, w), band(d.y, reticle.x, w));
    float posts = max(band(d.y, reticle.y, w) * step(reticle.z, abs(d.x)), band(d.x, reticle.y, w) * step(reticle.z, abs(d.y)));
    float a = saturate(max(lines, posts)) * reticle.w * saturate(globals.look.x);
    rgb = mix(rgb, globals.ink.rgb, a);
    return float4(rgb, 1.0);
}
