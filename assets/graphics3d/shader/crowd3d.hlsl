//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A crowd (Crowd3D.cs): one simple figure drawn once a seat. What makes it somebody comes from the seat's own
//  number: clothes, size, standing or sitting, arms up or down, a phone's light, and when it moves. The light is painted: bright
//  toward the field and up, dark below and behind. Far away, where a figure is a few pixels, everybody's clothes go over
//  into their middle, so nothing sparkles. Metal twin: crowd3d.metal.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)
NOZ_UNIFORM(environment, 6)
NOZ_TEXTURE2D(light_data, 7)     // (lighting3d.hlsli's lamps; the crowd's light is painted)

#include "../../engine/shader/lighting3d.hlsli"

#define CROWD_CLOTHES 8
#define CROWD_SKINS 4

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 eye;             // xyz; w: metres a pixel covers one metre away
    float4 light;           // rgb: the light of the bright field on them; w: their clock (s)
    float4 dark;            // rgb: what is left where it doesn't reach; w: how dark a figure gets below and behind
    float4 mood_a;          // of those at -x: x: the share with their arms up, y: how high they jump (m), z: how far they lean in (0..1), w: the share with a phone's light
    float4 mood_b;          // of those at +x
    float4 side;            // x: how far from the middle all are of one side (m), y: how much their clothes differ, z: that far away; w: where a wave of raised arms is on its way round, 0..1 and out, 0: none; 2 and 4 more: both ways from the end at -x, at +x
    float4 phone;           // rgb of a phone's light; w: its size (m)
    float4 fans_a;          // rgb: what some at -x wear; w: how many of them right at that end (none in the middle)
    float4 fans_b;          // of those at +x
    float4 clothes[CROWD_CLOTHES];      // rgb; w of the first: how far a whole figure is one colour, face and hair too; of the second: up to how high (m) nobody wears a team's colour or holds up a phone; of the third: how much clothes differ there
    float4 skins[CROWD_SKINS];      // rgb; w: the hair that goes with it, 0 dark .. 1 light
};

struct VertexInput
{
    float4 at : LOC0;       // metres from the feet, x to its left (an arm's: side, share along it); w: 0 cloth, 1 skin, 2 hair, 3 arm, 4 phone, 5 scarf
    float4 more : LOC1;     // x: the light painted on it, yz: an arm's ring
};

struct Seat
{
    float4 place : LOC5;    // where the feet are; w: the seat's own number 0..1
    float4 facing : LOC6;   // xy: the way it looks (x and z), z: the light on it
};

struct VertexOutput
{
    float4 position : SV_Position;
    float3 world_position : TEXCOORD0;
    float3 color : TEXCOORD1;
    float3 low : TEXCOORD2;     // xy: the way it looks, z: 1 where the sky's last light falls on it, the upper tier
};

float number(float seed, float k)
{
    return frac(sin(seed * 91.345 + k * 47.853) * 43758.5453);
}

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = float4(0.0, 0.0, -2.0, 1.0);      // out of the picture
    output.world_position = 0.0;
    output.color = 0.0;
    output.low = 0.0;
    return output;
}

