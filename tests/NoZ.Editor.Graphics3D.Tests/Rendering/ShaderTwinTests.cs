//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// The .metal twins (ShaderTwin.cs): the engine's own hold, and what would draw wrong is found.
public class ShaderTwinTests
{
    [Fact]
    public void EveryShaderOfTheEngineHasItsTwin()
    {
        var shaders = Directory.GetFiles(Path.GetDirectoryName(EngineFolder.File("assets/engine/shader/noz.hlsli"))!, "*.hlsl")
            .Concat(Directory.GetFiles(Path.GetDirectoryName(EngineFolder.File("assets/graphics3d/shader/vfx3d.hlsl"))!, "*.hlsl")).ToArray();
        Assert.True(shaders.Length > 30, $"only {shaders.Length} shaders found");
        Assert.Empty(shaders.SelectMany(s => ShaderTwin.Check(s).Select(w => $"{Path.GetFileNameWithoutExtension(s)}: {w}")));
    }

    private const string Hlsl = """
        NOZ_UNIFORM(globals, 0)
        NOZ_TEXTURE2D(first, 1)
        NOZ_SAMPLER(first_sampler, 2)
        NOZ_TEXTURE_DEPTH(depth, 3)
        NOZ_UNIFORM(lamps, 7)
        #define MOST_LAMPS 8
        struct Lamp { float3 at; float reach; float2 cone; };
        cbuffer globals : register(b0)
        {
            float4x4 projection;
            float time;
            float3 globals_pad;
            float2 size, offset;
            float3 tint;
            float4 rows[2];
            float last;
        };
        cbuffer lamps : register(b2) { Lamp lamp[2]; float count; };
        struct VertexInput { float3 position : LOC0; float4 color : LOC4; };
        VertexOutput vs_main(VertexInput input) { }
        float4 fs_main(VertexOutput input) : SV_Target { }
        """;

    private const string Metal = """
        constant int MostLamps = 8;
        struct Lamp { packed_float3 at; float reach; float2 cone; float2 pad; };
        struct Globals
        {
            float4x4 projection;
            float time;
            packed_float3 globals_pad;
            float2 size, offset;
            float3 tint;
            float4 rows[2];
            float last;
        };
        struct Lamps { Lamp lamp[2]; };
        struct VertexInput { float3 position [[attribute(0)]]; };
        vertex VertexOutput vs_main(VertexInput input [[stage_in]], constant Globals& globals [[buffer(0)]]) { }
        fragment float4 fs_main(VertexOutput input [[stage_in]], constant Globals& g [[buffer(0)]], constant Lamps& lamps [[buffer(2)]],
            texture2d<float> first [[texture(1)]], sampler linear [[sampler(2)]], depth2d<float> depth [[texture(3)]]) { }
        """;

    [Fact]
    public void ATwinMayStopEarlyAndNameThingsItsOwnWay() => Assert.Empty(ShaderTwin.Compare(Hlsl, Metal));

    [Theory]
    [InlineData("packed_float3 globals_pad", "float3 globals_pad", "globals.globals_pad: at byte 68 in the .hlsl, 80 here")]
    [InlineData("float2 size, offset;", "float2 offset, size;", "globals.offset: at byte 88 in the .hlsl, 80 here")]
    [InlineData("float3 tint;", "packed_float3 tint; float more;", "globals.more: not in the .hlsl")]
    [InlineData("float2 cone; float2 pad;", "float2 cone;", "lamps.lamp: every 32 bytes in the .hlsl, every 24 here")]
    [InlineData("packed_float3 at; float reach;", "float reach; packed_float3 at;", "lamps.lamp.reach: at byte 12 in the .hlsl, 0 here")]
    [InlineData("first [[texture(1)]]", "first [[texture(3)]]", "first: texture 1 in the .hlsl, 3 here, where that has depth")]
    [InlineData("first [[texture(1)]]", "first [[texture(4)]]", "first: the .hlsl has no texture 4")]
    [InlineData("depth2d<float> depth", "texture2d<float> depth", "depth: depth2d<float> by the .hlsl, texture2d<float> here")]
    [InlineData("lamps [[buffer(2)]]", "lamps [[buffer(3)]]", "lamps: the .hlsl has no buffer 3")]
    [InlineData("float3 position [[", "float2 position [[", "position: vertex input 0 is float3 position in the .hlsl, float2 here")]
    [InlineData("MostLamps = 8", "MostLamps = 4", "MostLamps is 4, MOST_LAMPS in the .hlsl 8")]
    [InlineData("fragment float4 fs_main", "fragment uint fs_main", "fs_main writes float4 in the .hlsl, uint here")]
    [InlineData("vertex VertexOutput vs_main", "vertex VertexOutput vs_other", "only the .hlsl has vs_main")]
    public void WhatWouldDrawWrongIsFound(string from, string to, string found)
    {
        Assert.Contains(from, Metal);
        Assert.Contains(found, ShaderTwin.Compare(Hlsl, Metal.Replace(from, to)));
    }
}
