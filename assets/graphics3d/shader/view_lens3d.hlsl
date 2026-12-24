//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A lens that shows another view of the world (SceneView3D: a scope's magnified picture): the
//  faces drawn (a scope's glass, MeshVertex3D at the draw's model) show view_texture mapped by
//  where each pixel is on the target, not by the mesh: the picture's centre at map.xy (pixels),
//  map.z picture widths a pixel (1 / its diameter in pixels), so the glass shows the same
//  picture whichever way it is turned; the picture fills glass.w of the target from its top-left
//  corner (SceneView3D.Begin's viewSize), and map.w blurs it (a disc of that radius, picture
//  widths: a scope seen from off its axis; 13 smooth taps, each a cubic B-spline of 4 bilinear
//  ones, so a small picture blurs without blocks or ghosts). Off the eye the glass reads as glass
//  (haze: x takes the picture's colour out, z lifts it toward a pale grey, y lays a sheen over it:
//  a soft diagonal streak and a brighter rim). Unlit, no environment: the picture is already lit
//  and graded. look.x fades it in from the bare glass (glass.rgb); toward the rim (from look.y of
//  the lens's radius, look.w texture widths) it darkens by look.z, the dark ring inside a real eyepiece. A crosshair over it
//  (reticle: x the lines' half width, y the posts' half width, z where the posts start, all in
//  texture widths from the centre; w its opacity, 0 none) in ink.rgb, antialiased by the
//  pixel's footprint.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_TEXTURE2D(view_texture, 1)
NOZ_SAMPLER(view_sampler, 2)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 map;         // xy: the picture's centre on the target (pixels); z: picture widths a pixel; w: blur radius (picture widths)
    float4 look;        // x: the picture's share (0 the bare glass); y: where the rim's shade starts (share of the radius); z: its strength; w: the lens's radius (texture widths)
    float4 reticle;     // x: line half width, y: post half width, z: where the posts start (texture widths from the centre); w: opacity
    float4 ink;         // rgb: the reticle's colour
    float4 glass;       // rgb: the glass without a picture; w: the share of the target the picture fills
    float4 haze;        // x: grey (0..1); y: the sheen's strength; z: the haze (0..1); w: the target's texel (1 / its side, pixels)
};

// MeshVertex3D's whole layout (the pipeline matches it); only the position is read.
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
    output.position = mul(projection, float4(input.position, 1.0));
    return output;
}

// 1 on a band |x| < half, antialiased over the pixel's footprint w.
float band(float x, float half_width, float w)
{
    return 1.0 - smoothstep(half_width - w, half_width + w, abs(x));
}

// The picture at d (picture widths from its centre), inside the part of the target it fills.
float3 picture_at(float2 d)
{
    float2 uv = clamp(0.5 + d, 0.002, 0.998) * glass.w;
    return view_texture().Sample(view_sampler(), uv).rgb;
}

// The same, smooth: a cubic B-spline over the texels round it (4 bilinear taps), no blocks
// where a small picture is drawn large.
float3 picture_smooth(float2 d)
{
    float size = 1.0 / max(haze.w, 1e-6);
    float2 p = clamp(0.5 + d, 0.002, 0.998) * glass.w * size - 0.5;
    float2 i = floor(p);
    float2 f = p - i;
    float2 f2 = f * f, f3 = f2 * f;
    float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
    float2 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    float2 w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0;
    float2 w3 = f3 / 6.0;
    float2 g0 = w0 + w1, g1 = w2 + w3;
    float2 h0 = (i - 0.5 + w1 / g0) * haze.w;
    float2 h1 = (i + 1.5 + w3 / g1) * haze.w;
    float3 a = view_texture().Sample(view_sampler(), float2(h0.x, h0.y)).rgb;
    float3 b = view_texture().Sample(view_sampler(), float2(h1.x, h0.y)).rgb;
    float3 c = view_texture().Sample(view_sampler(), float2(h0.x, h1.y)).rgb;
    float3 e = view_texture().Sample(view_sampler(), float2(h1.x, h1.y)).rgb;
    return g0.y * (g0.x * a + g1.x * b) + g1.y * (g0.x * c + g1.x * e);
}

float4 fs_main(VertexOutput input) : SV_Target
{
    float2 d = (input.position.xy - map.xy) * map.z;   // from the centre, picture widths
    float r = length(d) / max(look.w, 1e-4);            // 0 the centre .. 1 the lens's radius
    float3 picture;
    if (map.w > 0.0)
    {
        // A disc of 12 smooth taps on a golden-angle spiral and the centre.
        picture = picture_smooth(d);
        [unroll] for (int i = 0; i < 12; i++)
        {
            float t = (float(i) + 0.5) / 12.0;
            float angle = float(i) * 2.39996323;
            picture += picture_smooth(d + float2(cos(angle), sin(angle)) * (sqrt(t) * map.w));
        }
        picture /= 13.0;
    }
    else
        picture = picture_at(d);
    // Off the eye: glass, not a picture. Its colour taken out, lifted toward a pale grey.
    float luma = dot(picture, float3(0.299, 0.587, 0.114));
    picture = lerp(picture, luma.xxx, saturate(haze.x));
    picture = lerp(picture, float3(0.56, 0.6, 0.64), saturate(haze.z));
    float shade = 1.0 - look.z * smoothstep(look.y, 1.0, r);
    float3 rgb = lerp(glass.rgb, picture, saturate(look.x)) * shade;
    // The sheen: a soft streak across the glass from its upper left and a brighter rim.
    float2 q = d / max(look.w, 1e-4);
    float across = dot(q, float2(-0.7071, -0.7071));
    float streak = exp(-((across - 0.3) / 0.18) * ((across - 0.3) / 0.18)) + 0.6 * exp(-((across - 0.62) / 0.06) * ((across - 0.62) / 0.06));
    float rim = smoothstep(0.55, 0.97, r) * (1.0 - smoothstep(0.97, 1.0, r));
    rgb += haze.y * (0.55 * streak + 0.45 * rim) * float3(0.86, 0.92, 1.0);

    float w = max(map.z, 1e-6) * 0.75;
    float lines = max(band(d.x, reticle.x, w), band(d.y, reticle.x, w));
    float posts = max(band(d.y, reticle.y, w) * step(reticle.z, abs(d.x)), band(d.x, reticle.y, w) * step(reticle.z, abs(d.y)));
    float a = saturate(max(lines, posts)) * reticle.w * saturate(look.x);
    rgb = lerp(rgb, ink.rgb, a);
    return float4(rgb, 1.0);
}
