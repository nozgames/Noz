//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shared by the hidden outline's shaders (HiddenOutline3D.cs). A mask pixel is the thing's id
//  in the top 8 bits and a distance from the camera in the low 24, in steps of 1 / 4096 m: how
//  near the scene must be at that pixel to hide the thing. That is the thing's own distance
//  less a margin, so what merely touches it (a hand in a wall) doesn't hide it. Feet sunk into
//  the ground it stands on have the floor in front of them, by metres at a distance: a point
//  under that ground is hidden only by what is nearer than where the view meets the ground. The
//  Metal twin is hidden3d.metali.

#ifndef HIDDEN3D_HLSLI
#define HIDDEN3D_HLSLI

static const float HiddenSteps = 4096.0;
static const uint HiddenDistanceMask = 0xFFFFFFu;

struct HiddenVarying
{
    float4 position : SV_Position;
    float3 world : TEXCOORD0;
    float distance : TEXCOORD1;     // from the camera along the view (a perspective clip w)
};

HiddenVarying hidden_vertex(float3 position, float4x4 clip_from_object, float4x4 world_from_object)
{
    HiddenVarying output;
    output.position = mul(clip_from_object, float4(position, 1.0));
    output.world = mul(world_from_object, float4(position, 1.0)).xyz;
    output.distance = output.position.w;
    return output;
}

uint hidden_texel(HiddenVarying input, float4 eye, float4 margin, float id)
{
    float allowed = margin.x + margin.y * input.distance;
    float over = eye.y - (eye.w + margin.z);        // the eye over the top of the ground's slack
    float under = eye.w + margin.z - input.world.y; // and this point under it
    if (over > 0.0 && under > 0.0)
        allowed = max(allowed, input.distance * under / (over + under));
    float steps = clamp((input.distance - allowed) * HiddenSteps, 1.0, (float)HiddenDistanceMask);
    return ((uint)id << 24) | (uint)steps;
}

#endif
