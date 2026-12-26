//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip that leaves its spot: said in numbers, a fault where it does not say it means to, and `in_place`
//  puts the body back. On the doll of boxes, whose hips and feet rest over the origin.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class ClipSpotTests : IDisposable
{
    private const string Nod = "r 0 0 0 0; r 15 15 0 0; r 30 0 0 0";
    private readonly TestGame _game = new();

    public ClipSpotTests()
    {
        string[] names = ["here", "beside", "lunge", "bow", "round", "off"];
        _game.Write("assets/doll.mesh", MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"doll/{n}.anim\"\n"))));
        void Clip(string name, string header, string hips, string more = Nod) => _game.Write($"assets/doll/{name}.anim", MotionTests.Clip(header, ("Hips", hips), ("Head", more)));
        Clip("here", "fps=30 end=30", "t 0 0 0 0; t 15 0 0 0.05; t 30 0 0 0");
        // All of it a metre ahead and a little to his left.
        Clip("beside", "fps=30 end=30", "t 0 0.3 0 1; t 30 0.3 0 1");
        Clip("lunge", "fps=30 end=30", "t 0 0 0 0; t 12 0 0 0.9; t 20 0 0 0.9; t 30 0 0 0.6");
        // The hips far back over feet that stay.
        Clip("bow", "fps=30 end=30", "t 0 0 0 0; t 15 0 0 -0.5; t 30 0 0 0");
        _game.Write("assets/doll/bow.anim", File.ReadAllText(Path.Combine(_game.Root, "assets/doll/bow.anim")) + "bone LeftUpLeg {\n    t 0 0 0 0\n    t 15 0 0 0.5\n    t 30 0 0 0\n}\nbone RightUpLeg {\n    t 0 0 0 0\n    t 15 0 0 0.5\n    t 30 0 0 0\n}\n");
        Clip("round", "fps=30 end=30 loop=#true", "t 0 0 0 0; t 30 0 0 1.5");
        Clip("off", "fps=30 end=30 loop=#true", "t 0 0 0 0.8; t 30 0 0 0.8");
    }

    public void Dispose() => _game.Dispose();

    private Motion Motion(string clip) => NoZ.Art.Motion.Of(_game.Studio, _game.Studio.Model("doll", _game.Root), clip, new Args([], _game.Root));
    private string Check(string clip) => _game.Call("check", $"doll:{clip}", "through=false").Text;

    [Fact]
    public void How_far_off_it_is_said_for_hips_and_feet()
    {
        Assert.Contains("keeps to his spot: the hips 5 cm off it at most, the middle between the feet 5", Look.Describe(Motion("here")));
        var lunge = Look.Describe(Motion("lunge"));
        Assert.Contains("the hips 0 cm at the start, 90 at the farthest (90 ahead, frame 12), 60 at the end", lunge);
        Assert.Contains("the middle between the feet 0 cm at the start, 90 at the farthest (90 ahead, frame 12), 60 at the end", lunge);
        Assert.Contains("(100 ahead, 30 to the left, frame 0)", Check("beside"));
    }

    [Fact]
    public void Only_the_whole_body_off_it_unsaid_is_a_fault()
    {
        bool Fault(string clip) => ClipFaults.Find(_game.Studio.Game, Motion(clip)).Exists(f => f.Kind == "spot");
        Assert.True(Fault("beside"));
        Assert.True(Fault("lunge"));
        Assert.True(Fault("off"));
        Assert.False(Fault("here"));
        Assert.False(Fault("bow"));                     // his feet are there still
        Assert.False(Fault("round"));                   // a loop that goes on every round
        Assert.Contains("mended by `in_place`", Check("beside"));
    }

    [Fact]
    public void A_game_says_which_are_meant_to_go_and_how_far()
    {
        try
        {
            _game.Write("art.cfg", "[motion doll:lunge]\nspot = travels\n[motion doll:beside]\nspot = 120\n[motion doll:off]\nspot = 60\n");
            Assert.DoesNotContain("the whole body is", Check("lunge"));
            Assert.Contains("off his spot: the hips", Check("lunge"));
            Assert.DoesNotContain("the whole body is", Check("beside"));
            Assert.Contains("the whole body is 80 cm off its spot", Check("off"));
        }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
    }

    [Fact]
    public void In_place_puts_the_body_over_it_and_says_by_how_much()
    {
        string InPlace(string clip) => _game.Call("clip", $"doll:{clip}", "do=in_place", "picture=false").Text;
        Assert.Contains("put back over its spot, by 104 cm", InPlace("beside"));
        Assert.InRange(new ClipSpot(Motion("beside")).At(0), 0f, 0.002f);
        Assert.Contains("put back over its spot, by 80 cm", InPlace("off"));
        // Out and half the way back: the steady part goes, and what is left is told.
        var lunge = InPlace("lunge");
        Assert.Contains("what it went, 0.60 m", lunge);
        Assert.Contains("between them he still leaves it", lunge);
        Assert.DoesNotContain("put back", lunge);
    }
}
