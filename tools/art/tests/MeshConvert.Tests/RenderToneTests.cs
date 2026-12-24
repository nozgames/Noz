using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class RenderToneTests
{
    // A square in the orthographic top view. Both triangles have the same lighting.
    private static string Square(string tone) => $$"""
        version 1
        palette palette
        vertices { v -1 0 1; v 1 0 1; v 1 0 -1; v -1 0 -1 }
        faces { f 0 1 2 3 gradient=metal_brass {{tone}} }
        """;

    private static Image<Rgb24> Preview(string tone)
    {
        var path = TestPaths.Scratch("square.mesh");
        File.WriteAllText(path, Square(tone));
        Render.Run(path, path, 64, ["textured"], TestPaths.Palette, ["t"]);
        return Image.Load<Rgb24>(path + "_textured_t.png");
    }

    [Fact]
    public void FaceToneColoursEveryTriangleAndDefaultsToTheMidpoint()
    {
        using var dark = Preview("tone=0.1");
        using var light = Preview("tone=0.9");
        using var normal = Preview("");
        using var middle = Preview("tone=0.5");
        foreach (var x in new[] { 15, 49 })
        {
            Assert.Equal(middle[x, 32], normal[x, 32]);
            Assert.True(dark[x, 32].R < normal[x, 32].R);
            Assert.True(normal[x, 32].R < light[x, 32].R);
        }
    }

    [Fact]
    public void CornerTonesFollowTheOriginalCornersAcrossTheCut()
    {
        using var image = Preview("{ tone 0 1 1 0 }");
        for (var x = 14; x < 52; x += 12)
        {
            Assert.Equal(image[x, 14], image[x, 49]);
            Assert.True(image[x - 6, 14].R < image[x, 14].R);
        }
    }

    [Fact]
    public void APlacedFbxLeavesTheMeshOnItsPalette()
    {
        var path = TestPaths.Scratch("square.mesh");
        var fbx = TestPaths.Scratch("below.fbx");
        File.WriteAllText(path, Square("tone=0.9"));
        File.WriteAllText(fbx, FbxModelTests.FbxText(
            [new(-0.5f, 0, 0.5f), new(0.5f, 0, 0.5f), new(0, 0, -0.5f)], [[0, 1, 2]],
            [new(0, 0), new(1, 0), new(0, 1)], [], "ByVertice", "0,0,0", "1,1,1", 100, embed: true));

        // The source triangle is entirely behind the square in the top view.
        Render.Run(path, path, 64, ["textured"], TestPaths.Palette, ["t"]);
        Render.Run($"{path}|{fbx}@0,-1,0", fbx, 64, ["textured"], TestPaths.Palette, ["t"]);
        Assert.Equal(File.ReadAllBytes(path + "_textured_t.png"), File.ReadAllBytes(fbx + "_textured_t.png"));
    }

    [Theory]
    [InlineData("tone=0.25 smooth=#true")]
    [InlineData("tone=0.5")]
    [InlineData("{ tone 0 0.1 0.5 1 }")]
    public void StaticTonesWriteBackAsInTheEditor(string tone)
    {
        var path = TestPaths.Scratch("square.mesh");
        File.WriteAllText(path, Square(tone));
        Assert.Equal(MeshFile.Load(path).Write().Replace("\r\n", "\n"),
            MeshText.Read(path).Write().Replace("\r\n", "\n"));
    }
}
