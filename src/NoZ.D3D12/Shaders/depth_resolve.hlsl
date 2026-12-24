//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The driver's own multisampled depth resolve: keeps the nearest sample of each pixel (the
//  largest: the engine's depth is reversed-Z, near 1 and far 0) rather than averaging
//  unrelated surfaces.
//
//  Compiled when the driver builds (NoZ.D3D12.csproj runs DXC's dxc.exe) into
//  depth_resolve.nzdx, the same "NZDX" container the editor writes for shader assets, and
//  embedded in the driver; the game ships no compiler.

cbuffer NozBindings : register(b1)
{
    uint4 noz_bindings[4];
};

float4 vs_main(uint id : SV_VertexID) : SV_Position
{
    float2 p = float2((id << 1) & 2, id & 2);
    return float4(p * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
}

float fs_main(float4 position : SV_Position) : SV_Depth
{
    Texture2DMS<float> source = ResourceDescriptorHeap[noz_bindings[0].x];
    uint width, height, samples;
    source.GetDimensions(width, height, samples);
    float depth = 0.0;
    for (uint i = 0; i < samples; i++)
        depth = max(depth, source.Load(int2(position.xy), i));
    return depth;
}
