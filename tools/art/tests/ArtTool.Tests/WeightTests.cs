//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clip's step `weight`: a jump that is pushed off and taken up, one arc of the body's middle in the air, a flip
//  that is faster curled up, the weight over the foot that stands, and how much of each art.cfg says. On the doll
//  of boxes, 1.7 m high.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;
using AnimRig = NoZ.Editor.Graphics3D.Rig;

namespace ArtTool.Tests;

public sealed class WeightTests : IDisposable
{
    private const int Off = 24, Land = 42;
    private readonly TestGame _game = new();

    // Up by 0.4 m between two frames, an arc of the hips.
    private static string Jump => string.Join("; ", Enumerable.Range(0, 91).Select(f => FormattableString.Invariant($"t {f} 0 {(f is > Off and < Land ? 1.6f * (f - Off) / (Land - Off) * (1f - (f - Off) / (float)(Land - Off)) : 0f):0.#####} 0")));

    public WeightTests()
    {
        _game.Write("assets/doll.mesh", MotionTests.Figure("    clip jump \"doll/jump.anim\"\n    clip flip \"doll/flip.anim\"\n    clip lift \"doll/lift.anim\"\n    clip sway \"doll/sway.anim\"\n"));
        // The arms are thrown up and down again in the air: the hips' arc is not the body's.
        string arms = $"r 0 0 0 0; r {Off} 0 0 0; r 30 -170 0 0; r 36 -170 0 0; r {Land} 0 0 0; r 90 0 0 0";
        _game.Write("assets/doll/jump.anim", MotionTests.Clip("fps=30 end=90", ("Hips", Jump), ("LeftArm", arms), ("RightArm", arms)).Replace("bone Hips", $"markers {{\n    marker land {Land}\n}}\nbone Hips", StringComparison.Ordinal));
        // Once round backwards, as fast at every moment, curled up between.
        string thighs = $"r 0 0 0 0; r {Off} 0 0 0; r 30 -120 0 0; r 36 -120 0 0; r {Land} 0 0 0; r 90 0 0 0", shins = thighs.Replace("-120", "130", StringComparison.Ordinal);
        var round = string.Join("; ", Enumerable.Range(0, 91).Select(f => FormattableString.Invariant($"r {f} {Math.Clamp((f - Off) * -360f / (Land - Off), -360f, 0f):0.###} 0 0")));
        _game.Write("assets/doll/flip.anim", MotionTests.Clip("fps=30 end=90", ("Hips", Jump.Replace("; ", "\n    ", StringComparison.Ordinal) + "; " + round), ("LeftUpLeg", thighs), ("RightUpLeg", thighs), ("LeftLeg", shins), ("RightLeg", shins)));
        _game.Write("assets/doll/lift.anim", MotionTests.Clip("fps=30 end=90", ("Hips", "t 0 0 0 0"), ("RightUpLeg", "r 0 0 0 0; r 30 0 0 0; r 38 -70 0 0; r 60 -70 0 0; r 68 0 0 0; r 90 0 0 0"), ("RightLeg", "r 0 0 0 0; r 30 0 0 0; r 38 80 0 0; r 60 80 0 0; r 68 0 0 0; r 90 0 0 0")));
        _game.Write("assets/doll/sway.anim", MotionTests.Clip("fps=30 end=60", ("Head", "r 0 0 0 0; r 30 0 10 0; r 60 0 0 0")));
    }

    public void Dispose() => _game.Dispose();

    private string Clip(string clip, string steps)
    {
        var answer = _game.Call("clip", ["doll:" + clip, "do=" + steps, "picture=false"]);
        Assert.False(answer.Failed, answer.Text);
        Assert.DoesNotContain("newly broken", answer.Text);
        return answer.Text;
    }

    private Take Take(string clip, string at = "") => _game.Studio.Model("doll" + at, _game.Root).Take(clip);

    // Every joint in the file's space, and the body's middle.
    private (JointPose[][] At, Vector3[] Middle, AnimRig Rig) Of(Take take)
    {
        var model = _game.Studio.Model("doll", _game.Root);
        var rig = RigImporter.BuildRig(model.Source, []);
        var body = new PoseBody(model, take.Mesh, rig);
        var middle = new BodyMiddle(_game.Studio.Game, model, body);
        var order = rig.BoneNames.Select(n => Array.IndexOf(take.Mesh.JointNames.ToArray(), n)).ToArray();
        var at = Enumerable.Range(0, (int)take.Last + 1).Select(f =>
        {
            var pose = new JointPose[take.Mesh.JointCount];
            take.Sample(f / take.Fps, pose, new JointPose[pose.Length]);
            return body.Models([.. order.Select(j => pose[j])]);
        }).ToArray();
        return (at, [.. at.Select(middle.At)], rig);
    }

