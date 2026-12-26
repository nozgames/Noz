//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether a mesh's planes are one even tone each: what is found, what the step that is told does, what a weld and
//  `check since=` say, what the picture shows.
//

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class LeakTests : IDisposable
{
    private readonly TestGame game = new();
    public void Dispose() => game.Dispose();

    // A roof: two slopes of two squares each that meet along the ridge 1-4-7, `fold` metres down on either side, lit by its islands.
    //   0 1 2      z 1
    //   3 4 5      z 0
    //   6 7 8      z -1
    internal static string Roof(float fold, string edges = "", string left = "", string right = "", string more = "", bool twice = false, string rig = "", bool middle = false, Func<int, string>? weights = null)
    {
        var text = new StringBuilder($"version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\n{rig}vertices {{\n");
        var n = 0;
        foreach (var z in new[] { 1f, 0f, -1f })
            foreach (var x in twice ? new[] { -1f, 0f, 0f, 1f } : [-1f, 0f, 1f])
            {
                // Its ridge goes from side to side; middle: along the middle of a body, where nothing begins a border.
                var (across, along) = middle ? (x, z) : (z, -x);
                text.Append(FormattableString.Invariant($"    v {across} {(x == 0f ? 1f : 1f - fold)} {along}{weights?.Invoke(n++) ?? ""}\n"));
            }
        text.Append("}\nfaces part=roof {\n");
        var wide = twice ? 4 : 3;
        for (var row = 0; row < 2; row++)
            for (var side = 0; side < 2; side++)
            {
                var a = row * wide + side * (wide - 2);
                text.Append($"    f {a} {a + wide} {a + wide + 1} {a + 1} gradient=green{(side == 0 ? left : right)}\n");
            }
        return text.Append("}\n").Append(edges.Length > 0 ? $"edges {{\n{edges}}}\n" : "").Append(more).ToString();
    }

    internal const string Ridge = "    sharp 1 4\n    sharp 4 7\n";
    private string Check(string mesh, params string[] more) => game.Call("check", [mesh, "camera=any", .. more]).Text;

    // The step the row tells, done.
    private string Mended(string mesh, string said)
    {
        var step = Regex.Match(said, "edit " + mesh + " do=\"([^\"]+)\"");
        Assert.True(step.Success, said);
        game.Call("edit", mesh, "do=" + step.Groups[1].Value, "picture=false");
        return step.Groups[1].Value;
    }

    [Fact]
    public void AnEdgeThatLostItsMarkIsNamedWithTheStepThatPutsItBack()
    {
        game.Write("assets/roof.mesh", Roof(2f, Ridge));
        Assert.DoesNotContain("even tone", Check("roof"));
        game.Write("assets/roof.mesh", Roof(2f));
        var said = Check("roof");
        Assert.Contains("not one even tone: 1 plane", said);
        Assert.Contains("through 2 edges at 0,1,0", said);
        Assert.Contains("near:0,0,0,", said);
        Assert.Equal("sharp edges=1-4-7", Mended("roof", said));
        Assert.DoesNotContain("even tone", Check("roof"));
    }

    // An arch of quads over the middle, eight columns wide and five rows long; several stand over each other.
    internal static string Arch(int several = 1)
    {
        var text = new StringBuilder("version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {\n");
        for (var i = 0; i < several; i++)
            for (var row = 0; row <= 5; row++)
                for (var column = 0; column <= 8; column++)
                    text.Append(FormattableString.Invariant($"    v {MathF.Sin((column - 4) * 0.35f):0.####} {i * 2f + MathF.Cos((column - 4) * 0.35f):0.####} {1f - row * 0.4f:0.##}\n"));
        text.Append("}\nfaces part=arch {\n");
        for (var i = 0; i < several; i++)
            for (var row = 0; row < 5; row++)
                for (var column = 0; column < 8; column++)
                    if (i * 54 + row * 9 + column is var v) text.Append($"    f {v} {v + 9} {v + 10} {v + 1} gradient=green\n");
        return text.Append("}\n").ToString();
    }

    [Fact]
    public void NoBorderBeginsDownTheMiddleAndEachGoesAlongAWholeRow()
    {
        game.Write("assets/nose.mesh", Roof(2f, middle: true));
        Assert.Contains("a border down the middle", Check("nose"));
        Assert.DoesNotContain("edit nose do=", Check("nose"));
        // One that is there and stops is taken on.
        game.Write("assets/nose.mesh", Roof(0.6f, "    sharp 1 4\n", middle: true));
        Assert.Equal("sharp edges=4-7", Mended("nose", Check("nose")));

        game.Write("assets/arch.mesh", Arch());
        var step = Mended("arch", Check("arch"));
        Assert.DoesNotContain("even tone", Check("arch"));
        var columns = Regex.Match(step, "^sharp edges=(.+)$").Groups[1].Value.Split(',').Select(l => l.Split('-').Select(int.Parse).ToArray()).ToArray();
        Assert.All(columns, l => { Assert.Equal(6, l.Length); Assert.Single(l.Select(v => v % 9).Distinct()); Assert.NotEqual(4, l[0] % 9); });
        // Alike on both sides.
        Assert.Equal(columns.Select(l => l[0] % 9).Order(), columns.Select(l => 8 - l[0] % 9).Order());
    }

    // A fold aslant over triangles: no row goes along it, and whole faces would step.
    private static string Aslant(float at = 0f, bool both = false)
    {
        var text = new StringBuilder("version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {\n");
        foreach (var side in both ? new[] { 1f, -1f } : [1f])
            for (var y = 0; y <= 12; y++)
                for (var x = 0; x <= 10; x++)
                    text.Append(FormattableString.Invariant($"    v {side * (at + x * 0.05f):0.#####} {y * 0.05f:0.#####} {-1.5f * MathF.Abs(Fold(x * 0.05f, y * 0.05f)):0.#####}\n"));
        text.Append("}\nfaces part=roof {\n");
        for (var s = 0; s < (both ? 2 : 1); s++)
            for (var y = 0; y < 12; y++)
                for (var x = 0; x < 10; x++)
                {
                    var a = s * 143 + y * 11 + x;
                    foreach (var f in new[] { new[] { a, a + 1, a + 12 }, [a, a + 12, a + 11] }) text.Append($"    f {string.Join(' ', s == 0 ? f : f.Reverse())} gradient=green plane=slope\n");
                }
        return text.Append("}\n").ToString();
    }

    // How far a place lies off the fold.
    private static float Fold(float x, float y) => ((x - 0.25f) * 0.9f - (y - 0.3f) * 0.3f) / MathF.Sqrt(0.9f);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutRowsTheBorderIsADrawnLine(bool both)
    {
        game.Write("assets/slant.mesh", Aslant(both ? 0.1f : 0f, both));
        var step = Mended("slant", Check("slant"));
        Assert.StartsWith("cut island:", step);
        Assert.Contains("through=on snap=", step);
        Assert.Contains("to=slope_2", step);
        Assert.DoesNotContain("edit slant do=\"cut", Check("slant"));
        var mesh = game.Studio.Model("slant", game.Root).Source;
        var faces = mesh.Faces.ToArray();
        foreach (var side in both ? new[] { 1f, -1f } : [1f])
        {
            int[] Of(string plane) => [.. faces.Where(f => f.Plane == plane && Choice.Middle(mesh, f).X * side > 0f).SelectMany(f => f.Vertices).Distinct()];
            var border = Of("slope").Intersect(Of("slope_2")).ToArray();
            Assert.True(border.Length > 8, $"{border.Length}");
            // One straight line, near the fold; its ends may lie at a corner of the open edge.
            Assert.True(border.Count(v => MathF.Abs(Fold(MathF.Abs(mesh.Vertices[v].X) - (both ? 0.1f : 0f), mesh.Vertices[v].Y)) < 0.02f) >= border.Length - 2);
        }
        // Each is one slope now, but for the faces whose corners lay on both.
        foreach (var plane in faces.GroupBy(f => (f.Plane, Choice.Middle(mesh, f).X > 0f)))
        {
            var way = System.Numerics.Vector3.Normalize(plane.Aggregate(default(System.Numerics.Vector3), (s, f) => s + Choice.Area(mesh, f)));
            Assert.True(plane.Where(f => System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(Choice.Area(mesh, f)), way) < 0.97f).Sum(f => Choice.Area(mesh, f).Length()) < plane.Sum(f => Choice.Area(mesh, f).Length()) * 0.05f);
        }
        // No slivers, and everything is there.
        Assert.All(faces, f => Assert.True(Choice.Area(mesh, f).Length() / Enumerable.Range(0, f.Vertices.Length).Max(k => System.Numerics.Vector3.Distance(mesh.Vertices[f.Vertices[k]], mesh.Vertices[f.Vertices[(k + 1) % f.Vertices.Length]])) > 0.004f));
        Assert.All(faces, f => Assert.Equal("green", f.Gradient));
    }

    [Fact]
    public void TwoNamedPlanesInOneIslandAreToldByNameHoweverFlat()
    {
        game.Write("assets/roof.mesh", Roof(0.1f, "", " plane=slope_a", " plane=slope_b"));
        var said = Check("roof");
        Assert.Matches("slope_[ab] and slope_[ab] are one island", said);
        Assert.StartsWith("plane plane:slope_", Mended("roof", said));
        Assert.DoesNotContain("even tone", Check("roof"));
    }

    [Fact]
    public void OnePlaneBentTooFarGetsTwoNamesSoThatItsMarkStays()
    {
        game.Write("assets/roof.mesh", Roof(2f, "", " plane=slope", " plane=slope"));
        Mended("roof", Check("roof"));
        game.Call("edit", "roof", "do=plane all", "picture=false");
        Assert.DoesNotContain("even tone", Check("roof"));
    }

    [Fact]
    public void ASharpLineThatStopsHalfWayIsTakenOn()
    {
        game.Write("assets/roof.mesh", Roof(0.6f, "    sharp 1 4\n"));
        var said = Check("roof");
        Assert.Contains("a sharp edge stops inside", said);
        Assert.Equal("sharp edges=4-7", Mended("roof", said));
        Assert.DoesNotContain("even tone", Check("roof"));
    }

    [Fact]
    public void AnIslandThatFacesNoWayIsNoEvenPlane()
    {
        // A closed box without a mark: its faces cancel out and the import lights it round.
        game.Write("assets/ball.mesh", TestGame.Box(more: "smooth_angle 180\nisland_normals 1\n"));
        var said = Check("ball");
        Assert.Contains("faces no way as a whole", said);
        Mended("ball", said);
        Assert.DoesNotContain("faces no way", Check("ball"));
        // Not lit by islands: round is meant.
        game.Write("assets/round.mesh", TestGame.Box(more: "smooth_angle 180\n"));
        Assert.DoesNotContain("even tone", Check("round"));
    }

    private const string Rig = "bones {\n    bone Hips { head 0 0 0; length 1 }\n    bone Head parent=Hips { head 0 1 0; length 1 }\n}\nclips {\n    clip nod \"nod.anim\"\n}\n";

    [Fact]
    public void LightThatRunsInsideAPlaneInAClipIsTold()
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        // An even sheet whose one side goes with the head, and one that goes with it whole.
        game.Write("assets/half.mesh", Roof(0f, rig: Rig, weights: n => n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }"));
        game.Write("assets/all.mesh", Roof(0f, rig: Rig, weights: _ => " { w Head 1 }"));
        var said = Check("half");
        Assert.Contains("the light runs inside", said);
        Assert.Contains("in nod frame", said);
        Assert.DoesNotContain("even tone", Check("all"));
        // `ready` of the clip tells what one surely sees of it.
        Assert.DoesNotContain("light:", game.Call("ready", "half:nod").Text);
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 120\n}\n");
        Assert.True(game.Call("ready", "half:nod").Text is var ready && ready.Contains("light: planes that are one tone at rest run in it", StringComparison.Ordinal), Check("half") + ready);
        Assert.DoesNotContain("light:", game.Call("ready", "all:nod").Text);
    }

    private const string AsOne = "[mesh]\nisland_weights = mean\n";

    // editor.cfg with these lines more, or as it was.
    private void Config(string more)
    {
        var path = Path.Combine(game.Root, "editor.cfg");
        _config ??= File.Exists(path) ? File.ReadAllText(path) : "";
        game.Write("editor.cfg", _config.TrimEnd() + "\n" + more);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(++_written));
    }
    private string? _config;
    private int _written;

    [Fact]
    public void WhereThePlanesTurnAsOneNoLightRuns()
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        game.Write("assets/half.mesh", Roof(0f, rig: Rig, weights: n => n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }"));
        Assert.Contains("the light runs inside", Check("half"));
        Config(AsOne);
        Assert.DoesNotContain("the light runs inside", Check("half"));
        Config("");
        Assert.Contains("the light runs inside", Check("half"));
    }

    // Where planes turn as one, one that goes over a joint has no light running in it: it is wrong as a whole, and told so.
    [Theory]
    [InlineData("", "sharp edges=1-4-7")]
    [InlineData(" plane=wing", "plane plane:wing bone:Head to=wing_2")]
    public void APlaneThatFoldsOverAJointIsToldWithTheBorderAtTheFold(string plane, string step)
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 120\n}\n");
        game.Write("assets/fold.mesh", Roof(0f, left: plane, right: plane, rig: Rig, weights: n => (n % 3) switch { 0 => " { w Head 1 }", 1 => " { w Hips 0.5; w Head 0.5 }", _ => " { w Hips 1 }" }));
        Assert.DoesNotContain("turns as one", Check("fold"));
        Assert.DoesNotContain("folds", game.Call("ready", "fold").Text);
        Config(AsOne);
        var said = Check("fold");
        Assert.Contains("1 plane folds over a joint and is one wrong tone", said.Split('\n')[0]);
        Assert.Contains("folds, and turns as one", said);
        Assert.Contains("a border at the fold", said);
        Assert.Contains("light.folds", game.Call("ready", "fold").Text);
        Assert.Equal(step, Mended("fold", said));
        Assert.DoesNotContain("turns as one", Check("fold"));
        Assert.DoesNotContain("light.folds", game.Call("ready", "fold").Text);
    }

    // Its corners hang by turns on the one bone and the other: no border goes between them, and it is one line, whole with all=true.
    [Fact]
    public void A_plane_that_folds_where_no_border_helps_is_one_line()
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 120\n}\n");
        game.Write("assets/checker.mesh", Roof(0f, left: " plane=wing", right: " plane=wing", rig: Rig, weights: n => n % 2 == 0 ? " { w Head 1 }" : " { w Hips 1 }"));
        Config(AsOne);
        try
        {
            var said = Check("checker");
            Assert.Matches("(?m)^~ 1 plane folds at a joint, and turns as one: wing up to [0-9]+ degrees off its light, .* near:.*No border between two of its bones is enough", said);
            Assert.DoesNotContain("in the moments", said);
            Assert.Matches("(?m)^~ wing folds, and turns as one: [0-9]+ % of it", Check("checker", "all=true"));
        }
        finally { Config(""); }
    }

    // What `ready` keeps goes by the setting where it tells of light in a pose, and by nothing else; off, no file of it names the setting.
    [Fact]
    public void WhatReadyKeepsNoticesTheSetting()
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        game.Write("assets/half.mesh", Roof(0f, rig: Rig, weights: n => n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }"));
        game.Write("assets/plain.mesh", TestGame.Rigged());
        game.Write("seen.png", "a picture");
        string Ready(params string[] words) => game.Call("ready", words).Text;
        string Kept(string mesh) => File.ReadAllText(Path.Combine(game.Root, $"assets/{mesh}.ready"));
        foreach (var mesh in new[] { "half", "plain" }) Ready(mesh, "keep=on");
        foreach (var look in new[] { "look.clips", "look.form" }) Assert.Contains("seen by Ada", Ready("half", "seen=" + look, "by=Ada", $"saw=It moves there as a roof does, for {look}", "picture=seen.png"));
        Assert.DoesNotContain("island_weights", Kept("half"));
        var plain = Kept("plain");

        Config(AsOne);
        Assert.Contains("island_weights", Ready("kept=true", "half"));
        Assert.DoesNotContain("changed since", Ready("kept=true", "plain"));
        // What is still to do stands before what was seen.
        string ToDo() => Ready("half").Split("\nSEEN")[0];
        var said = ToDo();
        Assert.Contains("look.clips", said);
        Assert.DoesNotContain("look.form", said);
        Assert.Contains("editor.cfg#mesh#island_weights", Kept("half"));
        Ready("plain");
        Assert.Equal(plain, Kept("plain"));

        Ready("half", "seen=look.clips", "by=Ada", "saw=It moves there as one plane does, all of it", "picture=seen.png");
        Assert.DoesNotContain("look.clips", ToDo());
        Config("");
        Assert.Contains("island_weights", Ready("kept=true", "half"));
        Assert.Contains("look.clips", ToDo());
        Assert.DoesNotContain("file editor.cfg", Kept("half"));
    }

    [Fact]
    public void SinceTellsIslandsThatBecameOneOrFellApart()
    {
        game.Write("assets/roof.mesh", Roof(0.05f, Ridge));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a roof");
        Assert.DoesNotContain("island", Check("roof", "since=HEAD"));
        game.Write("assets/roof.mesh", Roof(0.05f, Ridge + "    sharp 3 4\n"));
        Assert.Matches("\nparted: .*, now 2 planes, each even", Check("roof", "since=HEAD"));
        game.Write("assets/roof.mesh", Roof(0.05f));
        var said = Check("roof", "since=HEAD");
        Assert.Contains("now one island, lit as one", said);
        Assert.Contains("through 2 edges at 0,1,0", said);
        Assert.Equal("sharp edges=1-4-7", Mended("roof", said));
        Assert.DoesNotContain("island", Check("roof", "since=HEAD"));
    }

    private void Commit(string words)
    {
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", words);
    }

    // A shoulder worked over: the mark between two planes is gone and light runs in a third. Nobody reads on under "nothing broken".
    [Fact]
    public void TheFirstLineSaysWhichPlanesAreNewlyOffTheirLight()
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 120\n}\n");
        string Body(string edges, bool pulled) => Roof(2f, edges, " plane=chest", " plane=chest", rig: Rig, weights: n => pulled && n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }");
        string Sheet(bool pulled) => Roof(0f, rig: Rig, weights: n => pulled && n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }");
        game.Write("assets/shoulder.mesh", Body(Ridge, false));
        game.Write("assets/sleeve.mesh", Sheet(false));
        game.Write("assets/old.mesh", Body("", false));
        Commit("bodies");
        Answer Since(string mesh) => game.Call("check", mesh, "camera=any", "since=HEAD");
        Assert.StartsWith("shoulder: nothing broken that wasn't before", Since("shoulder").Text);
        Assert.Equal(0, Since("shoulder").Code);

        game.Write("assets/shoulder.mesh", Body("", false));
        var (said, first) = (Since("shoulder"), Since("shoulder").Text.Split('\n')[0]);
        Assert.Matches("^shoulder: worse than before: 1 plane goes round a corner that didn't; 1 island is one now with what lies beside, up to [0-9]+ degrees apart; no other fault that wasn't before", first);
        Assert.Equal(1, said.Code);
        Assert.Contains("\nnow one island, lit as one", said.Text);
        Assert.Contains("\n~ chest is one island where its form is 2 planes", said.Text);

        game.Write("assets/sleeve.mesh", Sheet(true));
        Assert.StartsWith("sleeve: worse than before: in its clips the light runs over 1 plane where it didn't; no other fault that wasn't before", Since("sleeve").Text);
        Assert.Equal(1, Since("sleeve").Code);

        // What was so and is no worse is no news, and said apart, below.
        game.Write("assets/old.mesh", Body("", false).Replace("v 1 1 ", "v 1.001 1 ", StringComparison.Ordinal));
        said = Since("old");
        Assert.StartsWith("old: nothing broken that wasn't before", said.Text);
        Assert.Contains("\nso before, and no worse: 1 plane not one even tone", said.Text);
        Assert.Equal(0, said.Code);
        // Without since= the line names what follows it.
        Assert.StartsWith("old: broken in 1 place; 1 plane is not one even tone at rest, ", Check("old"));
    }

    // A plane that `check` said is several, parted as it said: no fault, unless one of the parts is worse off than the one was.
    [Theory]
    [InlineData("mended", "")]
    [InlineData("runs as before", "")]
    [InlineData("doubled", "")]
    [InlineData("uneven", "is not even at rest")]
    [InlineData("runs", "the light runs further in chest, ")]
    [InlineData("slit", "has a hole or slit at its border")]
    [InlineData("pieces", "it was asked for 2 planes")]
    [InlineData("lines", "it was asked for along other lines")]
    public void APartingThatCheckAskedForIsNoFault(string how, string wrong)
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        const string Hips = " { w Hips 1 }", Head = " { w Head 1 }";
        string Body(string edges, Func<int, string> weights, bool twice = false) => Roof(2f, edges, " plane=chest", " plane=chest", twice: twice, rig: Rig, weights: weights);
        string Pulled(int n) => n % 3 == 0 ? Head : Hips;
        game.Write("assets/chest.mesh", Body("", how == "runs as before" ? Pulled : _ => Hips));
        Commit("a chest");
        Assert.Contains("is one island where its form is 2 planes", Check("chest"));
        const string Across = "    sharp 3 4\n    sharp 4 5\n";
        game.Write("assets/chest.mesh", how switch
        {
            "runs" or "runs as before" => Body(Ridge, Pulled),
            "doubled" => Body("", _ => Hips, twice: true),
            "slit" => Body("", n => n % 4 >= 2 ? Head : Hips, twice: true),
            "uneven" => Body(Ridge, _ => Hips).Replace("v 1 -1 1 ", "v 1 3 1 ", StringComparison.Ordinal),
            "pieces" => Body(Ridge + Across, _ => Hips),
            "lines" => Body(Across, _ => Hips),
            _ => Body(Ridge, _ => Hips),
        });
        var said = game.Call("check", "chest", "camera=any", "since=HEAD");
        var ready = game.Call("ready", "chest").Text;
        if (wrong.Length == 0)
        {
            Assert.StartsWith("chest: nothing broken that wasn't before", said.Text);
            Assert.Contains("\nparted as asked: chest, now 2 planes, each even", said.Text);
            Assert.Equal(0, said.Code);
            Assert.DoesNotContain("NEW since", ready);
            return;
        }
        Assert.True(said.Text.Split('\n')[0].Contains("1 island fell apart", StringComparison.Ordinal), said.Text);
        Assert.Matches("\nfell apart, no longer lit as one: chest, now [24] islands: .*It was to be parted, but .*" + wrong, said.Text);
        Assert.Equal(1, said.Code);
        Assert.True(Regex.IsMatch(ready, "NEW since|(WORSE|worse) than in the last commit"), ready);
        if (how is "pieces" or "slit") Assert.Contains("light.parted: ", ready);
    }

    // One nobody asked for is told, and to be looked at; a fault only where it leaves the light worse or makes more pieces than there are planes.
    [Theory]
    [InlineData("mended", "")]
    [InlineData("runs", "the light runs further in")]
    [InlineData("pieces", "its form has 2 planes")]
    public void APartingNobodyAskedForIsToldAndNoFaultByItself(string how, string wrong)
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        string Body(string edges, bool pulled = false) => Roof(0.5f, edges, rig: Rig, weights: n => pulled && n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }");
        game.Write("assets/chest.mesh", Body(""));
        Commit("a chest");
        Assert.DoesNotContain("even tone", Check("chest"));
        game.Write("assets/chest.mesh", Body(how == "pieces" ? Ridge + "    sharp 3 4\n    sharp 4 5\n" : Ridge, how == "runs"));
        var said = game.Call("check", "chest", "camera=any", "since=HEAD");
        var ready = game.Call("ready", "chest").Text;
        Assert.Contains("light.parted: ", ready);
        var open = ready.Split("TO LOOK AT")[0];
        if (wrong.Length == 0)
        {
            Assert.StartsWith("chest: nothing broken that wasn't before", said.Text);
            Assert.Matches("\nparted: .*, now 2 planes, each even", said.Text);
            Assert.Equal(0, said.Code);
            Assert.DoesNotContain("light.parted", open);
            return;
        }
        Assert.Contains("1 island fell apart", said.Text.Split('\n')[0]);
        Assert.Matches("\nfell apart, no longer lit as one: .*" + wrong, said.Text);
        Assert.Equal(1, said.Code);
        Assert.Contains("light.parted: ", open);
    }

    // Its maker's word closes no plane that is newly off its light, also when it is committed on the maker's branch; the word of somebody who took the branch into their own does.
    [Fact]
    public void APlaneNewlyOffItsLightIsNotItsMakersToAccept()
    {
        game.Write("assets/roof.mesh", Roof(2f, Ridge));
        Commit("a roof");
        game.Git("checkout", "-q", "-b", "job");
        game.Write("assets/roof.mesh", Roof(2f));
        game.Write("assets/shed.mesh", Roof(2f));
        Answer Ready(string mesh, params string[] more) => game.Call("ready", [mesh, .. more]);
        string Open(string mesh) => Regex.Match(Ready(mesh).Text, "[0-9]+\\. (light\\.[a-z:0-9]+): .*").Groups[1].Value;
        const string Why = "why=The ridge is worn so round that it has no line";
        Assert.Contains("NEW since the last commit", Ready("roof").Text);
        var row = Open("roof");
        for (var i = 0; i < 2; i++)
        {
            var no = Ready("roof", "accept=" + row, "by=Ada", Why);
            Assert.True(no.Failed, no.Text);
            Assert.Contains("is not yours to accept", no.Text);
            Assert.Contains("do=\"sharp edges=1-4-7\"", no.Text);
            if (i == 0) Commit("worn");
        }
        // One the last commit doesn't know has nothing to be held against.
        game.Git("checkout", "-q", "-b", "review", "job~1");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "merge", "-q", "--no-ff", "-m", "Merge branch 'job'", "job");
        var yes = Ready("roof", "accept=" + row, "by=Eve", Why);
        Assert.False(yes.Failed, yes.Text);
        Assert.DoesNotContain("who made it", yes.Text);
        Assert.DoesNotContain(row + ": chest", Regex.Match(Ready("roof").Text, "OPEN[\\s\\S]*?ACCEPTED").Value);

        game.Write("assets/hut.mesh", Roof(2f));
        Assert.False(Ready("hut", "accept=" + Open("hut"), "by=Ada", Why).Failed);
        Assert.DoesNotContain("NEW since", Ready("hut").Text);

        // What was let stand, for somebody else to go through.
        var list = game.Call("ready", "accepted=light", "picture=false").Text;
        Assert.StartsWith("2 rows of planes off their light accepted, on 2 meshes, 1 by their maker; the worst first", list);
        Assert.Matches("roof " + row + ": up to [0-9]+ degrees, [0-9.]+ px\\. .*\n +\"The ridge is worn[^\n]*accepted by Eve on [0-9-]+\n +to take it back: ready roof back=" + row, list);
        Assert.Matches("by Ada on [0-9-]+, ITS MAKER\n +to take it back: ready hut back=", list);
        Assert.StartsWith("1 row of planes", game.Call("ready", "ro*", "accepted=light", "picture=false").Text);
        // What of a changed mesh still stands only another run knows.
        Assert.DoesNotContain("has changed since it", list);
        var roof = File.ReadAllText(Path.Combine(game.Root, "assets/roof.mesh"));
        game.Write("assets/roof.mesh", roof + "\n");
        list = game.Call("ready", "accepted=light", "picture=false").Text;
        Assert.Contains("\nroof or what it goes by has changed since it was asked: `ready roof` first", list);
        game.Write("assets/roof.mesh", roof);
        Assert.Contains("what Eve said of it is taken back. roof: NOT READY", game.Call("ready", "roof", "back=" + row).Text);
        Assert.StartsWith("1 row of planes", game.Call("ready", "accepted=light", "picture=false").Text);
        Assert.Contains("nobody said anything of", game.Call("ready", "roof", "back=" + row).Text);
    }

    [Fact]
    public void AWeldKeepsPlanesApartThatLookDifferentWaysAndTellsOfThoseThatDoNot()
    {
        game.Write("assets/bent.mesh", Roof(2f, twice: true));
        var said = game.Call("edit", "bent", "do=weld all", "picture=false").Text;
        Assert.Contains("made sharp there, they stay apart", said);
        Assert.DoesNotContain("even tone", Check("bent"));
        game.Write("assets/flat.mesh", Roof(0.05f, twice: true));
        said = game.Call("edit", "flat", "do=weld all", "picture=false").Text;
        Assert.Contains("one island now, lit as one", said);
        Assert.Contains("sharp edges=1-4-7", said);
    }

    [Fact]
    public void EdgesAreWrittenAsLinesAndReadBack()
    {
        var edges = new[] { (4, 1), (4, 7), (9, 8), (8, 10), (8, 11) };
        var text = EdgeLines.Write(edges);
        Assert.StartsWith("1-4-7,", text);
        Assert.Equal(edges.Select(e => (Math.Min(e.Item1, e.Item2), Math.Max(e.Item1, e.Item2))).Order(), EdgeLines.Parse(text).Select(e => (Math.Min(e.A, e.B), Math.Max(e.A, e.B))).Order());
        game.Write("assets/roof.mesh", Roof(2f));
        Assert.Contains("no face has an edge from 0 to 8", game.Call("edit", "roof", "do=sharp edges=0-8", "picture=false").Text);
        game.Call("edit", "roof", "do=sharp edges=1-4-7", "picture=false");
        Assert.Contains("2 edges no longer sharp", game.Call("edit", "roof", "do=soften edges=1-4-7", "picture=false").Text);
    }

    // Two sheets at one place, back to back, each an island of its own: with a face gone elsewhere they are still the two they were.
    [Fact]
    public void FacesThatLieOnEachOtherStayTheIslandsTheyWere()
    {
        static MeshFile Sheets(string more) => MeshFile.Parse("version 1\nisland_normals 1\nvertices {\n" + string.Concat(Enumerable.Repeat("    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n", 2)) + "    v 5 0 0\n    v 6 0 0\n    v 6 1 0\n    v 5 1 0\n}\nfaces {\n    f 0 1 2 3 gradient=red\n    f 7 6 5 4 gradient=red\n" + more + "}\n", "test.mesh");
        var change = new IslandChange(Sheets("    f 8 9 10 11 gradient=red\n"), Sheets("    f 8 9 10 gradient=red\n    f 8 10 11 gradient=red\n"));
        Assert.Empty(change.Parted);
        Assert.Empty(change.Joined);
    }

    [PictureFact]
    public void ThePictureIsLoudWhereItLeaksAndGreyWhereNot()
    {
        game.Write("assets/roof.mesh", Roof(2f, Ridge));
        Assert.Equal(0, Loud(game.Picture("look", "roof", "leaks=true", "view=top", "size=300")));
        game.Write("assets/roof.mesh", Roof(2f));
        Assert.True(Loud(game.Picture("look", "roof", "leaks=true", "view=top", "size=300")) > 3000);
        // A line that stops is drawn, where nothing else is off.
        game.Write("assets/roof.mesh", Roof(0.2f, "    sharp 1 4\n"));
        Assert.True(Loud(game.Picture("look", "roof", "leaks=true", "view=top", "size=300")) is > 50 and < 3000);

        static int Loud(Image<Rgba32> image)
        {
            var n = 0;
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                    if (image[x, y] is var p && Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B)) > 60) n++;
            return n;
        }
    }

    // Every step a check tells, in one call.
    private string[] Together(string mesh, string said)
    {
        string[] steps = [.. Regex.Matches(said, "edit " + mesh + " do=\"([^\"]+)\"").Select(m => m.Groups[1].Value)];
        Assert.NotEmpty(steps);
        var done = game.Call("edit", [mesh, "picture=false", .. steps.Select(s => "do=" + s)]);
        Assert.False(done.Failed, done.Text);
        return steps;
    }

    [Fact]
    public void Steps_told_together_are_done_together()
    {
        // Two roofs of one plane, each a leak of its own: the parts of both need names, and not the same ones.
        var one = Roof(2f, left: " plane=roof", right: " plane=roof");
        var points = Regex.Replace(string.Concat(Regex.Matches(one, @"    v [^\n]+\n")), @"v (\S+)", m => FormattableString.Invariant($"v {float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 5f}"));
        var faces = Regex.Replace(string.Concat(Regex.Matches(one, @"    f [^\n]+\n")), @"(?<= )\d+(?= )", m => $"{int.Parse(m.Value) + 9}");
        game.Write("assets/roofs.mesh", one.Replace("}\nfaces", points + "}\nfaces", StringComparison.Ordinal).TrimEnd()[..^1] + faces + "}\n");
        var said = Check("roofs", "all=true");
        Assert.Contains("these steps are tried together", said);
        var names = Together("roofs", said).SelectMany(s => Regex.Matches(s, @"to=(\S+)").Select(m => m.Groups[1].Value)).ToArray();
        Assert.True(names.Length >= 2, said);
        Assert.Equal(names.Length, names.Distinct().Count());
        Assert.DoesNotContain("\n~ ", Check("roofs", "all=true"));
    }

    // Of a step that parts an island and touches no other it is known what it does alone: told by that it goes with the others or not, as if each were done on all before it.
    [Fact]
    public void What_a_step_does_alone_says_whether_it_goes_with_the_others()
    {
        var one = Roof(2f, left: " plane=roof", right: " plane=roof");
        var points = Regex.Replace(string.Concat(Regex.Matches(one, @"    v [^\n]+\n")), @"v (\S+)", m => FormattableString.Invariant($"v {float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 5f}"));
        var faces = Regex.Replace(string.Concat(Regex.Matches(one, @"    f [^\n]+\n")), @"(?<= )\d+(?= )", m => $"{int.Parse(m.Value) + 9}");
        game.Write("assets/pair.mesh", one.Replace("}\nfaces", points + "}\nfaces", StringComparison.Ordinal).TrimEnd()[..^1] + faces + "}\n");
        var mend = new LeakMend(game.Studio.Model("pair", game.Root).Source);
        var steps = Together("pair", Check("pair", "all=true"));
        LeakRows.Together.Alone[] alone = [.. steps.Select(s => Enumerable.Range(0, mend.Leaks.Count).Select(i => LeakRows.Together.Of(mend, s, i)).First(a => a is { Island: >= 0 })!)];
        Assert.Equal(alone.Length, alone.Select(a => a.Island).Distinct().Count());
        var (done, known) = (new LeakRows.Together(mend), new LeakRows.Together(mend));
        for (var i = 0; i < steps.Length; i++) Assert.Equal(done.Takes(steps[i]), known.Takes(steps[i], known: alone[i]));
        // One of another kind after them is held against all of them.
        const string whole = "plane faces:0-99 to=other";
        Assert.Equal(done.Takes(whole), known.Takes(whole));
        Assert.Equal(done.Count, known.Count);
        Assert.Equal(done.Names, known.Names);
    }

    // An uneven plane at rest and one that folds, of one name: the border at the fold mends nothing at rest, and both steps in one call do what
    // each says, with names of their own.
    [Theory]
    [InlineData(2f)]
    [InlineData(0.01f)]
    public void AStepAtRestAndABorderAtAFoldAreDoneTogether(float larger)
    {
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 120\n}\n");
        var bent = Roof(2f, left: " plane=wing", right: " plane=wing", weights: _ => " { w Hips 1 }");
        var flat = Roof(0f, left: " plane=wing", right: " plane=wing", rig: Rig, weights: n => (n % 3) switch { 0 => " { w Head 1 }", 1 => " { w Hips 0.5; w Head 0.5 }", _ => " { w Hips 1 }" });
        var points = Regex.Replace(string.Concat(Regex.Matches(bent, @"    v [^\n]+\n")), @"v (\S+)", m => FormattableString.Invariant($"v {float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * (1f + larger) + 8f}"));
        var faces = Regex.Replace(string.Concat(Regex.Matches(bent, @"    f [^\n]+\n")), @"(?<= )\d+(?= )", m => $"{int.Parse(m.Value) + 9}");
        game.Write("assets/both.mesh", flat.Replace("}\nfaces", points + "}\nfaces", StringComparison.Ordinal).TrimEnd()[..^1] + faces + "}\n");
        Config(AsOne);
        var said = Check("both", "all=true");
        Assert.Contains("a border at the fold", said);
        Assert.Contains("to part it", said);
        Assert.Contains("these steps are tried together", said);
        var ready = Regex.Matches(game.Call("ready", "both").Text, "edit both do=\"[^\"\n]*").SelectMany(m => Regex.Matches(m.Value, @"to=(\S+)").Select(t => t.Groups[1].Value)).ToArray();
        Assert.True(ready.Length >= 2 && ready.Distinct().Count() == ready.Length, string.Join(' ', ready));
        var names = Together("both", said).SelectMany(s => Regex.Matches(s, @"to=(\S+)").Select(m => m.Groups[1].Value)).ToArray();
        Assert.True(names.Length >= 2, said);
        Assert.Equal(names.Length, names.Distinct().Count());
        Assert.DoesNotContain("\n~ ", Check("both", "all=true"));
    }

    // Each step alone is good, but this one makes one plane again of what the border at the fold has parted: it is held back.
    [Fact]
    public void AStepThatUndoesABorderAtAFoldIsHeldBack()
    {
        var mesh = Roof(0f, left: " plane=wing", right: " plane=wing", rig: Rig, weights: n => n % 3 == 0 ? " { w Head 1 }" : " { w Hips 1 }");
        game.Write("assets/wing.mesh", mesh);
        var mend = new LeakMend(game.Studio.Model("wing", game.Root).Source);
        // Half of it looks forward there, half up.
        var posed = Enumerable.Range(0, 4).ToDictionary(f => f, f => f % 2 == 0 ? Vector3.UnitZ : Vector3.UnitY * 1.1f);
        Assert.True(LeakMend.OffPosed(posed.Values) > 1f);
        var others = new LeakRows.Together(mend);
        Assert.True(others.Takes("plane faces:0,2 to=wing_2", posed, 2f));
        Assert.False(others.Takes("plane faces:0-3 to=wing_3"));
        Assert.Equal(1, others.Count);
        Assert.True(others.Takes("plane faces:0 to=wing_3"));
    }

    [Fact]
    public void No_step_leaves_a_hairline()
    {
        // A rim 3 cm wide whose lower edge goes 3 mm down: even by itself, that edge would be a dark line along it.
        var text = new StringBuilder("version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {\n");
        for (var k = 0; k < 5; k++) text.Append(FormattableString.Invariant($"    v {k * 0.25f} 1 0\n    v {k * 0.25f} 1 0.03\n    v {k * 0.25f} 0.997 0.03\n"));
        text.Append("    v 2 0 0\n    v 3 0 0\n    v 3 2 0\n    v 2 2 0\n}\nfaces part=rim {\n");
        for (var k = 0; k < 4; k++)
            for (var r = 0; r < 2; r++) text.Append($"    f {k * 3 + r} {k * 3 + r + 1} {k * 3 + r + 4} {k * 3 + r + 3} gradient=green plane=rim\n");
        game.Write("assets/rim.mesh", text.Append("    f 15 16 17 18 gradient=green plane=wall\n}\n").ToString());
        var said = Check("rim", "all=true");
        Assert.Contains("mm wide, a line of another tone", said);
        Assert.DoesNotContain("to part it", said);
    }

    [Fact]
    public void No_step_leaves_a_border_in_steps()
    {
        // A flat top with a rim like a saw's and a slope round it: no straight line goes round, and along whole faces it would be teeth.
        const int Round = 32;
        var text = new StringBuilder("version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {\n    v 0 1 0\n");
        foreach (var ring in new[] { 0, 1 })
            for (var k = 0; k < Round; k++)
            {
                var ((sin, cos), far) = (MathF.SinCos(k * MathF.Tau / Round), ring == 1 ? 1f : k % 2 == 0 ? 0.5f : 0.65f);
                text.Append(FormattableString.Invariant($"    v {sin * far:0.####} {1 - ring} {cos * far:0.####}\n"));
            }
        text.Append("}\nfaces part=top {\n");
        for (var k = 0; k < Round; k++)
        {
            var next = (k + 1) % Round;
            text.Append($"    f 0 {1 + k} {1 + next} gradient=green plane=top\n    f {1 + k} {1 + Round + k} {1 + Round + next} {1 + next} gradient=green plane=top\n");
        }
        game.Write("assets/saw.mesh", text.Append("}\n").ToString());
        var said = Check("saw", "all=true");
        Assert.Contains("whole faces part it only in steps", said);
        // Nothing was asked for, so `check since=` excuses no parting there.
        var mend = new LeakMend(game.Studio.Model("saw", game.Root).Source);
        Assert.Equal("", mend.Step(LeakKind.Bent, mend.Leaks.Of[0]));
        Assert.NotEqual("", mend.Why);
        Assert.Null(mend.Made);
        Assert.DoesNotContain("to part it", said);
    }

    // Sought side by side they say what each says sought when it is told, the names one after the other.
    [Fact]
    public void Steps_sought_at_once_are_those_sought_one_by_one()
    {
        foreach (var name in new[] { "at_once", "by_one" }) game.Write($"assets/{name}.mesh", Arch(3).Replace("gradient=green", "gradient=green plane=arch"));
        string[] Told(string name, bool ahead)
        {
            var rows = new LeakRows(game.Studio.Model(name, game.Root), []);
            var found = rows.Find([]);
            if (ahead) rows.Ahead(found);
            return [.. found.Select(l => rows.Describe(l).Replace(name, "it"))];
        }
        var told = Told("at_once", true);
        Assert.Equal(3, told.Length);
        Assert.Equal(Told("by_one", false), told);
        var names = told.SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t, " to=([^ ;\"]+)").Select(m => m.Groups[1].Value)).ToArray();
        Assert.True(names.Length >= 3);
        Assert.Equal(names.Length, names.Distinct().Count());
    }

    [Fact]
    public void A_name_given_already_is_the_next_one_free()
    {
        game.Write("assets/names.mesh", Arch());
        var mend = new LeakMend(game.Studio.Model("names", game.Root).Source);
        const string Step = "plane faces:1 to=vest_2; plane faces:2 to=vest_3";
        Assert.Equal(Step, LeakRows.Renamed(mend, Step, ["vest_4"]));
        Assert.Equal("plane faces:1 to=vest_3; plane faces:2 to=vest_4", LeakRows.Renamed(mend, Step, ["vest_2"]));
        Assert.Equal("plane faces:1 to=vest_2; plane faces:2 to=vest_4", LeakRows.Renamed(mend, Step, ["vest_3"]));
        Assert.Null(LeakRows.Renamed(mend, "plane plane:vest x>0 to=vest_l", ["vest_l"]));
    }
}
