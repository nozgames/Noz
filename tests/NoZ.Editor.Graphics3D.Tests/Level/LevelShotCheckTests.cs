//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `level shots` (LevelShotCheck) on made-up cover: a solid sealed in planks has no gap, the same
//  with a plank out has one of that plank's size and place, also where the piece is placed turned.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelShotCheckTests
{
    private static ImportedSceneNode Box(string name, Vector3 min, Vector3 max, string? role = null)
    {
        Vector3 Corner(int i) => new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        return new ImportedSceneNode
        {
            Name = name, World = Matrix4x4.Identity,
            Extras = role == null ? new Dictionary<string, string>() : new Dictionary<string, string> { [role] = "1" },
            Vertices = Enumerable.Range(0, 8).Select(i => new MeshVertex3D(Corner(i), Vector3.UnitY, default, default, Vector4.One)).ToArray(),
            // Counter-clockwise from outside.
            Indices = [0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6],
        };
    }

    // A crate 2 x 1 x 1 m: its solid just inside five planks a side along X, each 0.2 m high and
    // 0.02 m thick on the faces at z = 0 and z = 1, with closed ends, top and bottom.
    private static List<ImportedSceneNode> Crate(int missing = -1)
    {
        List<ImportedSceneNode> nodes =
        [
            Box("crate_shot", new(0.02f, 0.02f, 0.02f), new(1.98f, 0.98f, 0.98f), "noz_shot"),
            Box("end_w", new(0, 0, 0), new(0.01f, 1, 1)), Box("end_e", new(1.99f, 0, 0), new(2, 1, 1)),
            Box("top", new(0, 0.99f, 0), new(2, 1, 1)), Box("bottom", new(0, 0, 0), new(2, 0.01f, 1)),
        ];
        for (var i = 0; i < 5; i++)
        {
            if (i == missing) continue;
            nodes.Add(Box($"plank_n{i}", new(0, i * 0.2f, 0), new(2, (i + 1) * 0.2f, 0.01f)));
            nodes.Add(Box($"plank_s{i}", new(0, i * 0.2f, 0.99f), new(2, (i + 1) * 0.2f, 1)));
        }
        return nodes;
    }

    private static readonly Vector3[] Sides = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitY];

    private static LevelShotCheck Placed(List<ImportedSceneNode> nodes, string placement)
    {
        var piece = new ScenePiece { Name = "crate", Library = "crate.mesh", Nodes = [.. nodes], Lights = [], Entities = [] };
        var level = LevelFile.Parse($"version 1\nmesh a asset=crate {{ {placement} }}\n", "test.level");
        var result = LevelAssembly.Assemble(level, _ => piece, _ => null);
        Assert.Empty(result.Warnings);
        return new LevelShotCheck(result.Nodes);
    }

    [Fact]
    public void ASealedBoxHasNoGap()
    {
        var check = new LevelShotCheck(Crate());
        Assert.Equal(1, check.SolidCount);
        foreach (var side in Sides) Assert.Empty(check.Along(side, "", new ShotCheckSettings()));
        Assert.Empty(check.Through(new(1, 0.5f, 4), -Vector3.UnitZ, Vector3.UnitY, 1f, "eye", new ShotCheckSettings()));
    }

    [Fact]
    public void AMissingPlankIsAGapOfItsSizeAndPlace()
    {
        var check = new LevelShotCheck(Crate(missing: 2));
        var gap = Assert.Single(check.Along(Vector3.UnitZ, "z", new ShotCheckSettings()));
        Assert.Equal((ShotFault.Gap, "crate_shot", "z"), (gap.Fault, gap.Solid, gap.From));
        Assert.InRange(gap.Width, 1.85f, 2f);
        Assert.InRange(gap.Height, 0.15f, 0.25f);
        Assert.InRange(gap.At.X, 0.9f, 1.1f);
        Assert.InRange(gap.At.Y, 0.4f, 0.6f);
        Assert.Equal(0.02f, gap.At.Z, 3);
        Assert.InRange(gap.Area, 0.3f, 0.5f);
        foreach (var side in new[] { Vector3.UnitX, -Vector3.UnitX, -Vector3.UnitY })
            Assert.Empty(check.Along(side, "", new ShotCheckSettings()));
    }

    [Fact]
    public void AnEyeSeesTheSameGap()
    {
        var check = new LevelShotCheck(Crate(missing: 2));
        var gap = Assert.Single(check.Through(new(1, 0.5f, 5), -Vector3.UnitZ, Vector3.UnitY, 0.6f, "eye", new ShotCheckSettings()));
        Assert.Equal((ShotFault.Gap, "crate_shot"), (gap.Fault, gap.Solid));
        Assert.InRange(gap.Width, 1.6f, 2f);        // the slanted rays at the sides meet the drawn ends
        Assert.InRange(gap.Height, 0.15f, 0.22f);
        Assert.InRange(gap.At.Y, 0.4f, 0.6f);
        Assert.Equal(0.98f, gap.At.Z, 2);
    }

    // Turned a quarter about +Y, local +Z faces world +X.
    [Fact]
    public void APlacedPieceIsCheckedWhereItStands()
    {
        var check = Placed(Crate(missing: 2), "position 10 3 -5; yaw 90");
        Assert.Empty(check.Along(Vector3.UnitZ, "z", new ShotCheckSettings()));
        var gap = Assert.Single(check.Along(-Vector3.UnitX, "-x", new ShotCheckSettings()));
        Assert.Equal("crate_shot@a", gap.Solid);
        Assert.Equal(10.98f, gap.At.X, 2);
        Assert.InRange(gap.At.Y, 3.4f, 3.6f);
        Assert.InRange(gap.At.Z, -6.1f, -5.9f);
        Assert.True(check.Has("a") && check.Has("crate_shot") && !check.Has("crate"));
        Assert.Single(check.Along(-Vector3.UnitX, "-x", new ShotCheckSettings(), n => LevelShotCheck.Named(n, "a")));
        Assert.Empty(check.Along(-Vector3.UnitX, "-x", new ShotCheckSettings(), n => LevelShotCheck.Named(n, "b")));
        Assert.Empty(check.Along(-Vector3.UnitX, "-x", new ShotCheckSettings { Min = new(0, 0, 0), Max = new(20, 3.2f, 0) }));
    }

    // Slabs of a floor side by side, drawn on top alone: nobody shoots at their buried sides.
    [Fact]
    public void AFloorsSlabsHaveNoGapBetweenThem()
    {
        var nodes = new List<ImportedSceneNode>();
        for (var i = 0; i < 4; i++)
        {
            nodes.Add(Box($"slab{i}", new(i * 4, -0.8f, 0), new(i * 4 + 4, 0, 4), "noz_shot"));
            var top = Box($"soil{i}", new(i * 4, 0, 0), new(i * 4 + 4, 0, 4));
            nodes.Add(new ImportedSceneNode { Name = top.Name, World = top.World, Extras = top.Extras, Vertices = top.Vertices, Indices = [.. top.Indices!.Skip(18).Take(6)] });
        }
        var check = new LevelShotCheck(nodes);
        Assert.Empty(check.Along(-Vector3.UnitY, "-y", new ShotCheckSettings()));
        foreach (var side in Sides[..4]) Assert.DoesNotContain(check.Along(side, "", new ShotCheckSettings()), f => !f.Outside);
    }

    // A solid a little larger than its art all round: strips, not a gap to report.
    [Fact]
    public void NarrowStripsAreLeftOut()
    {
        var check = new LevelShotCheck([Box("shot", new(0, 0, 0), new(2, 1, 1), "noz_shot"), Box("art", new(0.1f, 0, 0.1f), new(1.9f, 0.9f, 0.9f))]);
        foreach (var side in Sides) Assert.Empty(check.Along(side, "", new ShotCheckSettings()));
        Assert.NotEmpty(check.Along(Vector3.UnitZ, "z", new ShotCheckSettings { MinSize = 0.05f }));
    }

    [Fact]
    public void ArtFarBehindTheSolidsFaceIsInset()
    {
        var check = new LevelShotCheck([Box("shot", new(0, 0, 0), new(2, 1, 1), "noz_shot"), Box("art", new(0, 0, 0), new(2, 1, 0.6f))]);
        Assert.Empty(check.Along(Vector3.UnitZ, "z", new ShotCheckSettings()));
        var inset = Assert.Single(check.Along(-Vector3.UnitZ, "-z", new ShotCheckSettings()));
        Assert.Equal(ShotFault.Inset, inset.Fault);
        Assert.Equal(0.4f, inset.Depth, 2);
        Assert.Empty(check.Along(-Vector3.UnitZ, "-z", new ShotCheckSettings { Inset = 0.5f }));
    }

    // Drawn with `noshot`: from an eye, the bullet goes on through it.
    [Fact]
    public void AnEyeFindsWhatAShotFliesThrough()
    {
        var check = new LevelShotCheck([Box("banner", new(0, 0, 0), new(1, 1, 0.1f), "noshot"), Box("wall", new(-5, -5, -3), new(5, 5, -2))]);
        var through = Assert.Single(check.Through(new(0.5f, 0.5f, 4), -Vector3.UnitZ, Vector3.UnitY, 1f, "eye", new ShotCheckSettings()));
        Assert.Equal((ShotFault.Passes, "banner"), (through.Fault, through.Solid));
        Assert.InRange(through.Width, 0.95f, 1.05f);
        Assert.InRange(through.Depth, 2.09f, 2.3f);
    }

    // A block against a wall: from the wall's side nobody shoots at it, and two separate blocks of
    // one part are two solids.
    [Fact]
    public void OnlyFacesInTheOpenCountAndEachBlockIsItsOwn()
    {
        List<ImportedSceneNode> nodes = [Box("shot", new(0, 0, 0), new(1, 1, 1), "noz_shot"), Box("wall", new(-2, -1, 1.2f), new(8, 4, 2))];
        var check = new LevelShotCheck(nodes);
        Assert.Empty(check.Along(-Vector3.UnitZ, "-z", new ShotCheckSettings()));
        Assert.True(Assert.Single(check.Along(Vector3.UnitZ, "z", new ShotCheckSettings())).Outside);
        var far = Box("shot", new(4, 0, 0), new(5, 1, 1));
        var both = new ImportedSceneNode
        {
            Name = "shot", World = Matrix4x4.Identity, Extras = nodes[0].Extras,
            Vertices = [.. nodes[0].Vertices!, .. far.Vertices!], Indices = [.. nodes[0].Indices!, .. far.Indices!.Select(i => i + 8)],
        };
        Assert.Equal(2, new LevelShotCheck([both]).SolidCount);
    }

    // A wall facing +Z, 4 x 3 m, its solid 1 cm behind boards that leave the holes given (x, y, w, h) bare.
    private static List<ImportedSceneNode> Wall(string name, float z, params (float X, float Y, float W, float H)[] holes)
    {
        List<ImportedSceneNode> nodes = [Box(name, new(-2, 0, z - 0.3f), new(2, 3, z - 0.01f), "noz_shot")];
        float[] Cuts(float from, float to, IEnumerable<float> at) => [.. at.Append(from).Append(to).Distinct().Order()];
        var xs = Cuts(-2, 2, holes.SelectMany(h => new[] { h.X, h.X + h.W }));
        var ys = Cuts(0, 3, holes.SelectMany(h => new[] { h.Y, h.Y + h.H }));
        for (var i = 0; i + 1 < xs.Length; i++)
            for (var j = 0; j + 1 < ys.Length; j++)
            {
                var (x, y) = ((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2);
                if (holes.Any(h => x > h.X && x < h.X + h.W && y > h.Y && y < h.Y + h.H)) continue;
                nodes.Add(Box($"{name}_board_{i}_{j}", new(xs[i], ys[j], z - 0.01f), new(xs[i + 1], ys[j + 1], z)));
            }
        return nodes;
    }

    private static readonly ShotCheckSettings Settings = new();

    // From 12 m, as `level shots marker` looks and then looks again: a sample is about 5 cm there.
    private static (LevelShotCheck Check, LevelReviewCamera Eye, List<ShotFinding> Found) Wide(List<ImportedSceneNode> nodes)
    {
        var check = new LevelShotCheck(nodes);
        var eye = new LevelReviewCamera("qa_wall", new(0.013f, 1.5625f, 12), 0, 0, 60);
        return (check, eye, check.Through(eye, Settings));
    }

    private static string[] Lines((LevelShotCheck Check, LevelReviewCamera Eye, List<ShotFinding> Found) wide, LevelEditor.ShotRechecks? again) =>
        [.. LevelEditor.ShotLines("qa_wall:", wide.Found, wide.Eye, again == null ? null : gap => again.Look(wide.Check, gap, wide.Eye, Settings, null))];

    private static ShotRecheck Again((LevelShotCheck Check, LevelReviewCamera Eye, List<ShotFinding> Found) wide, ShotFinding gap) =>
        wide.Check.Recheck(gap, LevelEditor.Printed(wide.Eye.CloseUp(gap.At, gap.Width, gap.Height)), Settings);

    [Fact]
    public void ARecheckFindsTheGapThatIsThere()
    {
        var wide = Wide(Wall("wall_shot", 0, (0.5f, 1, 0.4f, 0.3f)));
        var gap = Assert.Single(wide.Found);
        var again = Again(wide, gap);
        Assert.Equal("wall_shot", again.Now!.Value.Solid);
        Assert.InRange(again.Now.Value.Width, 0.38f, 0.42f);
        Assert.InRange(again.Now.Value.Height, 0.28f, 0.32f);
        Assert.Empty(again.Others);

        var rechecks = new LevelEditor.ShotRechecks();
        var lines = Lines(wide, rechecks);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("recheck: still there, 0.40 x 0.30 m at (", lines[2]);
        Assert.Equal("level shots recheck: 1 gaps looked at again, 1 still there, 0 gone. Still there: wall_shot from qa_wall", rechecks.Summary());

        // The line under it and the one above name the same camera: pitch, yaw there, yaw, pitch here.
        float[] Numbers(string line, string after) => line[(line.IndexOf(after) + after.Length)..].TrimEnd(']').Split(',')
            .Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var camera = Numbers(lines[1], "camera [");
        var typed = Numbers(lines[2], "eye [");
        Assert.Equal([camera[0], camera[1], camera[2], camera[4], camera[3], camera[5]], typed);
        var repeated = wide.Check.Through(new LevelReviewCamera("eye", new(typed[0], typed[1], typed[2]), typed[4], typed[3], typed[5]), Settings);
        Assert.Equal(again.Now.Value with { From = "eye" }, Assert.Single(repeated));
    }

    [Fact]
    public void ARecheckDropsAStripTooNarrowToCount()
    {
        // Strips of 13 cm, under the 15 a gap takes: from afar some read as a sample more.
        var wide = Wide(Wall("wall_shot", 0, (-1.5f, 0.5f, 0.13f, 1), (-0.7f, 0.5f, 0.13f, 1), (0.31f, 0.5f, 0.13f, 1), (1.23f, 0.5f, 0.13f, 1)));
        var gap = Assert.Single(wide.Found);
        var again = Again(wide, gap);
        Assert.Null(again.Now);
        Assert.Null(again.Inset);
        Assert.Empty(again.Others);
        var rechecks = new LevelEditor.ShotRechecks();
        Assert.StartsWith("recheck: gone; again with eye [", Lines(wide, rechecks)[2]);
        Assert.Equal("level shots recheck: 1 gaps looked at again, 0 still there, 1 gone", rechecks.Summary());
    }

    [Fact]
    public void AnotherSolidInTheCloseViewIsNotTheGapStillThere()
    {
        // The strip's close view also takes in a real hole in the post beside it.
        var nodes = Wall("wall_shot", 0, (-0.7f, 0.5f, 0.13f, 1));
        nodes.AddRange([Box("post_shot", new(-0.45f, 0, 0.1f), new(0, 3, 0.4f), "noz_shot"),
            Box("post_low", new(-0.46f, 0, 0.09f), new(0.01f, 0.9f, 0.41f)), Box("post_high", new(-0.46f, 1.2f, 0.09f), new(0.01f, 3, 0.41f))]);
        var wide = Wide(nodes);
        var gap = wide.Found.Single(f => f.Solid == "wall_shot");
        var again = Again(wide, gap);
        Assert.Null(again.Now);
        Assert.Equal("post_shot", Assert.Single(again.Others).Solid);
        var rechecks = new LevelEditor.ShotRechecks();
        var lines = Lines(wide, rechecks);
        Assert.StartsWith("recheck: gone; also in view: a gap of post_shot, ", lines[Array.FindIndex(lines, l => l.StartsWith("gap: wall_shot")) + 1]);
        Assert.Equal("level shots recheck: 2 gaps looked at again, 1 still there, 1 gone. Still there: post_shot from qa_wall", rechecks.Summary());
    }

    [Theory]
    [InlineData(0.13f, false)]
    [InlineData(0.3f, true)]
    public void ASolidsOtherGapIsToldApartByItsPlace(float width, bool there)
    {
        // The gap looked at again (first on its own) and a larger one of the same solid 30 cm beside it.
        var gap = Assert.Single(Wide(Wall("wall_shot", 0, (-0.7f, 0.5f, 0.13f, 1))).Found);
        var both = Wide(Wall("wall_shot", 0, (-0.7f, 0.5f, width, 1), (-0.1f, 0.4f, 0.6f, 1.2f)));
        var again = Again(both, gap);
        Assert.Equal(there, again.Now != null);
        if (again.Now is { } now) Assert.InRange(now.Width, 0.28f, 0.32f);
        var other = Assert.Single(again.Others);
        Assert.Equal("wall_shot", other.Solid);
        Assert.InRange(other.At.X, -0.1f, 0.5f);
        Assert.Contains("; also in view: another gap of this solid, ", new LevelEditor.ShotRechecks().Look(both.Check, gap, both.Eye, Settings, null));
    }

    [Fact]
    public void ARecheckSaysWhenTheArtIsOnlyFartherBehind()
    {
        // A board put 25 cm behind the hole since: an inset now, no gap.
        var nodes = Wall("wall_shot", 0, (0.5f, 1, 0.4f, 0.3f));
        var wide = Wide(nodes);
        var gap = Assert.Single(wide.Found);
        nodes.Add(Box("back", new(0.3f, 0.8f, -0.28f), new(1.1f, 1.5f, -0.26f)));
        var again = Again((new LevelShotCheck(nodes), wide.Eye, wide.Found), gap);
        Assert.Null(again.Now);
        Assert.Equal(ShotFault.Inset, again.Inset!.Value.Fault);
    }

    [Fact]
    public void WithoutTheRecheckTheLinesAreAsTheyWere()
    {
        var wide = Wide(Wall("wall_shot", 0, (0.5f, 1, 0.4f, 0.3f)));
        var plain = Lines(wide, null);
        Assert.Equal(2, plain.Length);
        Assert.Equal("level shots qa_wall: 1 gaps, 0 inset, 0 flown through", plain[0]);
        Assert.Matches(@"^gap: wall_shot from qa_wall, 0\.\d\d x 0\.\d\d m at \([-\d.]+,[-\d.]+,[-\d.]+\), 0\.\d\d m\u00b2 in all, camera \[0\.013,1\.5625,12,[-\d.]+,[-\d.]+,\d+(\.\d)?\]$", plain[1]);
        // With it those lines are the same, and it is a line more under the gap.
        Assert.Equal(plain, Lines(wide, new LevelEditor.ShotRechecks()).Where(l => !l.StartsWith("recheck:")));
        Assert.Equal("level shots recheck: no gap to look at again", new LevelEditor.ShotRechecks().Summary());
    }
}