    private static Vector3[] Way(JointPose[][] at, AnimRig rig, string joint) => [.. at.Select(a => a[rig.FindJoint(joint)].Translation)];

    private static void Stays(JointPose[][] was, JointPose[][] now, AnimRig rig, string foot, int from, int to)
    {
        var (a, b) = (Way(was, rig, foot), Way(now, rig, foot));
        for (var f = from; f <= to; f++) Assert.True(Vector3.Distance(a[f], b[f]) < 0.005f, $"{foot} at {f}: {Vector3.Distance(a[f], b[f]) * 1000f:0} mm");
    }

    // How far the middle is off the parabola through its first, middle and last frame.
    private static float OffArc(Vector3[] middle)
    {
        var n = Land - Off;
        var (a, m, b) = (middle[Off], middle[Off + n / 2], middle[Land]);
        return Enumerable.Range(0, n + 1).Max(i => { var t = i / (float)n; return Vector3.Distance(middle[Off + i], a * (2f * (t - 0.5f) * (t - 1f)) + m * (4f * t * (1f - t)) + b * (2f * t * (t - 0.5f))); });
    }

    [Fact]
    public void A_jump_is_pushed_off_goes_along_one_arc_and_is_taken_up()
    {
        var was = Of(Take("jump", "@file"));
        var text = Clip("jump", "weight");
        var take = Take("jump");
        var now = Of(take);
        var hips = Way(now.At, now.Rig, "Hips");
        Assert.True(hips[..Off].Min(p => p.Y) < 0.94f, text);
        var low = Enumerable.Range(Land, 91 - Land).MinBy(f => hips[f].Y);
        Assert.True(hips[low].Y < 0.88f, text);
        // Down at once, up again slowly; the head is lowest after the hips are.
        var up = Enumerable.Range(low, 91 - low).First(f => hips[f].Y > 0.98f);
        Assert.True(up - low > 1.8f * (low - Land), $"{Land} {low} {up}");
        var head = Way(now.At, now.Rig, "Head");
        Assert.True(Enumerable.Range(Land, 91 - Land).MinBy(f => head[f].Y - hips[f].Y) > low, text);
        Assert.True(OffArc(was.Middle) > 0.01f && OffArc(now.Middle) < 0.003f, $"{OffArc(was.Middle)} {OffArc(now.Middle)}");
        Assert.Equal(was.Middle.Max(p => p.Y), now.Middle.Max(p => p.Y), 0.006f);
        foreach (var foot in new[] { "LeftFoot", "RightFoot" }) { Stays(was.At, now.At, now.Rig, foot, 0, Off - 1); Stays(was.At, now.At, now.Rig, foot, Land + 1, 90); }
        Assert.Equal((90f, (float)Land), ((float)take.Last, take.File.Markers.Single().Frame));
    }

    [Fact]
    public void Who_is_heavier_goes_deeper_and_takes_longer()
    {
        (float Low, int At) Lowest(string steps)
        {
            _game.Call("clip", "doll:jump", "undo=all", "picture=false");
            Clip("jump", steps);
            var now = Of(Take("jump"));
            var hips = Way(now.At, now.Rig, "Hips");
            var low = Enumerable.Range(Land, 91 - Land).MinBy(f => hips[f].Y);
            return (hips[low].Y, Enumerable.Range(low, 91 - low).First(f => hips[f].Y > 0.98f));
        }
        var (light, one, heavy) = (Lowest("weight mass=0.4"), Lowest("weight"), Lowest("weight mass=2.5"));
        Assert.True(light.Low > one.Low + 0.02f && one.Low > heavy.Low + 0.02f && light.At < one.At && one.At < heavy.At, $"{light} {one} {heavy}");
        _game.Write("art.cfg", File.Exists(Path.Combine(_game.Root, "art.cfg")) ? File.ReadAllText(Path.Combine(_game.Root, "art.cfg")) + "\n[mass]\ndol* = 2.5\n" : "[mass]\ndol* = 2.5\n");
        Assert.Equal(heavy.Low, Lowest("weight").Low, 0.001f);
        Assert.Equal(one.Low, Lowest("weight mass=1").Low, 0.001f);
    }

