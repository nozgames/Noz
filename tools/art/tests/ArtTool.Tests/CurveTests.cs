//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The curves of a clip on a figure of boxes: a blow that goes through the body one joint after the other and one with all at once, a turn that stops
//  dead, the arm that is meant, bodies without the joints, and the call's picture and words.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class CurveTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public CurveTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/thrower.mesh"))) return;
        string[] names = ["one", "all", "dead", "both"];
        var figure = MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"thrower/{n}.anim\"\n")));
        game.Write("assets/thrower.mesh", figure);
        game.Write("assets/clawed.mesh", figure.Replace("LeftHand", "ClawL", StringComparison.Ordinal).Replace("RightHand", "ClawR", StringComparison.Ordinal));
        void Clip(string name, params (string, string)[] bones) => game.Write($"assets/thrower/{name}.anim", MotionTests.Clip("fps=30 end=40", bones).Replace("bone Hips", "markers {\n    marker hit 24\n}\nbone Hips", StringComparison.Ordinal));
        // Each eased over ten frames, from its own on.
        static string Turn(int from, float far) => string.Join("; ", Enumerable.Range(0, 41).Select(f => Math.Clamp((f - from) / 10f, 0f, 1f) is var t ? FormattableString.Invariant($"r {f} 0 {far * t * t * (3f - 2f * t):0.###} 0") : ""));
        static string Raise(int from, float far) => string.Join("; ", Enumerable.Range(0, 41).Select(f => Math.Clamp((f - from) / 10f, 0f, 1f) is var t ? FormattableString.Invariant($"r {f} {far * t * t * (3f - 2f * t):0.###} 0 0") : ""));
        Clip("one", ("Hips", Turn(3, 60)), ("Spine2", Turn(9, 60)), ("RightArm", Raise(15, -110)), ("RightForeArm", Raise(18, -60)), ("RightHand", Raise(20, -50)));
        Clip("all", ("Hips", Turn(10, 60)), ("Spine2", Turn(10, 60)), ("RightArm", Raise(10, -110)), ("RightForeArm", Raise(10, -60)), ("RightHand", Raise(10, -50)));
        Clip("dead", ("Hips", "r 0 0 0 0"), ("RightArm", "r 0 0 0 0; r 10 0 0 0; r 16 -120 0 0; r 40 -120 0 0"));
        Clip("both", ("Hips", "r 0 0 0 0"), ("LeftArm", Raise(10, -40)), ("RightArm", Raise(10, -90)));
    }

    private ClipCurves Of(string clip, string side = "", string mesh = "thrower") => ClipCurves.Of(Motion.Of(_game.Studio, _game.Studio.Model(mesh, _game.Root), clip, new Args([], _game.Root)), side);

    [Fact]
    public void A_blow_that_goes_through_the_body_has_its_peaks_one_after_the_other()
    {
        var curves = Of("one");
        Assert.Equal(ClipCurves.Parts, curves.Rows.Select(r => r.Name));
        Assert.InRange(curves["hips"]!.Peak, 7f, 9f);
        Assert.True(curves["chest"]!.Peak > curves["hips"]!.Peak);
        Assert.True(curves["tip"]!.Peak > curves["chest"]!.Peak + 3f);
        Assert.Equal("hips", curves.Order[0][0].Name);
        Assert.StartsWith("fastest: hips 8, ", curves.Says);
        Assert.Equal(60f, curves["hips"]!.Angle[^1], 0);
        Assert.Equal("right", curves.Side);
        // Forty frames of it and the first.
        Assert.All(curves.Rows, r => Assert.Equal((41, 41), (r.Angle.Length, r.Speed.Length)));
    }

    [Fact]
    public void One_that_has_all_at_once_is_said_to()
    {
        var curves = Of("all");
        Assert.True(curves.Order.Max(o => o.Length) >= 3, curves.Says);
        Assert.Contains("of them in one frame", curves.Says);
    }

    [Fact]
    public void A_dead_stop_and_a_start_at_once_are_corners_and_an_eased_turn_has_none()
    {
        var corners = Of("dead")["shoulder"]!.Corners;
        Assert.Equal([10, 16], corners.Select(c => c.Frame));
        Assert.Equal(["starts at once", "stops dead"], corners.Select(c => c.What));
        Assert.Empty(Of("one")["hips"]!.Corners);
        Assert.False(Of("dead")["hips"]!.Moves);
    }

    [Fact]
    public void The_faster_arm_is_taken_unless_one_is_named()
    {
        Assert.Equal("right", Of("both").Side);
        Assert.Equal("left", Of("both", "left").Side);
        Assert.InRange(Of("both", "left")["shoulder"]!.Angle[^1], 38f, 42f);
    }

    [Fact]
    public void What_a_body_has_no_joint_for_is_named()
    {
        var curves = Of("one", mesh: "clawed");
        Assert.Equal(["hips", "chest", "shoulder"], curves.Rows.Select(r => r.Name));
        Assert.Equal(["collar", "elbow", "wrist", "tip"], curves.Missing.Select(m => m.Part));
        Assert.Contains("not known: elbow, wrist, tip", _game.Call("look", "clawed", "clip=one", "curves=true").Text);
    }

    [Fact]
    public void A_corner_says_what_the_joint_does_on_both_sides()
    {
        Assert.Contains("shoulder 10: still, then rising 600 deg/s", Of("dead").Bends(f => $"{f:0}"));
        Assert.Contains("shoulder 16: rising 600 deg/s, then still", Of("dead").Bends(f => $"{f:0}"));
    }

    [Fact]
    public void It_says_how_fast_the_hand_still_is_where_it_hits()
    {
        var curves = Of("dead");            // still since 16, the marker at 24
        Assert.Equal(("hit", 24f), curves.Hit);
        Assert.Equal(0f, curves.Left("wrist", 24f)!.Value, 2);
        Assert.InRange(curves.Left("wrist", 14f)!.Value, 0.9f, 1f);
        Assert.Null(curves.Left("hips", 24f));
        Assert.StartsWith("at hit 24: wrist 0 %, tip 0 %", curves.Lands(f => $"{f:0}"));
    }

    [Fact]
    public void Every_part_has_its_turning_and_its_going_and_the_shoulder_both_its_ways()
    {
        var curves = Of("one");
        Assert.All(curves.Rows, r => Assert.Equal((41, 41), (r.Turning.Length, r.Going.Length)));
        Assert.Equal(curves["hips"]!.Fastest, curves["hips"]!.Turns.Fast);
        Assert.Equal(curves["wrist"]!.Fastest, curves["wrist"]!.Goes.Fast);
        string[] ways = [curves["shoulder"]!.Kind, curves.Extra.Single(e => e.Name == "shoulder").Kind];
        Assert.Contains(ways, k => k.StartsWith("raised", StringComparison.Ordinal));
        Assert.Contains(ways, k => k.StartsWith("across", StringComparison.Ordinal));
    }

    [Fact]
    public void A_films_sheet_stands_at_the_frame_the_curves_call_the_wrists_fastest()
    {
        var curves = Of("one");
        Assert.InRange(ClipCurves.Fastest(curves.Motion, 0f, curves.Motion.Course.Length) * curves.Fps - curves["wrist"]!.Peak, -0.6f, 0.6f);
    }

    [Fact]
    public void A_second_clip_has_the_axis_frames_and_its_own_in_brackets()
    {
        var text = _game.Call("look", "thrower", "clip=one", "with=all", "meet=20,10", "curves=true").Text;
        Assert.Contains("met at 20, its own 10", text);
        Assert.Matches(@"fastest: .*\d+ \(\d+\)", text);
        Assert.Contains("peaks, turning and going | all:", text);
    }

    [Fact]
    public void Look_has_a_picture_the_order_and_the_numbers_when_asked()
    {
        var answer = _game.Call("look", "thrower", "clip=one", "curves=true");
        Assert.False(answer.Failed, answer.Text);
        Assert.True(File.Exists(Assert.Single(answer.Pictures)));
        Assert.Contains("markers hit 24", answer.Text);
        Assert.DoesNotContain("\n20 | ", answer.Text);
        Assert.Contains("\n20 | ", _game.Call("look", "thrower", "clip=one", "curves=rows").Text);
        Assert.Contains("needs a `clip`", _game.Call("look", "thrower", "curves=true").Text);
        Assert.Contains("belongs to `curves`", _game.Call("look", "thrower", "clip=one", "side=left").Text);
    }
}
