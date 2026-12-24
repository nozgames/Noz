//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// The picture script step (MeshPicture): its options, and the PNG it writes from the GPU's
// premultiplied resolve: halved, cropped to the model with a margin, straight alpha, so an edge
// keeps its colour (no dark fringe on a dark page) and the background is transparent.
public class MeshPictureTests
{
    [Fact]
    public void Parse_TakesViewsAndOptions()
    {
        var r = MeshPicture.Parse(["picture", "figure_scout", "out.png", "view=left", "clip=idle", "frame=3",
            "upper=throw@0", "fists=left,right", "carry=shield_raise@guard", "hold=club.mesh", "grip=-0.11,0,0", "curl=0", "rim=0", "size=512"], out var error);
        Assert.Null(error);
        Assert.NotNull(r);
        Assert.Equal((90f, 5f), (r!.Yaw, r.Pitch));
        Assert.Equal("idle", r.Clip);
        Assert.Equal(3, r.Frame);
        Assert.Equal("throw@0", r.Upper);
        Assert.Equal("Left,Right", r.Fists);
        Assert.Equal("shield_raise@guard", r.Carry);
        Assert.Equal("club.mesh", r.Hold);
        Assert.Equal(-0.11f, r.Grip.X, 4);
        Assert.Equal(0f, r.Curl);
        Assert.Equal(0f, r.Rim);
        Assert.Equal(512, r.Size);
    }

    [Fact]
    public void TheLevelThatLightsItIsItsOwnThenTheProjectsThenNone()
    {
        var plain = MeshPicture.Parse(["picture", "a", "b.png"], out _)!;
        var named = MeshPicture.Parse(["picture", "a", "b.png", "env=cave"], out _)!;
        var none = new EditorConfig(PropertySet.Load("[mesh]\n")!);
        var set = new EditorConfig(PropertySet.Load("[mesh]\npicture_level = field\n")!);
        Assert.Equal("", MeshPicture.LightingLevel(plain, none));
        Assert.Equal("field", MeshPicture.LightingLevel(plain, set));
        Assert.Equal("cave", MeshPicture.LightingLevel(named, set));
        // No level is no error: the engine's default environment.
        Assert.Equal(LevelEnvironment.Defaults, MeshPicture.ReadEnvironment(""));
    }

    [Theory]
    [InlineData("view=side", "no view")]
    [InlineData("colour=red", "unknown option")]
    [InlineData("props", "not key=value")]
    [InlineData("grip=1,2", "grip=1,2")]
    public void Parse_RefusesWhatItDoesNotKnow(string option, string says)
    {
        Assert.Null(MeshPicture.Parse(["picture", "a", "b.png", option], out var error));
        Assert.Contains(says, error);
    }

    [Fact]
    public void Write_HalvesCropsAndUnpremultiplies()
    {
        const int size = 40;   // drawn at twice the picture's 20 px
        var pixels = new byte[size * size * 4];
        void Set(int x, int y, byte r, byte g, byte b, byte a)
        {
            var o = (y * size + x) * 4;
            (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]) = (r, g, b, a);
        }
        // A half-transparent red block (premultiplied: 128 of alpha 128) over the picture's pixels 8 and 9.
        for (var y = 16; y < 20; y++)
            for (var x = 16; x < 20; x++)
                Set(x, y, 128, 0, 0, 128);
        // One sample in four of a white edge: a quarter covered, still white.
        Set(24, 16, 255, 255, 255, 255);

        var path = Path.Combine(Path.GetTempPath(), $"meshpicture_{Guid.NewGuid():N}.png");
        try
        {
            MeshPicture.Write(pixels, size, path, crop: true);
            using var image = Image.Load<Rgba32>(path);
            // The model is the picture's pixels 8..12 across, 8..9 down, and 4 px of margin round it.
            Assert.Equal(13, image.Width);
            Assert.Equal(10, image.Height);
            var red = image[4, 4];
            Assert.Equal((255, 0, 0, 128), (red.R, red.G, red.B, red.A));
            var edge = image[8, 4];
            Assert.Equal((255, 255, 255, 64), (edge.R, edge.G, edge.B, edge.A));
            Assert.Equal(0, image[0, 0].A);
            Assert.Equal(0, image[12, 9].A);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
