//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clip's steps against dull motion: on a clip as somebody types one, every joint with the same easing from
//  one pose to the next and quite still after it.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class LivelyTests : IDisposable
{
    private readonly TestGame _game = new();

    // From frame 12 to 24, then held.
    private static string Eased(string to, string from = "0 0 0")
    {
        var (a, b) = (from.Split(' ').Select(float.Parse).ToArray(), to.Split(' ').Select(float.Parse).ToArray());
        return string.Join("; ", Enumerable.Range(0, 61).Select(f =>
        {
            var t = Math.Clamp((f - 12) / 12f, 0f, 1f);
            t = t * t * (3f - 2f * t);
            return FormattableString.Invariant($"r {f} {a[0] + (b[0] - a[0]) * t:0.###} {a[1] + (b[1] - a[1]) * t:0.###} {a[2] + (b[2] - a[2]) * t:0.###}");
        }));
    }

    public LivelyTests()
    {
        _game.Write("assets/doll.mesh", MotionTests.Figure("    clip typed \"doll/typed.anim\"\n    clip both \"doll/both.anim\"\n    clip carry \"doll/carry.anim\"\n"));
        const string Marked = "markers {\n    marker top 24\n    marker late 21\n}\nbone Spine {";
        _game.Write("assets/doll/typed.anim", MotionTests.Clip("fps=30 end=60", ("Spine", Eased("20 0 0")), ("Head", Eased("-15 0 0")), ("RightArm", Eased("-100 0 0")), ("RightForeArm", Eased("-40 0 0"))).Replace("bone Spine {", Marked, StringComparison.Ordinal));
        _game.Write("assets/doll/both.anim", MotionTests.Clip("fps=30 end=60", ("LeftArm", Eased("-100 0 30")), ("RightArm", Eased("-100 0 -30"))));
        // Both hands ahead at one thing, turned with the chest.
        _game.Write("assets/doll/carry.anim", MotionTests.Clip("fps=30 end=60", ("Spine", Eased("0 45 0")), ("LeftArm", "r 0 -45 0 -10"), ("RightArm", "r 0 -45 0 10"), ("LeftForeArm", "r 0 -40 0 0"), ("RightForeArm", "r 0 -40 0 0")));
    }

    public void Dispose() => _game.Dispose();

    private string Clip(string clip, string steps)
    {
        var answer = _game.Call("clip", [clip, "do=" + steps, "picture=false"]);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    private Take Take(string clip, string at = "") => _game.Studio.Model("doll" + at, _game.Root).Take(clip);

    private static JointPose Local(Take take, float frame, string joint)
    {
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(frame / take.Fps, pose, new JointPose[pose.Length]);
        return pose[Array.IndexOf(take.Mesh.JointNames.ToArray(), joint)];
    }

    private static Vector3 Of(Take take, float frame, string joint)
    {
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(frame / take.Fps, pose, new JointPose[pose.Length]);
        var (world, skin) = (new Matrix4x4[pose.Length], new Matrix4x4[pose.Length]);
        take.Mesh.ComputeSkin(pose, world, skin);
        return world[Array.IndexOf(take.Mesh.JointNames.ToArray(), joint)].Translation;
    }

    // Degrees about x from rest.
    private static float Bent(Take take, float frame, string joint) => Local(take, frame, joint).Rotation is var q ? 2f * MathF.Atan2(q.X, q.W) * 180f / MathF.PI : 0f;
    private static float Half(Take take, string joint) => Enumerable.Range(0, 601).Select(i => i / 10f).First(f => MathF.Abs(Bent(take, f, joint)) >= MathF.Abs(Bent(take, 60, joint)) * 0.5f);

    private static void FeetStay(Take was, Take now)
    {
        foreach (var foot in new[] { "LeftFoot", "RightFoot" })
            for (var f = 0; f <= Math.Min(was.Last, now.Last); f += 2) Assert.True(Vector3.Distance(Of(was, f, foot), Of(now, f, foot)) < 0.004f, $"{foot} at {f}: {Vector3.Distance(Of(was, f, foot), Of(now, f, foot)) * 1000f:0} mm");
    }

    [Fact]
    public void Joints_arrive_one_after_the_other()
    {
        var was = Take("typed", "@file");
        Assert.Equal(Half(was, "Spine"), Half(was, "RightForeArm"), 0.3f);
        Clip("doll:typed", "follow");
        var now = Take("typed");
        Assert.True(Half(now, "Spine") < Half(now, "RightArm") - 0.5f && Half(now, "RightArm") < Half(now, "RightForeArm") - 0.5f);
        foreach (var f in new[] { 0, 60 }) foreach (var joint in new[] { "Spine", "RightArm", "RightForeArm" }) Assert.Equal(Bent(was, f, joint), Bent(now, f, joint), 0.1f);
        FeetStay(was, now);
        _game.Call("clip", "doll:typed", "undo=all", "picture=false");
        Clip("doll:typed", "follow arm_r by=3");
        Assert.Equal([24f, 21f], Take("typed").File.Markers.OrderByDescending(m => m.Frame).Select(m => m.Frame));
    }

    [Fact]
    public void Hips_that_go_ahead_pull_no_standing_knee_straight_at_once()
    {
        // Out of a squat, the feet where they are: knee and ankle make up for what the thigh does.
        _game.Write("assets/doll/typed.anim", MotionTests.Clip("fps=30 end=60", ("Hips", string.Join("; ", Enumerable.Range(0, 61).Select(f => FormattableString.Invariant($"t {f} 0 {-0.45f * (1f - MathF.Cos(60f * (1f - Ease(f)) * MathF.PI / 180f)) * 2f:0.#####} 0")))),
            ("LeftUpLeg", Eased("0 0 0", "-60 0 0")), ("RightUpLeg", Eased("0 0 0", "-60 0 0")), ("LeftLeg", Eased("0 0 0", "120 0 0")), ("RightLeg", Eased("0 0 0", "120 0 0")), ("LeftFoot", Eased("0 0 0", "-60 0 0")), ("RightFoot", Eased("0 0 0", "-60 0 0")),
            ("RightArm", Eased("-100 0 0"))));
        static float Ease(int f) => Math.Clamp((f - 12) / 12f, 0f, 1f) is var t ? t * t * (3f - 2f * t) : 0f;
        static float Snap(Take take) => Enumerable.Range(1, 60).Max(f => MathF.Abs(Bent(take, f, "LeftLeg") - Bent(take, f - 1, "LeftLeg")));
        var was = Take("typed", "@file");
        Clip("doll:typed", "follow by=2");
        var now = Take("typed");
        Assert.True(Snap(now) < 1.6f * Snap(was), $"{Snap(now)} and {Snap(was)}");
        FeetStay(was, now);
    }

    [Fact]
    public void Straight_arms_that_do_the_same_do_not_snap_round()
    {
        const string arms = "r 0 0 0 0; r 20 0 0 0; r 32 -170 0 0; r 60 -170 0 0";
        _game.Write("assets/doll/both.anim", MotionTests.Clip("fps=30 end=60", ("Spine", Eased("15 0 0")), ("LeftArm", arms), ("RightArm", arms)));
        foreach (var steps in new[] { "follow", "settle", "windup", "push" })
        {
            Assert.DoesNotContain("newly broken", Clip("doll:both", steps));
            _game.Call("clip", "doll:both", "undo=all", "picture=false");
        }
    }

    [Fact]
    public void An_arm_that_swings_all_the_way_up_is_not_thrown_about_half_round_from_its_middle()
    {
        // From far behind him over his head and down in front: more than half a turn on either side of the middle.
        string arm = "r 0 60 0 0; r 15 60 0 0; r 45 -300 0 0; r 60 -300 0 0";
        _game.Write("assets/doll/both.anim", MotionTests.Clip("fps=30 end=60", ("RightArm", arm), ("Spine", Eased("5 0 0"))));
        static float Jerk(Take take) => Enumerable.Range(2, 57).Max(f => Vector3.Distance(Of(take, f, "RightHand") - Of(take, f - 1, "RightHand"), Of(take, f - 1, "RightHand") - Of(take, f - 2, "RightHand")));
        var was = Jerk(Take("both", "@file"));
        Clip("doll:both", "push by=0.7");
        Assert.True(Jerk(Take("both")) < 1.7f * was, $"{Jerk(Take("both"))} {was}");
    }

    [Fact]
    public void It_goes_past_its_mark_and_settles()
    {
        var was = Take("typed", "@file");
        var text = Clip("doll:typed", "settle arm_r");
        var now = Take("typed");
        var least = Enumerable.Range(20, 40).Min(f => Bent(now, f, "RightArm"));
        Assert.InRange(least, -100f - 25f, -100f - 5f);
        Assert.Equal(-100f, Bent(now, 60, "RightArm"), 0.2f);
        Assert.Equal(20f, Bent(now, 30, "Spine"), 0.2f);
        Assert.Contains("comes to rest at frame 2", text);
        // The moment named by the frame it is fastest, by its end or by a marker is the same stroke.
        foreach (var where in new[] { "18", "top", "24" })
        {
            _game.Call("clip", "doll:typed", "undo=all", "picture=false");
            Assert.Equal(text.Split('\n')[0], Clip("doll:typed", "settle arm_r " + where).Split('\n')[0]);
        }
        FeetStay(was, now);
    }

    [Fact]
    public void It_goes_back_before_it_goes()
    {
        Clip("doll:typed", "windup arm_r 18");
        var now = Take("typed");
        Assert.InRange(Enumerable.Range(0, 14).Max(f => Bent(now, f, "RightArm")), 8f, 20f);
        Assert.Equal(-100f, Bent(now, 40, "RightArm"), 0.2f);
        Assert.Equal(60f, now.File.EndFrame);
        // Without room before it that is said, and made when asked for.
        _game.Call("clip", "doll:typed", "undo=all", "picture=false");
        Clip("doll:typed", "cut 12..60");
        var answer = _game.Call("clip", "doll:typed", "do=windup arm_r", "picture=false");
        Assert.True(answer.Failed);
        Assert.Contains("it lacks", answer.Text);
        Clip("doll:typed", "windup arm_r length=free");
        Assert.InRange(Take("typed").File.EndFrame, 50f, 56f);
    }

    [Fact]
    public void Time_is_quicker_round_a_moment_and_the_whole_as_long()
    {
        static float Fastest(Take take) => Enumerable.Range(1, (int)take.Last - 1).Max(f => MathF.Abs(Bent(take, f, "RightArm") - Bent(take, f - 1, "RightArm")));
        var was = Take("typed", "@file");
        Clip("doll:typed", "sharpen 18");
        var now = Take("typed");
        Assert.True(Fastest(now) > 1.25f * Fastest(was), $"{Fastest(now)} and {Fastest(was)}");
        Assert.Equal(60f, now.File.EndFrame);
        _game.Call("clip", "doll:typed", "undo=all", "picture=false");
        Clip("doll:typed", "soften 18 by=0.7");
        Assert.True(Fastest(Take("typed")) < 0.8f * Fastest(now));
        Clip("doll:typed", "sharpen top length=free by=0.5");
        Assert.InRange(Take("typed").File.EndFrame, 52f, 58f);
        // One chain alone.
        var spine = Fastest(Take("typed"));
        Clip("doll:typed", "sharpen spine 18");
        Assert.Equal(spine, Fastest(Take("typed")), 0.3f);
    }

    [Fact]
    public void A_pose_goes_further_and_its_ends_stay()
    {
        var was = Take("typed", "@file");
        Clip("doll:typed", "push by=1.3");
        var now = Take("typed");
        Assert.True(Bent(now, 40, "RightArm") < -102f);
        Assert.Equal(-100f, Bent(now, 60, "RightArm"), 0.2f);
        Assert.Equal(0f, Bent(now, 0, "RightArm"), 0.2f);
        // No elbow goes past straight.
        for (var f = 0; f <= 60; f++) Assert.True(Bent(now, f, "RightForeArm") < 1.5f, $"{Bent(now, f, "RightForeArm")} at {f}");
        FeetStay(was, now);
    }

    [Fact]
    public void Arms_that_do_the_same_no_longer_do()
    {
        static float Lag(Take take) => Half(take, "LeftArm") - Half(take, "RightArm");
        Assert.Equal(0f, Lag(Take("both", "@file")), 0.15f);
        Assert.Contains("the left one comes 2 frames after", Clip("doll:both", "uneven"));
        Assert.InRange(Lag(Take("both")), 1f, 3f);
        Assert.Contains("nothing to break up", Clip("doll:typed", "uneven"));
    }

    [Fact]
    public void He_breathes_where_he_stands_still()
    {
        var was = Take("typed", "@file");
        Assert.Contains("0 to ", Clip("doll:typed", "breathe"));
        var now = Take("typed");
        static float Moves(Take take) => Enumerable.Range(30, 28).Max(f => Vector3.Distance(Of(take, f, "Head"), Of(take, 29, "Head")));
        Assert.True(Moves(was) < 0.0005f);
        Assert.InRange(Moves(now), 0.002f, 0.03f);
        FeetStay(was, now);
    }

    [Theory]
    [InlineData("follow")]
    [InlineData("settle spine")]
    [InlineData("windup spine")]
    [InlineData("push")]
    public void Two_hands_on_one_thing_stay_on_it(string step)
    {
        Clip("doll:carry", step);
        var now = Take("carry");
        float Apart(int frame) => Vector3.Distance(Of(now, frame, "LeftHand"), Of(now, frame, "RightHand"));
        for (var f = 12; f <= 24; f++) Assert.Equal(Apart(0), Apart(f), 0.012f);
    }

    [Fact]
    public void What_a_step_does_not_take_is_said()
    {
        string Fails(string steps) { var answer = _game.Call("clip", "doll:typed", "do=" + steps, "picture=false"); Assert.True(answer.Failed, answer.Text); return answer.Text; }
        Assert.Contains("which moment", Fails("sharpen"));
        Assert.Contains("no chain", Fails("follow tail"));
        Assert.Contains("never changes the length", Fails("settle length=free"));
        Assert.Contains("by=0 to 1", Fails("settle by=4"));
    }
}
