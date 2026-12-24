using System.Numerics;
using MeshConvert.Silhouettes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

// `silhouettes` (Silhouettes/): the list it takes, the sizes it draws, a file in one's place, and how
// far apart two shapes are.
public class SilhouetteTests
{
    // A box `wide` by `tall` metres standing on the floor.
    private static CastFigure Box(string name, float wide, float tall)
    {
        Vector3 a = new(-wide / 2, 0, 0), b = new(wide / 2, 0, 0), c = new(wide / 2, tall, 0), d = new(-wide / 2, tall, 0);
        Vector3[] surface = [a, b, c, a, c, d];
        return new() { Id = name, Label = name, Height = tall, Stands = tall, Top = tall, Surface = new() { ["idle"] = surface, ["run"] = surface } };
    }

    [Fact]
    public void AListKeepsItsOrderAndEveryOneIsAsTallAsItsRow()
    {
        var cast = Cast.Load(["giant", "player", "Captain"], []);
        Assert.Equal(["npc.giant", "hero", "npc.captain"], cast.Select(f => f.Id));
        Assert.Equal(3 * 1.1f, cast[0].Height, 3);          // height times scale
        Assert.Equal(1.7f, cast[2].Height, 3);
        foreach (var f in cast)
        {
            Assert.InRange(f.Stands, 0.7f * f.Height, 1.05f * f.Height);
            Assert.Equal(Cast.Poses, f.Surface.Keys);
        }
        // The spear is in the shape and not in how tall he stands.
        Assert.True(LineUp.Shape(cast[2], "idle", "side", 100)!.W > 1.5f * LineUp.Shape(cast[1], "idle", "side", 100)!.W);
    }

    // The weapon art.cfg names is drawn in the fist it names, its bone with the skeleton's prefix or without.
    [Fact]
    public void AWeaponIsInTheHandArtCfgNames()
    {
        float Beside(string id)
        {
            var side = Cast.Load([id], [])[0].Surface["idle"];
            return side.Max(p => p.X) + side.Min(p => p.X);
        }
        Assert.True(Beside("test.club_left") > 0.02f);
        Assert.Equal(Beside("test.club_left"), Beside("test.club_left_bare"), 4);
        Assert.Equal(-Beside("test.club_left"), Beside("test.club_right"), 1);
    }

    [Fact]
    public void ALineUpIsAListOfArtCfg()
    {
        Assert.Equal(["player", "captain", "giant"], Cast.LineUp("camp"));
        Assert.Contains("line_up nowhere", Assert.ThrowsAny<Exception>(() => Cast.LineUp("nowhere")).Message);
    }

    [Fact]
    public void AFileStandsInOnesPlaceAtItsHeightOrTheOneSaid()
    {
        var guard = TestProject.Character("guard");
        var cast = Cast.Load(["captain", "player", guard + "@1.5"], [$"captain={guard}"]);
        Assert.True(cast[0].Swapped);
        Assert.Equal(1.7f, cast[0].Height, 3);
        Assert.Equal(1.5f, cast[2].Height, 3);
        Assert.Equal(1.5f / 1.7f, cast[2].Stands / cast[0].Stands, 2);
        Assert.Throws<ArgumentException>(() => Cast.Load(["player"], [$"captain={guard}"]));
        Assert.Throws<ArgumentException>(() => Cast.Load(["nobody"], []));
    }

    [Fact]
    public void APictureIsItsFrontCutFromItsBackground()
    {
        var path = Path.Combine(Path.GetTempPath(), $"silhouette_{Guid.NewGuid():N}.png");
        using (var image = new Image<Rgba32>(80, 120, new Rgba32(200, 200, 200)))
        {
            for (var y = 10; y < 110; y++) for (var x = 20; x < 60; x++) image[x, y] = new Rgba32(40, 60, 30);
            image.SaveAsPng(path);
        }
        try
        {
            var figure = Cast.Load([$"captain={path}@2"], [])[0];
            var front = LineUp.Shape(figure, "idle", "front", 50)!;
            Assert.Equal((40, 100), (front.W, front.H));
            Assert.Equal(4000, front.Area, 0);
            Assert.Null(LineUp.Shape(figure, "idle", "side", 50));
        }
        finally { File.Delete(path); }
    }

    // The limits (README "The line-up"), and one body beside itself, larger.
    [Fact]
    public void WhoWasTakenForAnotherFails()
    {
        Assert.Equal(["FAIL", "FAIL", "LOOK", "LOOK", "PASS"], new[] { (0.139f, 0.277f), (0.18f, 0.237f), (0.24f, 0.244f), (0.25f, 0.286f), (0.376f, 0.365f) }.Select(p => LineUpLimits.Level(p.Item1, p.Item2)));
        var guard = TestProject.Character("guard");
        var pairs = LineUp.Pairs(Cast.Load(["player", "captain", "giant"], [$"player={guard}", $"captain={guard}@1.5"]), 25, 1080);
        Assert.Equal(["FAIL", "PASS", "PASS"], pairs.Select(p => LineUpLimits.Level(p.Sized, p.Shape)));
    }

    [Fact]
    public void AStripHasARowAViewAndSaysWhereEachOneIs()
    {
        var path = Path.Combine(Path.GetTempPath(), $"strip_{Guid.NewGuid():N}.png");
        try
        {
            var strip = LineUp.Strip([Box("small", 0.5f, 1), Box("large", 1, 2)], path, "idle", ["front", "side"], 50);
            using var image = Image.Load<Rgba32>(path);
            Assert.Equal((strip["width"]!.GetValue<int>(), strip["height"]!.GetValue<int>()), (image.Width, image.Height));
            var front = strip["rows"]![0]!;
            var large = front["figures"]![1]!;
            Assert.Equal((50, 100), (large["width"]!.GetValue<int>(), large["height"]!.GetValue<int>()));
            var (x, floor) = (large["x"]!.GetValue<int>(), front["floor"]!.GetValue<int>());
            Assert.Equal(255, image[x + 25, floor - 1].A);
            Assert.Equal(255, image[x + 25, floor - 99].A);
            Assert.Equal(0, image[10, floor - 60].A);       // above the small one
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheSizeCountsAndIsLeftOutApart()
    {
        // The same box at two sizes: nothing apart with the size left out, three quarters with it.
        var pairs = LineUp.Pairs([Box("small", 0.5f, 1), Box("large", 1, 2), Box("low", 2, 0.5f)], 12, 1080);
        var same = pairs.Single(p => p.A == "small" && p.B == "large");
        Assert.InRange(same.Shape, 0, 0.03f);
        Assert.InRange(same.Sized, 0.73f, 0.77f);
        Assert.All(pairs.Where(p => p != same), p => Assert.True(p.Shape > 0.5f));
        // What hangs through the floor isn't seen.
        var sunk = Box("sunk", 1, 1);
        for (var i = 0; i < 6; i++) sunk.Surface["idle"][i].Y -= 0.5f;
        Assert.Equal(50, LineUp.Shape(sunk, "idle", "front", 100)!.H);
    }
}
