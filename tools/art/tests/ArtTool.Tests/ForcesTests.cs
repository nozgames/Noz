//
//  What `check` says of a body the ground could not move like that (ClipFaults.Forces.cs): a figure of boxes that leans
//  where it would fall, that is shoved in a frame, that strikes with an arm alone, that leaps from straight legs, that
//  flies as a statue. Beside each stands one that does the same as a body does. And two things a game says of its clips:
//  where it plays the poses apart, and that a character's name in a clip's name is no kind of clips.
//

using System.Numerics;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class ForcesTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;
    private const int End = 60, Off = 25;

    public ForcesTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/pusher.mesh"))) return;
        string[] names = ["stands", "leans", "shoved", "steps", "arm_alone", "with_hips", "leaps", "pushes", "statue", "alive", "cut", "wait_pusher", "rest_pusher", "stands_beside", "stands_over"];
        game.Write("assets/pusher.mesh", MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"pusher/{n}.anim\"\n"))));
        void Clip(string name, params (string Bone, Func<int, string> Key)[] bones) => game.Write($"assets/pusher/{name}.anim",
            MotionTests.Clip($"fps=30 end={End}", [.. bones.Select(b => (b.Bone, string.Join("; ", Enumerable.Range(0, End + 1).Select(b.Key))))]));
        static string T(int f, float x, float y = 0f, float z = 0f) => FormattableString.Invariant($"t {f} {x:0.####} {y:0.####} {z:0.####}");
        static string R(int f, float x, float y = 0f, float z = 0f) => FormattableString.Invariant($"r {f} {x:0.####} {y:0.####} {z:0.####}");
        static float Ease(int f, int from, int over) => Math.Clamp((f - from) / (float)over, 0f, 1f) is var t ? t * t * (3f - 2f * t) : 0f;

        Clip("stands", ("Hips", f => T(f, 0f)));
        // All of him aside about the ground between his feet, and he stays there.
        Clip("leans", ("Hips", f =>
        {
            var angle = -30f * Ease(f, 5, 15);
            var hips = Vector3.Transform(new Vector3(0f, 1f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle * MathF.PI / 180f)) - new Vector3(0f, 1f, 0f);
            return T(f, hips.X, hips.Y) + "; " + R(f, 0f, 0f, angle);
        }));
        Clip("shoved", ("Hips", f => T(f, f < 30 ? 0f : MathF.Min((f - 29) * 0.15f, 0.6f))));
        Clip("steps", ("Hips", f => T(f, 0.1f * Ease(f, 10, 30))));
        // The arm goes 150 degrees in a fifth of a second.
        Clip("arm_alone", ("RightArm", f => R(f, -150f * Ease(f, 27, 6))), ("Hips", f => T(f, 0f, -0.02f * Ease(f, 5, 50))));
        Clip("with_hips", ("RightArm", f => R(f, -150f * Ease(f, 27, 6))), ("Hips", f => R(f, 0f, 30f * Ease(f, 20, 12))));
        // 0.45 m high as a thrown thing goes; one from straight legs, one out of a crouch.
        static float Arc(int f) => (f - Off) / 18f is > 0f and < 1f and var t ? 4f * 0.45f * t * (1f - t) : 0f;
        static float Sink(int f) => f is > 5 and < Off ? MathF.Sin((f - 5) / (float)(Off - 5) * MathF.PI) : 0f;
        Clip("leaps", ("Hips", f => T(f, 0f, Arc(f))));
        Clip("pushes", ("Hips", f => T(f, 0f, Arc(f) - 0.9f * (1f - MathF.Cos(45f * Sink(f) * MathF.PI / 180f)))),
            ("LeftUpLeg", f => R(f, -45f * Sink(f))), ("RightUpLeg", f => R(f, -45f * Sink(f))), ("LeftLeg", f => R(f, 90f * Sink(f))), ("RightLeg", f => R(f, 90f * Sink(f))),
            ("LeftFoot", f => R(f, -45f * Sink(f))), ("RightFoot", f => R(f, -45f * Sink(f))));
        (string, Func<int, string>) flies = ("Hips", f => T(f, 0f, Arc(f)) + "; " + R(f, 0f, 90f * Math.Clamp((f - Off) / 18f, 0f, 1f)));
        Clip("statue", flies);
        Clip("alive", [flies, .. new[] { "Spine", "Spine1", "Spine2", "Neck", "Head", "LeftArm", "RightArm", "LeftForeArm", "RightForeArm", "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg" }.Select(b => (b, (Func<int, string>)(f => R(f, 40f * MathF.Sin((f - Off) / 18f * 2f * MathF.PI)))))]);
        // Another pose from one frame to the next.
        Clip("cut", ("LeftArm", f => R(f, f < 30 ? 0f : -90f)), ("RightArm", f => R(f, f < 30 ? 0f : -90f)), ("Spine", f => R(f, f < 30 ? 0f : 40f)));
        // The right foot goes up. Under legs far apart the left one stands nowhere near his middle, under straight ones it nearly does.
        (string, Func<int, string>) lifts = ("RightLeg", f => R(f, 60f * Ease(f, 10, 10)));
        Clip("stands_beside", ("Hips", f => T(f, 0f, -0.9f * (1f - MathF.Cos(20f * MathF.PI / 180f)))), ("LeftUpLeg", f => R(f, 0f, 0f, 20f)), ("LeftFoot", f => R(f, 0f, 0f, -20f)), ("RightUpLeg", f => R(f, 0f, 0f, -20f)), ("RightFoot", f => R(f, 0f, 0f, 20f)), lifts);
        Clip("stands_over", ("Hips", f => T(f, 0f)), lifts);
        Clip("wait_pusher", ("Hips", f => T(f, 0f)));
        Clip("rest_pusher", ("Hips", f => T(f, 0f)));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a pusher");
    }

    private Motion Motion(string clip) => NoZ.Art.Motion.Of(_game.Studio, _game.Studio.Model("pusher", _game.Root), clip, new Args([], _game.Root));
    private Dull[] Told(string clip) => [.. ClipFaults.Dulls(_game.Studio.Game, Motion(clip))!.Where(d => d.Told && d.Kind is "support" or "thrust" or "hips" or "crouch" or "statue" or "beside").Where(d => d.Told)];
    private string[] Kinds(string clip) => [.. Told(clip).Select(d => d.Kind)];

    [Theory]
    [InlineData("leans", "support", "stands")]
    [InlineData("shoved", "thrust", "steps")]
    [InlineData("arm_alone", "hips", "with_hips")]
    [InlineData("leaps", "crouch", "pushes")]
    [InlineData("statue", "statue", "alive")]
    [InlineData("stands_beside", "beside", "stands_over")]
    public void What_no_ground_can_do_to_a_body_is_told_and_what_it_can_is_not(string bad, string kind, string good)
    {
        Assert.Contains(kind, Kinds(bad));
        Assert.Empty(Kinds(good));
    }

    // What it names is a step `clip` takes, and after it the clip is no worse.
    [Theory]
    [InlineData("arm_alone", "hips")]
    [InlineData("statue", "statue")]
    public void The_step_it_names_mends_it(string clip, string kind)
    {
        var step = Told(clip).First(d => d.Kind == kind).Mend;
        Assert.StartsWith("pose at", step);
        var mended = _game.Call("clip", $"pusher:{clip}_mended", "from=" + clip, "do=" + step, "picture=false");
        Assert.False(mended.Failed, mended.Text);
        Assert.DoesNotContain(kind, Kinds(clip + "_mended"));
    }

    [Fact]
    public void Where_the_game_plays_the_poses_apart_no_jump_is_a_pop()
    {
        Assert.Contains(ClipFaults.Find(_game.Studio.Game, Motion("cut")), f => f.Kind == "pop");
        With("[motion pusher:cut]\napart = 30\n", () => Assert.DoesNotContain(ClipFaults.Find(_game.Studio.Game, Motion("cut")), f => f.Kind == "pop"));
        With("[motion pusher:cut]\napart = 12\n", () => Assert.Contains(ClipFaults.Find(_game.Studio.Game, Motion("cut")), f => f.Kind == "pop"));
    }

    // A wait of his is no rest of his: they have but his name in common.
    [Fact]
    public void A_characters_name_in_a_clips_name_is_no_kind() =>
        With("[approved]\nrests = pusher:rest_pusher\n", () => Assert.Contains("no clip of its kind is among them", _game.Call("check", ["pusher:wait_pusher", "through=false"]).Text));

    private void With(string cfg, Action then)
    {
        _game.Write("art.cfg", cfg);
        try { then(); }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
    }
}
