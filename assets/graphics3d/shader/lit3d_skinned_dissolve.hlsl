//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  lit3d_skinned with the dissolve (Shapes3D.Dissolve, dissolve3d.hlsli): Shapes3D draws SkinnedMesh assets
//  with it only while a dissolve is set. It is its own shader because a pixel shader that can
//  clip() runs without early depth testing (and, on Apple GPUs, without hidden surface
//  removal) for every pixel it draws: in lit3d_skinned itself that cost every opaque pixel of the
//  world. Same bindings, cbuffer and vertex input as lit3d_skinned.hlsl.

#define LIT3D_DISSOLVE
#include "lit3d_skinned.hlsl"
