//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  as=outline: black where the thing is and light where it is not, in every call that shows a mesh, without a floor.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class SilhouetteTests(TestGame game) : IClassFixture<TestGame>
{
    private static Surface Of(params (float X, float Y)[] corners) =>
        new("it", [.. corners.Select(c => new MeshVertex3D(new Vector3(c.X, c.Y, 0.5f), Vector3.UnitZ, Vector4.Zero, default, Vector4.One))], [.. Enumerable.Range(0, corners.Length).Select(i => (uint)i)], "", null) { Outline = true };

    [Fact]
    public void It_is_dark_inside_and_light_outside_whichever_way_round_its_faces_go()
    {
        // The left half of the picture, in two triangles that go round differently.
        var half = Of((-1f, -1f), (0f, -1f), (0f, 1f), (-1f, -1f), (-1f, 1f), (0f, 1f));
        using var image = Silhouette.Draw([half], Matrix4x4.Identity, 40, 20);
        Assert.Equal((40, 20), (image.Width, image.Height));
        for (var y = 0; y < 20; y++)
        {
            Assert.True(image[2, y].R < 32 && image[18, y].R < 32, $"{y}");
            Assert.True(image[21, y].R > 200 && image[37, y].R > 200, $"{y}");
        }
    }

    [Fact]
    public void An_edge_through_a_pixel_is_grey()
    {
        using var image = Silhouette.Draw([Of((-1f, -1f), (1f, -1f), (1f, 1f))], Matrix4x4.Identity, 20, 20);
        Assert.InRange(image[10, 9].R, 40, 200);
    }

    [Fact]
    public void Look_and_compare_have_it_with_nothing_but_black_and_light()
    {
        if (!File.Exists(Path.Combine(game.Root, "assets/outlined.mesh")))
        {
            game.Write("assets/outlined.mesh", MotionTests.Figure("    clip wave \"outlined/wave.anim\"\n    clip slow \"outlined/slow.anim\"\n"));
            game.Write("assets/outlined/wave.anim", MotionTests.Clip("fps=30 end=20", ("RightArm", "r 0 0 0 0; r 10 -120 0 0; r 20 0 0 0")));
            game.Write("assets/outlined/slow.anim", MotionTests.Clip("fps=30 end=40", ("RightArm", "r 0 0 0 0; r 20 -60 0 0; r 40 0 0 0")));
        }
        foreach (var call in new string[][] { ["look", "outlined", "as=outline"], ["look", "outlined", "as=figure,outline"], ["look", "outlined", "clip=wave", "frame=0,5,10", "as=outline"], ["compare", "outlined", "clip=wave", "with=slow", "as=outline"] })
        {
            var answer = game.Call(call[0], call[1..]);
            Assert.False(answer.Failed, $"{string.Join(' ', call)}: {answer.Text}");
            Assert.DoesNotContain("light: ", answer.Text);
        }
        var motion = Motion.Of(game.Studio, game.Studio.Model("outlined", game.Root), "wave", new Args([], game.Root).With("as", "outline"));
        var moment = ((ISource)motion).At(0.2f, "");
        Assert.All(moment.Surfaces, s => Assert.True(s.Outline, s.Name));      // no floor among them
        Assert.Empty(moment.Paths);
    }
}
