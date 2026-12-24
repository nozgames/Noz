//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shared HLSL for NoZ shaders (Direct3D 12, Shader Model 6.6).
//
//  Resources are bound without descriptor tables. A shader declares each binding with one
//  of the macros below and a binding number (0..15); the editor reads these declarations to
//  write the shader asset's binding list, and the driver passes the heap index of what is
//  bound to each number in 16 root constants (register b1). Textures take the engine's
//  texture slots in binding order.
//
//    NOZ_UNIFORM(name, b)            a constant buffer: `globals` is register b0, the first
//                                    other one b2, the second b3 (declare the cbuffer too)
//    NOZ_TEXTURE2D(name, b)          Texture2D<float4>, read as name()
//    NOZ_TEXTURE2D_ARRAY(name, b)    Texture2DArray<float4>, read as name()
//    NOZ_TEXTURE_DEPTH(name, b)      Texture2D<float>, read as name()
//    NOZ_TEXTURE2D_UINT(name, b)     Texture2D<uint>, read as name() with Load (an integer
//                                    target: a selection pass's ids, Select3D.cs)
//    NOZ_SAMPLER(name, b)            SamplerState, read as name(): samples the texture
//                                    declared just before it, with that slot's filter
//    NOZ_SAMPLER_COMPARISON(name, b) SamplerComparisonState, read as name(): bilinear
//                                    less-equal comparison, 1 outside the texture (shadows)
//
//  Vertex inputs are named by location: `float2 position : LOC0;`.

#ifndef NOZ_HLSLI
#define NOZ_HLSLI

cbuffer NozBindings : register(b1)
{
    uint4 noz_bindings[4];
};

#define NOZ_BINDING(b) noz_bindings[(b) >> 2][(b) & 3]

#define NOZ_UNIFORM(name, b)

#define NOZ_TEXTURE2D(name, b) \
    Texture2D<float4> name() { Texture2D<float4> r = ResourceDescriptorHeap[NOZ_BINDING(b)]; return r; }

#define NOZ_TEXTURE2D_ARRAY(name, b) \
    Texture2DArray<float4> name() { Texture2DArray<float4> r = ResourceDescriptorHeap[NOZ_BINDING(b)]; return r; }

#define NOZ_TEXTURE_DEPTH(name, b) \
    Texture2D<float> name() { Texture2D<float> r = ResourceDescriptorHeap[NOZ_BINDING(b)]; return r; }

#define NOZ_TEXTURE2D_UINT(name, b) \
    Texture2D<uint> name() { Texture2D<uint> r = ResourceDescriptorHeap[NOZ_BINDING(b)]; return r; }

#define NOZ_SAMPLER(name, b) \
    SamplerState name() { SamplerState r = SamplerDescriptorHeap[NOZ_BINDING(b)]; return r; }

#define NOZ_SAMPLER_COMPARISON(name, b) \
    SamplerComparisonState name() { SamplerComparisonState r = SamplerDescriptorHeap[NOZ_BINDING(b)]; return r; }

// Bone texture layout (sprite/texture shaders):
// - 128 texels wide (64 bones * 2 texels), one row per entity per frame
// - texel 0: M11, M12, M31, _   texel 1: M21, M22, M32, _
// - a bone index is row * 64 + local bone; row 0 bone 0 is the identity
#define NOZ_BONE_TRANSFORM(bone_texture) \
    float2 noz_bone_transform(int bone, float2 p) \
    { \
        int row = bone / 64; \
        int texel = (bone % 64) * 2; \
        float4 t0 = bone_texture().Load(int3(texel, row, 0)); \
        float4 t1 = bone_texture().Load(int3(texel + 1, row, 0)); \
        return float2(t0.x, t0.y) * p.x + float2(t1.x, t1.y) * p.y + float2(t0.z, t1.z); \
    }

#endif
