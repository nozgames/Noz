//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A palette's gloss (`gloss`, in the texture's alpha as 1 - gloss) and its gradients' width
//  (`gradient_size`): read, saved, laid out and exported; and the shaders that draw a gloss only as far
//  as the draw asks (Shapes3D.Gloss, 0 at first).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class PaletteGlossTests : PaletteShineFixture
{
    private MeshPaletteDocument Open(string size, string lines)
    {
        var path = Path.Combine(_folder, "paint.palette");
        File.WriteAllText(path, $"version 2\nsize 1024\ngradient_size {size}\nfilter linear\n\n{lines}");
        var palette = new MeshPaletteDocument { Path = path, Name = "paint" };
        palette.Load();
        return palette;
    }

    private const string Lines =
        "gradient 0 rubber\n    stop 0 #202020\n    stop 1 #404040\n" +
        "gradient 9 steel\n    role tracks\n    shine 0.5 1 0.25\n    gloss 0.75\n    stop 0 #808080\n    stop 1 #c0c0c0\n";

    [Fact]
    public void GlossAndWidthSurviveASave()
    {
        var palette = Open("128 8", Lines);
        Assert.Equal((8, 128, true), (palette.GradientColumns, palette.GradientRows, palette.HasGloss));
        palette.SetGradient(palette.GetGradient(0)! with { Gloss = 0.1f });
        palette.Save();
        var text = File.ReadAllText(palette.Path);
        Assert.Contains("gradient_size 128 8", text);
        Assert.Contains("    shine 0.5 1 0.25", text);
        var again = Again(palette);
        Assert.Equal((0.1f, 0.75f), (again.FindGradient("rubber")!.Gloss, again.FindGradient("steel")!.Gloss));
        Assert.Equal(new(0.5f, 1f, 0.25f), Of(again, "steel"));
    }

    [Theory]
    [InlineData("128 8", 8)]
    [InlineData("256 8", 4)]
    public void TheTextureHasGlossInItsAlphaWhereTheUvsPoint(string size, int columns)
    {
        var document = Open(size, Lines);
        var pixels = document.CreateGradientPixels();
        foreach (var palette in new[] { MeshPalette.FromDocument(document), MeshPalette.Load(document.Path) })
        {
            Assert.Equal(columns, palette.Columns);
            foreach (var (name, alpha) in new[] { ("rubber", 255), ("steel", 64) })
                foreach (var tone in new[] { 0f, 0.5f, 1f })
                {
                    Assert.True(palette.TryGetUv(name, tone, out var uv));
                    Assert.Equal(alpha, pixels[(int)(uv.Y * 1024) * 1024 + (int)(uv.X * 1024)].A);
                    Assert.True(palette.TryGetGradient(uv, out var back, out var at));
                    Assert.Equal(name, back);
                    Assert.Equal(tone, at, 3);
                }
            var flat = palette.FlatPixels();
            Assert.True(palette.TryGetUv("steel", 0.5f, out var middle));
            Assert.Equal(64, flat[(int)(middle.Y * 1024) * 1024 + (int)(middle.X * 1024)].A);
        }
        // The shine finds its slot by the same grid.
        var texture = document.ShineChunk();
        Materials3D.Load(texture);
        try { Assert.Equal((columns, 128), (Materials3D.Columns, Materials3D.Rows)); }
        finally { Materials3D.Load([]); (Materials3D.Columns, Materials3D.Rows) = (4, 128); }
    }

    // A palette without gloss is as opaque as it always was.
    [Fact]
    public void WithoutGlossTheTextureIsOpaque()
    {
        var palette = Open("256 8", "gradient 3 stone\n    stop 0 #202020\n    stop 1 #404040\n");
        Assert.False(palette.HasGloss);
        Assert.All(palette.CreateGradientPixels(), p => Assert.Equal(255, p.A));
        palette.Save();
        Assert.DoesNotContain("gloss", File.ReadAllText(palette.Path));
    }

    [Theory]
    [InlineData("96 8")]
    [InlineData("16 8")]
    [InlineData("2048 8")]
    [InlineData("256 4")]
    [InlineData("256")]
    public void AnotherWidthIsRefused(string size) => Assert.Equal(0, MeshPaletteDocument.ParseGradientWidth(size));

    [Theory]
    [InlineData("lit3d_textured.hlsl", "surface.z")]
    [InlineData("lit3d_textured.metal", "globals.surface.z")]
    [InlineData("lit3d_skinned.hlsl", "surface.z")]
    [InlineData("lit3d_skinned.metal", "globals.surface.z")]
    public void AShaderDrawsAsMuchAsTheDrawAsks(string shader, string asked) =>
        Assert.Contains($"float gloss = (1.0 - base.a) * {asked};", File.ReadAllText(EngineFolder.File($"assets/graphics3d/shader/{shader}")));
}
