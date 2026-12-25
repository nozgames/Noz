//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether a mesh's planes are one even tone each: what is found, what the step that is told does, what a weld and
//  `check since=` say, what the picture shows.
//

using System.Text;
using System.Text.RegularExpressions;
using NoZ.Art;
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
    internal static string Roof(float fold, string edges = "", string left = "", string right = "", string more = "", bool twice = false, string rig = "", Func<int, string>? weights = null)
    {
        var text = new StringBuilder($"version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\n{rig}vertices {{\n");
        var n = 0;
        foreach (var z in new[] { 1f, 0f, -1f })
            foreach (var x in twice ? new[] { -1f, 0f, 0f, 1f } : [-1f, 0f, 1f])
                text.Append(FormattableString.Invariant($"    v {x} {(x == 0f ? 1f : 1f - fold)} {z}{weights?.Invoke(n++) ?? ""}\n"));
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

    [Fact]
    public void SinceTellsIslandsThatBecameOneOrFellApart()
    {
        game.Write("assets/roof.mesh", Roof(0.05f, Ridge));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a roof");
        Assert.DoesNotContain("island", Check("roof", "since=HEAD"));
        game.Write("assets/roof.mesh", Roof(0.05f, Ridge + "    sharp 3 4\n"));
        Assert.Contains("fell apart, no longer lit as one", Check("roof", "since=HEAD"));
        game.Write("assets/roof.mesh", Roof(0.05f));
        var said = Check("roof", "since=HEAD");
        Assert.Contains("now one island, lit as one", said);
        Assert.Contains("through 2 edges at 0,1,0", said);
        Assert.Equal("sharp edges=1-4-7", Mended("roof", said));
        Assert.DoesNotContain("island", Check("roof", "since=HEAD"));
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
}