VertexOutput vs_instanced(VertexInput input, Seat seat)
{
    VertexOutput output;
    output.low = 0.0;
    float seed = seat.place.w;
    float t = light.w;
    float4 mood = number(seed, 1.0) < saturate(0.5 + 0.5 * seat.place.x / side.x) ? mood_b : mood_a;

    float arms = smoothstep(0.0, 0.08, mood.x - number(seed, 2.0));
    // The wave: up and down again as it passes.
    float round_ = atan2(seat.place.z, seat.place.x) / 6.2831853 + 0.5;
    float from_goal = 1.0 - abs(round_ * 2.0 - 1.0);       // 0 at the end at -x, 1 at the other
    float wave_at = side.w < 1.5 ? round_ : side.w < 3.5 ? from_goal : 1.0 - from_goal;
    float wave_head = side.w < 1.5 ? side.w : side.w < 3.5 ? side.w - 2.0 : side.w - 4.0;
    float passes = side.w > 0.0 ? 1.0 - smoothstep(0.01, side.w < 1.5 ? 0.05 : 0.1, abs(wave_at - wave_head) + 0.012 * number(seed, 16.0)) : 0.0;
    arms = max(arms, passes);
    float has_phone = number(seed, 3.0) < mood.w && seat.place.y >= clothes[1].w ? 1.0 : 0.0;
    float stands = max(arms, smoothstep(0.0, 0.1, 0.35 + 0.6 * mood.z - number(seed, 4.0)));     // who leans in gets up
    float size = 0.92 + 0.16 * number(seed, 5.0);
    float jump = 0.3 * passes + mood.y * arms * abs(sin(t * 5.5 + number(seed, 6.0) * 6.2831853));

    float part = input.at.w;
    float3 p = input.at.xyz;
    float3 cloth = clothes[uint(number(seed, 7.0) * 7.999)].rgb;
    float4 skin = skins[uint(number(seed, 8.0) * 3.999)];
    float3 hair = lerp(float3(0.10, 0.09, 0.11), float3(0.46, 0.40, 0.38), skin.w * number(seed, 9.0));
    float4 team = seat.place.x > 0.0 ? fans_b : fans_a;
    bool fan = number(seed, 14.0) < team.w * smoothstep(16.0, 40.0, abs(seat.place.x)) * step(clothes[1].w, seat.place.y);
    if (fan)
        cloth = team.rgb * (0.85 + 0.3 * number(seed, 7.0));
    // Cut from one colour: face and hair a little lighter than the clothes.
    skin.rgb = lerp(skin.rgb, cloth * 1.18, clothes[0].w);
    hair = lerp(hair, cloth * 1.05, clothes[0].w);
    float3 color = part < 0.5 ? cloth : part < 1.5 ? skin.rgb : hair;
    float shade = input.more.x;

    if (part > 2.5)
    {
        // The hand: in the lap, up in the air, or up with a phone.
        float s = part > 3.5 && part < 4.5 ? 1.0 : input.at.x;
        bool scarf = fan && number(seed, 15.0) < 0.45;
        bool one = !scarf && number(seed, 10.0) < 0.35 && s < 0.0;      // only one arm up
        float up = one ? 0.0 : max(arms, s > 0.0 ? has_phone : 0.0);
        float wave = sin(t * 3.1 + seed * 40.0) * 0.07 * arms;
        float3 hand = lerp(float3(s * 0.15, 0.80, 0.27), float3(s * (0.30 + 0.12 * number(seed, 11.0)) + wave, 1.84 + 0.14 * number(seed, 12.0), 0.12), up);
        if (part > 4.5)
        {
            // Pulled tight between both hands; nobody else has one.
            p = scarf && arms > 0.3 ? hand + float3(s * 0.10, 0.02 - 0.17 * input.at.y, 0.03) : float3(0.0, 0.9, 0.0);
            color = team.rgb * 1.25;
        }
        else if (part > 3.5)
        {
            float far = length(eye.xyz - seat.place.xyz);
            float r = has_phone * max(phone.w, eye.w * far * 0.9);
            p = hand + float3(input.at.x * r, input.at.y * r + 0.08, 0.06);
            color = phone.rgb;
        }
        else
        {
            p = lerp(float3(s * 0.25, 1.17, 0.02), hand, input.at.y) + float3(input.more.y, 0.0, input.more.z);
            color = lerp(cloth, skin.rgb, input.at.y);
        }
    }

    p *= size;
    p.y += jump - 0.34 * (1.0 - stands);
    p.x += sin(t * 0.8 + seed * 50.0) * 0.03 * p.y;
    p.z += (mood.z * 0.3 + 0.05 * sin(t * 0.5 + seed * 70.0)) * max(p.y, 0.0);
    float2 f = seat.facing.xy;
    float turn = (number(seed, 13.0) - 0.5) * 0.7;
    f = float2(f.x * cos(turn) - f.y * sin(turn), f.x * sin(turn) + f.y * cos(turn));
    float3 at = seat.place.xyz + float3(f.y * p.x + f.x * p.z, p.y, f.y * p.z - f.x * p.x);

    float pixels = 0.5 / (eye.w * max(length(eye.xyz - at), 1.0));      // a figure's width in pixels
    if (part < 3.5 || part > 4.5)
    {
        float3 middle = clothes[0].rgb * 0.5 + clothes[4].rgb * 0.5;
        // Who is close is himself: face, hair and clothes. A far fan keeps his colour: an end is somebody's from across the field.
        if (!fan || (part > 0.5 && part < 2.5))
            color = lerp(middle, color, max(lerp(side.z, side.y, smoothstep(0.5, 5.0, pixels)), 0.75 * smoothstep(9.0, 34.0, pixels)));
        if (seat.place.y < clothes[1].w)
            color = lerp(middle, color, clothes[2].w);
        color *= lerp(dark.rgb, light.rgb, seat.facing.z) * lerp(dark.w, 1.0, shade) * (1.0 + 0.55 * passes + 1.1 * mood.y * arms);     // who is up catches the light
        output.low = float3(seat.facing.xy, step(clothes[1].w, seat.place.y));
    }
    output.world_position = at;
    output.color = color;
    output.position = mul(projection, float4(at, 1.0));
    return output;
}

float4 fs_main(VertexOutput input) : SV_Target
{
    return float4(env_finish(input.color * (1.0 + env_low_light(input.low.xy) * input.low.z), input.world_position, 0.0), 1.0);
}
