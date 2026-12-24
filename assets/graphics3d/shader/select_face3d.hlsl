//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection pass's faces (SelectBuffer3D, Select3D.cs; FaceMesh3D.DrawSelect), drawn first:
//  the triangles at their own depth, writing it (what the pass's edges and vertices then test,
//  as the overlays test the shaded mesh), and their ids (the id base plus the corner's id, a
//  face's index) when the pass picks faces, else 0 (they only hide what is behind them).
//  Draw parameters are SelectView3D.

#include "../../engine/shader/noz.hlsli"

NOZ_UNIFORM(globals, 0)

cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4 viewport;
    float4 view_eye;
    float4 view_forward;
    float4 view_depth;
    float4 select;              // x: the id base (its bits); y: 1 writes ids, 0 writes 0
};

struct VertexInput
{
    float3 position : LOC0;
    int id : LOC1;
    float4 color : LOC2;
};

struct VertexOutput
{
    float4 position : SV_Position;
    nointerpolation uint id : TEXCOORD0;
};

VertexOutput vs_main(VertexInput input)
{
    VertexOutput output;
    output.position = mul(projection, float4(input.position, 1.0));
    output.id = select.y > 0.5 ? asuint(select.x) + asuint(input.id) : 0u;
    return output;
}

uint fs_main(VertexOutput input) : SV_Target
{
    return input.id;
}