    [Fact]
    public void A_flip_is_faster_curled_up_and_turns_about_the_middle()
    {
        var was = Of(Take("flip", "@file"));
        var text = Clip("flip", "weight");
        var now = Of(Take("flip"));
        float Turn(JointPose[][] at, int f) => BodyTurn(at[f][now.Rig.FindJoint("Hips")].Rotation, at[f + 1][now.Rig.FindJoint("Hips")].Rotation);
        Assert.Equal(Turn(was.At, Off + 1), Turn(was.At, 32), 0.5f);
        Assert.True(Turn(now.At, 32) > 1.4f * Turn(now.At, Off + 1) && Turn(now.At, 32) > 1.4f * Turn(now.At, Land - 2), $"{Turn(now.At, Off + 1)} {Turn(now.At, 32)} {Turn(now.At, Land - 2)}\n{text}");
        Assert.Equal(360f, Enumerable.Range(Off, Land - Off).Sum(f => Turn(now.At, f)), 2f);
        Assert.True(OffArc(now.Middle) < 0.07f * OffArc(was.Middle), $"{OffArc(was.Middle)} {OffArc(now.Middle)}\n{text}");
    }

    private static float BodyTurn(Quaternion a, Quaternion b) => 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f)) * 180f / MathF.PI;

    [Fact]
    public void The_weight_is_over_the_foot_that_stands_before_the_other_one_lifts()
    {
        var was = Of(Take("lift", "@file"));
        var text = Clip("lift", "weight");
        var now = Of(Take("lift"));
        Assert.True(now.Middle[45].X > was.Middle[45].X + 0.03f, text);
        Assert.True(now.Middle[31].X > was.Middle[31].X + 0.02f && now.Middle[31].X < now.Middle[45].X, text);
        Assert.Equal(was.Middle[0].X, now.Middle[0].X, 0.001f);
        Stays(was.At, now.At, now.Rig, "LeftFoot", 0, 90);
        Stays(was.At, now.At, now.Rig, "RightFoot", 0, 28);
    }

    [Fact]
    public void The_middle_is_where_the_parts_weigh()
    {
        var middle = Of(Take("sway")).Middle[0];
        // A little above the hips of one that stands with hanging arms.
        Assert.InRange(middle.Y, 0.95f, 1.1f);
        Assert.Equal(0f, middle.X, 0.002f);
        _game.Write("art.cfg", "[weight]\nhead = 60\nLeftHand = 10\n");
        var other = Of(Take("sway")).Middle[0];
        Assert.True(other.Y > middle.Y + 0.1f && other.X > 0.01f, $"{middle} {other}");
    }

    [Fact]
    public void A_hop_that_hardly_leaves_the_ground_is_named_and_not_passed_over()
    {
        string up = string.Join("; ", Enumerable.Range(0, 61).Select(f => FormattableString.Invariant($"t {f} 0 {(f is > 20 and < 32 ? 0.11f * MathF.Sin((f - 20) / 12f * MathF.PI) : 0f):0.####} 0")));
        // As high as his heels go when the toes stay down: feet of the doll have no toes, so theirs hang from it.
        _game.Write("assets/doll.mesh", File.ReadAllText(Path.Combine(_game.Root, "assets/doll.mesh")).Replace("}\nclips {", "    bone LeftToeBase parent=LeftFoot { head 0.1 0.02 0.12; length 0.05 }\n    bone RightToeBase parent=RightFoot { head -0.1 0.02 0.12; length 0.05 }\n}\nclips {", StringComparison.Ordinal));
        string toes = "r 0 0 0 0; r 20 0 0 0; r 26 65 0 0; r 32 0 0 0";
        _game.Write("assets/doll/lift.anim", MotionTests.Clip("fps=30 end=60", ("Hips", up), ("LeftFoot", toes), ("RightFoot", toes)));
        var text = Clip("lift", "weight");
        Assert.Contains("up on his toes", text);
        Assert.Contains("lands at frame 32", Clip("lift", "weight off=20 land=32"));
    }

    [Fact]
    public void Where_there_is_no_room_it_says_so_and_a_clip_with_nothing_to_do_stays()
    {
        Assert.Contains("weight changes nothing", Clip("sway", "weight"));
        Assert.Contains("missing", Clip("jump", $"cut 0..{Land + 2}; weight"));
        _game.Write("art.cfg", "[mass]\ndoll = heavy\n");
        var answer = _game.Call("clip", "doll:jump", "do=weight", "picture=false");
        Assert.True(answer.Failed && answer.Text.Contains("[mass]"), answer.Text);
    }
}
