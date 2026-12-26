//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What makes a clip lifeless, on a made-up figure: each kind put into one is told with its frames, as advice
//  alone; the same motion with its joints one after the other, a wind-up and an end that settles is not.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class DullTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;
    private static readonly string[] Upper = ["Spine", "Spine1", "Spine2", "Neck", "Head", "LeftArm", "LeftForeArm", "RightArm", "RightForeArm"];
    private const int End = 90;

    public DullTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/mime.mesh"))) return;
        string[] names = ["bow_typed", "bow_alive", "robot", "statue", "spin_even", "spin_eased", "swat", "twins", "swat_hit", "swat_late", "swat_catch", "robot_hit"];
        game.Write("assets/mime.mesh", MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"mime/{n}.anim\"\n"))));
        // An elbow only bends one way.
        void Clip(string name, params (string, Func<float, float>)[] bones) => game.Write($"assets/mime/{name}.anim", MotionTests.Clip($"fps=30 end={End}", [.. bones.Select(b => (b.Item1, Keys(b.Item1.EndsWith("ForeArm") ? f => b.Item2(f) - 40f : b.Item2)))]));
        // A pose every 18 frames, 8 of them to get there, all joints at once.
        Func<float, float> Poses(int bone, float late = 0f) => f =>
        {
            var at = MathF.Max(f - late, 0f);
            var (n, t) = ((int)(at / 18f), MathF.Min(at % 18f / 8f, 1f));
            float Pose(int i) => (i * 7 + bone * 3) % 5 * 12f - 24f;
            return Pose(n) + (Pose(n + 1) - Pose(n)) * t * t * (3f - 2f * t);
        };
        Clip("bow_typed", [.. Upper.Select((b, i) => (b, Poses(i)))]);
        Clip("robot", [.. Upper.Select((b, i) => (b, Poses(i + 1)))]);
        // Never at rest, each in its own time.
        Clip("bow_alive", [.. Upper.Select((b, i) => (b, (Func<float, float>)(f => (b.Contains("Arm") ? 1f : 0.5f) * (25f * MathF.Sin(f * (0.13f + 0.021f * i) + i * 1.7f) + 9f * MathF.Sin(f * (0.31f - 0.017f * i) + i)))))]);
        Clip("statue", ("Head", f => f < 20f ? 0f : f > 60f ? 40f : f - 20f));
        game.Write("assets/mime/spin_even.anim", MotionTests.Clip($"fps=30 end={End}", ("Hips", Turn(f => f * 4.5f))));
        game.Write("assets/mime/spin_eased.anim", MotionTests.Clip($"fps=30 end={End}", ("Hips", Turn(f => 360f * (f / End) * (f / End) * (3f - 2f * f / End)))));
        // The right arm rests, strikes in 5 frames and stops dead.
        Clip("swat", ("Head", f => 10f * MathF.Sin(f * 0.1f)), ("RightArm", f => -130f * Math.Clamp((f - 30f) / 5f, 0f, 1f)));
        // The same with a word on where it lands: as it gets there, 5 frames after it stopped, and one that says no more than contact.
        void Marked(string name, string of, string marker) => game.Write($"assets/mime/{name}.anim", File.ReadAllText(Path.Combine(game.Root, $"assets/mime/{of}.anim")) is var text && text.IndexOf("bone ", StringComparison.Ordinal) is var at ? text[..at] + $"markers {{\n    marker {marker}\n}}\n" + text[at..] : "");
        Marked("swat_hit", "swat", "hit 35");
        Marked("swat_late", "swat", "hit 40");
        Marked("swat_catch", "swat", "contact 40");
        Marked("robot_hit", "robot", "strike 45");
        // Raised to the front together, never still.
        Clip("twins", ("LeftArm", f => -60f + 50f * MathF.Sin(f * 0.12f)), ("RightArm", f => -60f + 50f * MathF.Sin(f * 0.12f)));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a mime");
    }

    private static string Keys(Func<float, float> pitch) => string.Join("; ", Enumerable.Range(0, End + 1).Select(f => FormattableString.Invariant($"r {f} {pitch(f):0.###} 0 0")));
    private static string Turn(Func<float, float> yaw) => string.Join("; ", Enumerable.Range(0, End + 1).Select(f => FormattableString.Invariant($"r {f} 0 {(yaw(f) + 180f) % 360f - 180f:0.###} 0")));

    private string Check(string clip)
    {
        var answer = _game.Call("check", [clip, "through=false"]);
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal(0, answer.Code);           // advice is no fault
        Assert.DoesNotContain("broken in", answer.Text);
        return answer.Text;
    }

    private Dull One(string clip, string kind) => ClipFaults.Dulls(_game.Studio.Game, Motion.Of(_game.Studio, _game.Studio.Model("mime", _game.Root), clip, new Args([], _game.Root)))!.First(d => d.Kind == kind);
    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");

    [Fact]
    public void A_few_poses_with_one_easing_are_told_and_the_same_joints_in_their_own_time_are_not()
    {
        var text = Check("mime:bow_typed");
        Has("dull, as advice, nothing of it is broken:", text);
        Has("its joints go from pose to pose and rest in between", text);
        Has("its joints come to rest in the same frame, 100 % of those that move", text);
        Has("its moves all take equally long", text);
        Assert.DoesNotContain("dull, as advice", Check("mime:bow_alive"));
        Has("not dull by: still 0 %", Check("mime:bow_alive"));
    }

    [Fact]
    public void A_body_that_keeps_still_is_told_with_its_frames()
    {
        Has("- frames 60 to 90: the whole body keeps quite still, here for 1.0 s, in ", Check("mime:statue"));
        Assert.False(One("bow_alive", "still").Told);
    }

    [Fact]
    public void A_turn_as_even_as_a_clock_is_told_and_one_that_starts_and_ends_softly_is_not()
    {
        Has("the body turns 405 degrees as evenly as a clock, 135 a second", Check("mime:spin_even"));
        Assert.False(One("spin_eased", "clock").Told);
    }

    [Fact]
    public void A_blow_from_nowhere_that_stops_dead_is_told_at_its_start_and_its_end()
    {
        var text = Check("mime:swat");
        Has("the right hand's fastest move", text);
        Has("starts without a wind-up: 0 % of it the other way before", text);
        Has("stops dead where it ends: 0 % of it back after", text);
        Assert.InRange(One("swat", "windup").From, 0.95f, 1.05f);
        Assert.InRange(One("swat", "settle").To, 1.1f, 1.2f);
    }

    [Fact]
    public void A_hand_that_stopped_before_it_hits_is_told_and_one_at_a_mere_contact_is_not()
    {
        Dull[] Hits(string clip) => [.. ClipFaults.Dulls(_game.Studio.Game, Motion.Of(_game.Studio, _game.Studio.Model("mime", _game.Root), clip, new Args([], _game.Root)))!.Where(d => d.Kind == "hit" && d.Told)];
        var late = Assert.Single(Hits("swat_late"));
        Has("the right hand is nearly still where it hits, frame 40, marker hit: 0 % of its speed is left, it was fastest at frame 3", late.What);
        Assert.InRange(late.From, 1f, 1.2f);
        Assert.Empty(Hits("swat_hit"));
        Assert.Empty(Hits("swat_catch"));
        Assert.Empty(Hits("swat"));
        var path = _game.Write("art.cfg", "[motion mime:swat_catch]\nhit = contact\n");
        try { Assert.Single(Hits("swat_catch")); }
        finally { File.Delete(path); }
    }

    // The chest turns with the arm, and four frames before it.
    [Fact]
    public void A_blow_that_the_chest_does_not_lead_is_told_with_the_frames_and_the_step()
    {
        static float Swing(float f, float from) => Math.Clamp((f - from) / 12f, 0f, 1f) is var t ? t * t * (3f - 2f * t) : 0f;
        foreach (var (name, sooner) in new[] { ("chop_flat", 0f), ("chop_led", 4f) })
            _game.Write($"assets/mime/{name}.anim", MotionTests.Clip($"fps=30 end={End}",
                ("Spine", Turn(f => 60f * Swing(f, 20f - sooner))), ("RightArm", Keys(f => -130f * Swing(f, 20f)))).Replace($"end={End}\n", $"end={End}\nmarkers {{\n    marker hit 26\n}}\n", StringComparison.Ordinal));
        var flat = Check("mime:assets/mime/chop_flat.anim");
        Assert.Contains("the blow has hips, chest and hand fastest in one frame: the hips hardly turn, the chest at 26", flat);
        Assert.Contains("follow trunk by=", flat);
        Assert.DoesNotContain("the blow has hips, chest and hand", Check("mime:assets/mime/chop_led.anim"), StringComparison.Ordinal);
    }

    [Fact]
    public void Follow_is_no_step_for_a_clip_that_hits()
    {
        Assert.Equal("follow", One("robot", "together").Mend);
        Assert.Equal("", One("robot_hit", "together").Mend);
        Assert.Equal("", One("robot_hit", "stops").Mend);
    }

    [Fact]
    public void Both_arms_the_same_are_told()
    {
        Assert.True(One("twins", "alike").Told);
        Assert.False(One("bow_alive", "alike").Told);
    }

    [Fact]
    public void What_an_approved_one_of_its_kind_does_as_well_is_told_as_its()
    {
        var path = Path.Combine(_game.Root, "art.cfg");
        try
        {
            _game.Write("art.cfg", "[approved]\nmachines = mime:robot, mime:bow_typed@HEAD\n");
            Has("dull, as advice, nothing of it is broken and it is approved as it is:", Check("mime:robot"));
            _game.Write("art.cfg", "[motion mime:robot]\ndull = still, stops, together, beat, windup, settle\n");
            Has("meant so (art.cfg [motion] dull): the whole body keeps quite still", Check("mime:robot"));
            Assert.DoesNotContain("dull, as advice", Check("mime:robot"));
            _game.Write("art.cfg", "[approved]\nmachines = mime:robot\n");
            var text = _game.Call("check", ["mime:bow_typed", "beside=machines", "through=false"]).Text;
            Has("dull as approved ones of its kind are: the whole body keeps quite still", text);
            Assert.DoesNotContain("dull, as advice", text);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Of_several_the_kinds_are_named_and_a_step_is_named_only_when_there_is_one()
    {
        var text = _game.Call("check", ["mime:bow_*", "through=false"]).Text;
        Has("dull, as advice (one alone says where, how much and what mends it): mime:bow_typed (still, stops, together, beat)", text);
        Assert.DoesNotContain("mime:bow_alive (", text);
        Assert.Equal("", (One("swat", "windup") with { Step = "conjure arm_r 5" }).Mend);
        Assert.Equal("smooth 5", (One("swat", "windup") with { Step = "smooth 5" }).Mend);
    }
}
