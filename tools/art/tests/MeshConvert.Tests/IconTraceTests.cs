//
//  The icon tracer (MeshConvert icon): a glyph drawn here (a disc with a square hole and a
//  separate bar) traced to a .sprite, read back by the editor's own sprite parser, and drawn
//  again to compare with the glyph. The tracer's own tests: OutlineTracerTests.cs.
//

using MeshConvert.Icon;
using NoZ.Editor;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class IconTraceTests
{
    private const int Size = 512;

    private static bool Ink(int x, int y)
    {
        double cx = x + 0.5 - 200, cy = y + 0.5 - 230;
        var disc = cx * cx + cy * cy <= 150 * 150;
        var hole = Math.Abs(cx) <= 50 && Math.Abs(cy) <= 50;
        var bar = x >= 390 && x < 450 && y >= 60 && y < 440;
        return (disc && !hole) || bar;
    }

    private static string GlyphPng(bool alpha)
    {
        var path = TestPaths.Scratch("glyph.png");
        if (alpha)
        {
            using var image = new Image<Rgba32>(Size, Size);
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                    image[x, y] = Ink(x, y) ? new Rgba32(255, 255, 255, 255) : new Rgba32(255, 255, 255, 0);
            image.SaveAsPng(path);
        }
        else
        {
            using var image = new Image<L8>(Size, Size);
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                    image[x, y] = new L8(Ink(x, y) ? (byte)255 : (byte)0);
            image.SaveAsPng(path);
        }
        return path;
    }

    [Fact]
    public void TheTracerFindsOutlinesAndHoles()
    {
        var mask = new bool[Size * Size];
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
                mask[y * Size + x] = Ink(x, y);
        var curves = OutlineTracer.Trace(mask, Size, Size, 2);
        Assert.Equal(3, curves.Count);
        Assert.Equal(2, curves.Count(c => !c.Hole));
        // The square hole and the bar keep their corners; the disc is all curves.
        Assert.All(curves, c => Assert.True(c.Segments.Count >= 2));
        Assert.Contains(curves, c => c.Segments.Count(s => s.Corner) >= 4 && c.Hole);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TracedSpriteReadsBackAndDrawsTheGlyph(bool alpha)
    {
        var png = GlyphPng(alpha);
        var sprite = Path.Combine(Path.GetDirectoryName(png)!, "icon_test.sprite");
        var (stats, _, w, h) = IconTrace.Run(png, sprite, new IconOptions());
        Assert.Equal((256, 256), (w, h));
        Assert.Equal(3, stats.Contours);
        Assert.Equal(1, stats.Holes);
        Assert.True(stats.ErrorPx <= 0.1 + 1e-9);
        Assert.Equal("[sprite]\nconstrained_size = 256x256\n", File.ReadAllText(sprite + ".meta"));

        // The editor reads it and writes the same text back.
        var text = File.ReadAllText(sprite);
        Assert.StartsWith("version 1\npath hole {\n    operation subtract\n", text);
        Assert.Equal(text, SpriteFile.Parse(text, sprite).Write());

        // Drawn at 256 px it is the glyph at half size.
        var drawn = Path.Combine(Path.GetDirectoryName(png)!, "drawn.png");
        SpriteRaster.Render(sprite, drawn, 256);
        using var image = Image.Load<L8>(drawn);
        int both = 0, either = 0;
        for (var y = 0; y < 256; y++)
            for (var x = 0; x < 256; x++)
            {
                var a = image[x, y].PackedValue > 127;
                var b = Ink(x * 2, y * 2);
                if (a && b) both++;
                if (a || b) either++;
            }
        Assert.True(both / (double)either > 0.98, $"IoU {both / (double)either:0.000}");
    }

    [Fact]
    public void ExistingMetaKeepsItsOtherSections()
    {
        var png = GlyphPng(false);
        var sprite = Path.Combine(Path.GetDirectoryName(png)!, "icon_kept.sprite");
        File.WriteAllText(sprite + ".meta", "[sprite]\nconstrained_size = 10x10\n\n[editor]\ncollection = icons\n");
        IconTrace.Run(png, sprite, new IconOptions { Pixels = "128", Ppu = 128 });
        Assert.Equal("[sprite]\nconstrained_size = 128x128\nppu = 128\n\n[editor]\ncollection = icons\n", File.ReadAllText(sprite + ".meta"));
    }
}
