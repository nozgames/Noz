//
//  What `check` says of a body that weighs nothing (ClipFaults.Weight.cs): a figure of boxes that jumps along the arc of a
//  thrown thing and one that is snatched down, that hangs in the air on two arcs, that turns over about its feet and
//  about its middle, that stands on a foot it isn't over. All of it is advice.
//

using System.Numerics;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class WeightlessTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;
    private const int End = 60, Off = 15;

    public WeightlessTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/hopper.mesh"))) return;
        string[] names = ["hop", "hop_gives", "snatched", "twice", "about_feet", "about_middle", "leans", "over_it", "hovers"];
        game.Write("assets/hopper.mesh", MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"hopper/{n}.anim\"\n"))));
        void Clip(string name, Func<int, (Vector3 Go, Vector3 Turn)> hips, params (string, string)[] more) => game.Write($"assets/hopper/{name}.anim", MotionTests.Clip($"fps=30 end={End}",
            [("Hips", string.Join("; ", Enumerable.Range(0, End + 1).Select(f => { var (go, turn) = hips(f); return FormattableString.Invariant($"t {f} {go.X:0.####} {go.Y:0.####} {go.Z:0.####}; r {f} {turn.X:0.###} {turn.Y:0.###} {turn.Z:0.###}"); }))), .. more]));
        static Vector3 Up(float y) => new(0f, y, 0f);
        // So high in the middle of so many frames in the air, on one arc.
        static float Arc(int f, float high, int frames) => (f - Off) / (float)frames is > 0f and < 1f and var t ? 4f * high * t * (1f - t) : 0f;
        // 0.45 m takes 0.61 s.
        Clip("hop", f => (Up(Arc(f, 0.45f, 18)), default));
        Clip("snatched", f => (Up(Arc(f, 0.45f, 8)), default));
        Clip("twice", f => (Up(f < Off + 12 ? MathF.Min(Arc(f, 0.6f, 20), 0.45f) : f < Off + 30 ? 0.45f + 0.5f * MathF.Sin((f - Off - 12) / 18f * 2f * MathF.PI) * (f < Off + 21 ? 1f : 0.5f) : f < Off + 36 ? 0.45f * (Off + 36 - f) / 6f : 0f), default));
        // The knees give after he is down: thigh and shin fold, the hips sink with them.
        static float Sink(int f) => f is > Off + 18 and < Off + 38 ? MathF.Sin((f - Off - 18) / 20f * MathF.PI) : 0f;
        static string Bend(float much) => string.Join("; ", Enumerable.Range(0, End + 1).Select(f => FormattableString.Invariant($"r {f} {much * Sink(f):0.###} 0 0")));
        Clip("hop_gives", f => (Up(Arc(f, 0.45f, 18) - 0.9f * (1f - MathF.Cos(40f * Sink(f) * MathF.PI / 180f))), default),
            ("LeftUpLeg", Bend(-40f)), ("RightUpLeg", Bend(-40f)), ("LeftLeg", Bend(80f)), ("RightLeg", Bend(80f)), ("LeftFoot", Bend(-40f)), ("RightFoot", Bend(-40f)));
        // Over once forward in 24 frames, about a place that lies under the hips or over them.
        static (Vector3, Vector3) Over(int f, float place)
        {
            var angle = 360f * Math.Clamp((f - Off - 1) / 22f, 0f, 1f);
            var arm = Vector3.Transform(new Vector3(0f, -place, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle * MathF.PI / 180f));
            return (Up(Arc(f, 1.6f, 24)) + new Vector3(0f, place, 0f) + arm, new Vector3((angle + 180f) % 360f - 180f, 0f, 0f));
        }
        Clip("about_feet", f => Over(f, -0.6f));
        Clip("about_middle", f => Over(f, 0.1f));
        // On the left foot with all of him 25 degrees aside, or straight over it, the right leg drawn up.
        static (Vector3, Vector3) Lean(int f, float degrees)
        {
            var angle = -degrees * Math.Clamp((f - 5) / 10f, 0f, 1f);
            var foot = new Vector3(0.1f, -1f, 0f);
            return (foot - Vector3.Transform(foot, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle * MathF.PI / 180f)), new Vector3(0f, 0f, angle));
        }
        const string up = "r 0 0 0 0; r 5 0 0 0; r 15 -60 0 0; r 60 -60 0 0", down = "r 0 0 0 0; r 5 0 0 0; r 15 80 0 0; r 60 80 0 0";
        Clip("leans", f => Lean(f, 25f), ("RightUpLeg", up), ("RightLeg", down));
        Clip("over_it", f => Lean(f, -5f), ("RightUpLeg", up), ("RightLeg", down));
        // Legs drawn up and nothing else: the game takes him up.
        Clip("hovers", _ => default, ("LeftUpLeg", up), ("LeftLeg", down), ("RightUpLeg", up), ("RightLeg", down));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a hopper");
    }

    private string[] Told(string clip) => [.. All(clip).Where(d => d.Told).Select(d => d.Kind)];
    private Dull[] All(string clip) => [.. ClipFaults.Dulls(_game.Studio.Game, Motion.Of(_game.Studio, _game.Studio.Model("hopper", _game.Root), clip, new Args([], _game.Root)))!.Where(d => d.Kind is "fall" or "arc" or "about" or "over" or "landing")];

    [Fact]
    public void A_jump_on_one_arc_falls_as_things_fall_and_stiff_legs_under_it_are_told()
    {
        Assert.Equal(["landing"], Told("hop"));
        Assert.InRange(All("hop").First(d => d.Kind == "fall").Value, 0.8f, 1.3f);
        Assert.Empty(Told("hop_gives"));
    }

    [Fact]
    public void One_that_is_snatched_down_is_told_with_the_time_it_takes()
    {
        Assert.Contains("fall", Told("snatched"));
        var text = _game.Call("check", ["hopper:snatched", "through=false"]);
        Assert.Contains("where it takes 0.6", text.Text);
        Assert.Contains("times as hard as things fall", text.Text);
        // The step it names mends it.
        var step = All("snatched").First(d => d.Kind == "fall").Mend;
        Assert.StartsWith("marker up=", step);
        var mended = _game.Call("clip", "hopper:snatched_mended", "from=snatched", "do=" + step, "picture=false");
        Assert.False(mended.Failed, mended.Text);
        Assert.DoesNotContain("fall", Told("snatched_mended"));
    }

    [Fact]
    public void A_second_push_in_the_air_leaves_the_arc() => Assert.Contains("arc", Told("twice"));

    [Fact]
    public void What_turns_over_in_the_air_does_it_about_its_middle()
    {
        Assert.Contains("about", Told("about_feet"));
        Assert.DoesNotContain("about", Told("about_middle"));
        Assert.InRange(All("about_feet").First(d => d.Kind == "about").Value, 0.3f, 0.55f);
    }

    [Fact]
    public void Who_stands_on_one_foot_is_over_it()
    {
        Assert.Contains("over", Told("leans"));
        Assert.DoesNotContain("over", Told("over_it"));
    }

    [Fact]
    public void What_the_game_adds_is_not_known_and_no_fault()
    {
        Assert.Empty(Told("hovers"));
        Assert.Contains("the clip leaves going up and down to the game", _game.Call("check", ["hopper:hovers", "through=false"]).Text);
    }
}
