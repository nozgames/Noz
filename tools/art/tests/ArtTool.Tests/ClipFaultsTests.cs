//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check on clips of the made-up figures: a sound one is clean, a fault of each kind put into it is found with
//  its frames, and what the approved ones are decides the rest.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class ClipFaultsTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    // A walk in place at 1 m/s: a foot stands and goes back for half of the second, and is lifted ahead over the
    // other. The legs are two bones of 0.45 m from the hip, 0.06 m lower than at rest, to where the foot is.
    internal static string Walk(string header = "root_speed=1", float chest = 20f, float hips = -0.06f, params (string, string)[] more)
    {
        const float Degrees = 180f / MathF.PI;
        var bones = new Dictionary<string, string> { ["Hips"] = FormattableString.Invariant($"t 0 0 {hips} 0"), ["Spine"] = $"r 0 0 -{chest} 0; r 15 0 {chest} 0; r 30 0 -{chest} 0" };
        foreach (var (side, late) in new[] { ("Left", 0), ("Right", 15) })
        {
            var (thigh, shin, foot) = (new List<string>(), new List<string>(), new List<string>());
            for (var f = 0; f <= 30; f++)
            {
                var t = (f + late) % 30 / 30f;
                var (z, y) = t < 0.5f ? (0.25f - t, 0f) : (t - 0.75f, 0.1f * MathF.Sin((t - 0.5f) * MathF.Tau));
                var down = 0.9f - 0.06f - y;
                var fold = MathF.Acos(MathF.Min(MathF.Sqrt(z * z + down * down) / 0.9f, 1f)) * Degrees;
                var ahead = MathF.Atan2(z, down) * Degrees + fold;
                thigh.Add(FormattableString.Invariant($"r {f} {-ahead:0.###} 0 0"));
                shin.Add(FormattableString.Invariant($"r {f} {2f * fold:0.###} 0 0"));
                foot.Add(FormattableString.Invariant($"r {f} {ahead - 2f * fold:0.###} 0 0"));
            }
            (bones[side + "UpLeg"], bones[side + "Leg"], bones[side + "Foot"]) = (string.Join("; ", thigh), string.Join("; ", shin), string.Join("; ", foot));
        }
        foreach (var (bone, keys) in more) bones[bone] = keys;
        return MotionTests.Clip($"fps=30 end=30 {(header.Contains("loop=") ? "" : "loop=#true ")}{header}", [.. bones.Select(b => (b.Key, b.Value))]);
    }

    public ClipFaultsTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/walker.mesh"))) return;
        string[] names = ["walk", "walk_skid", "walk_sunk", "walk_air", "walk_open", "walk_knee", "walk_stiff", "walk_stoop", "nod", "glitch", "cut", "blow", "dance", "walk_palm", "shake", "snap", "poses", "stride"];
        game.Write("assets/walker.mesh", MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"walker/{n}.anim\"\n"))));
        void Clip(string name, string text) => game.Write($"assets/walker/{name}.anim", text);
        Clip("walk", Walk());
        Clip("walk_skid", Walk("root_speed=0.5"));
        Clip("walk_sunk", Walk(hips: -0.12f));
        Clip("walk_air", Walk(hips: -0.01f));
        Clip("walk_open", Walk(more: ("LeftArm", "r 0 0 0 0; r 30 60 0 0")));
        Clip("walk_knee", Walk(more: ("LeftLeg", "r 0 0 0 0; r 18 0 0 0; r 22 -40 0 0; r 26 0 0 0")));
        Clip("walk_stiff", Walk(chest: 0f));
        const string nod = "r 0 0 0 0; r 15 15 0 0; r 30 0 0 0";
        Clip("walk_palm", Walk(more: ("RightForeArm", "r 0 0 130 0")));
        Clip("shake", MotionTests.Clip("fps=30 end=30", ("Head", nod), ("RightArm", string.Join("; ", Enumerable.Range(0, 31).Select(f => $"r {f} {(f % 2 == 0 ? 10 : -10)} 0 0")))));
        Clip("walk_stoop", Walk(more: ("Spine1", "r 0 30 0 0")));
        Clip("nod", MotionTests.Clip("fps=30 end=30", ("Head", nod)));
        Clip("glitch", MotionTests.Clip("fps=30 end=30", ("Head", nod), ("RightArm", "r 0 0 0 0; r 11 0 0 0; r 12 -70 0 0; r 13 0 0 0")));
        Clip("cut", MotionTests.Clip("fps=30 end=30", ("Head", nod), ("RightArm", "r 0 0 0 0; r 11 0 0 0; r 12 -70 0 0; r 30 -70 0 0")));
        // As fast, but it comes from somewhere and goes on.
        Clip("blow", MotionTests.Clip("fps=30 end=30", ("RightArm", "r 0 0 0 0; r 10 0 0 0; r 11 -25 0 0; r 12 -75 0 0; r 13 -130 0 0; r 14 -155 0 0; r 30 -160 0 0")));
        // One arm starts at once and goes on; the whole of him in another pose from one frame to the next.
        Clip("snap", MotionTests.Clip("fps=30 end=30", ("Head", nod), ("RightArm", "r 0 0 0 0; r 11 0 0 0; r 12 -55 0 0; r 13 -62 0 0; r 14 -84 0 0; r 30 -90 0 0")));
        Clip("poses", MotionTests.Clip("fps=24 end=30", [.. new[] { "Spine", "Spine2", "Head", "LeftArm", "RightArm", "LeftForeArm", "RightForeArm" }.Select(b => (b, "r 0 0 0 0; r 14 1 0 0; r 15 -34 0 0; r 30 -36 0 0"))]));
        // The left foot goes 40 cm ahead a finger over the ground and stands there.
        Clip("stride", MotionTests.Clip("fps=30 end=30", ("Head", nod), ("LeftUpLeg", "t 0 0 0 0; t 10 0 0 0; t 11 0 0.008 0.02; t 15 0 0.012 0.2; t 19 0 0.008 0.38; t 20 0 0 0.4; t 30 0 0 0.4")));
        Clip("dance", MotionTests.Clip("fps=30 end=30 loop=#true", ("Head", nod)));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a walker");
    }

    // Little of it is seen, and it is as deep as a hand is thick.
    [Theory]
    [InlineData("hand_l", "thigh_l", 0.076f, 31f, true)]
    [InlineData("hand_l", "thigh_l", 0.03f, 31f, false)]
    [InlineData("hand_l", "thigh_l", 0.076f, 5f, false)]
    [InlineData("thigh_l", "hand_l", 0.076f, 31f, false)]
    [InlineData("hand_r", "torso", 0.076f, 31f, false)]
    public void A_hand_deep_in_a_leg_is_told_however_little_one_sees_of_it(string part, string other, float depth, float seen, bool told) =>
        Assert.Equal(told, ClipThrough.Deep(new MeshConvert.AutoRig.ThroughPatch { Kind = "body_through", Part = part, Other = other, Depth = depth, SeenCm2 = seen }, 1.8f));

    // through=false: the figure of boxes has no closed limbs to go through each other.
    private string Check(string clip, params string[] words)
    {
        var answer = _game.Call("check", [clip, "through=false", .. words]);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");

    private string With(string approved, Func<string> then)
    {
        var path = Path.Combine(_game.Root, "art.cfg");
        try { _game.Write("art.cfg", approved + "\n"); return then(); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("walk")]
    [InlineData("nod")]
    [InlineData("blow")]
    [InlineData("dance")]
    [InlineData("snap")]
    [InlineData("stride")]
    public void A_sound_clip_is_clean_and_what_nobody_knows_is_said(string clip)
    {
        var text = Check("walker:" + clip);
        // What follows as advice is named in the first line.
        Has(clip is "snap" or "blow" ? $"walker:{clip}: dull in " : $"walker:{clip}: nothing broken\n", text);
        if (clip is "snap" or "blow") Has("; no fault besides\n", text);
        Has("not known: whether it is like the approved ones", text);
        Has("not known: whether a limb goes through another", text);
    }

    [Theory]
    [InlineData("walk_skid", "foot slides 2", "frames 0 to 15")]
    [InlineData("walk_sunk", "foot sinks 6 cm into the ground", "")]
    [InlineData("walk_air", "no foot touches the ground, the lowest is 5 cm over it", "frames 0 to 30")]
    [InlineData("walk_open", "the loop does not close: LeftHand jumps", "frame 30")]
    [InlineData("walk_knee", "the left knee bent 40 degrees the wrong way, no body's goes past 15", "frames ")]
    [InlineData("glitch", "RightArm turns 70 degrees in one frame and back", "frames 11 to 12")]
    [InlineData("poses", " turns 35 degrees in one frame, and 5 more joints", "frames 14 to 15")]
    [InlineData("cut", "RightArm turns 70 degrees in one frame,", "frames 11 to 12")]
    [InlineData("shake", "RightArm shakes, 20 degrees to and fro in every frame", "frames 0 to 30")]
    public void A_fault_of_each_kind_is_found_with_its_frames(string clip, string fault, string when)
    {
        var text = Check("walker:" + clip);
        Has("broken in ", text);
        Has(fault, text);
        Has(when, text);
    }

    // Past a body's limit it is broken, past what is usual advice; a neck that is meant to go further says so with its reason.
    [Fact]
    public void A_head_bent_too_far_is_broken_unless_its_own_limit_allows_it()
    {
        foreach (var (name, far) in new[] { ("nod_back", 110), ("nod_up", 70) })
            _game.Write($"assets/walker/{name}.anim", MotionTests.Clip("fps=30 end=30", ("Neck", $"r 0 0 0 0; r 15 {-far / 2} 0 0; r 30 0 0 0"), ("Head", $"r 0 0 0 0; r 15 {-far / 2} 0 0; r 30 0 0 0")));
        var back = Check("walker:assets/walker/nod_back.anim");
        Has("the head bent back 110 degrees, no body's goes past 100, most at 15, frames ", back);
        Has("broken in 1 place", back);
        var up = Check("walker:assets/walker/nod_up.anim");
        Has("strained in 1 place; no fault besides", up);
        Has("strained, as advice, no joint of these is broken: the head bent back 70 degrees, usual up to 60", up);

        var strict = With("[motion walker:*nod_up*]\nstrained = fault", () => Check("walker:assets/walker/nod_up.anim"));
        Has("broken in 1 place", strict);
        Has("the head bent back 70 degrees, usual up to 60", strict);
        Assert.DoesNotContain("strained", strict, StringComparison.Ordinal);
        Has("[motion] strained: `often`", With("[motion]\nstrained = often", () => _game.Call("check", ["walker:nod", "through=false"]).Text));

        var own = With("[motion walker:*nod_back*]\nlimits = neck.back 120 (a long neck)", () => Check("walker:assets/walker/nod_back.anim"));
        Has("nothing broken", own);
        Has("limits of its own (art.cfg [motion] limits): neck.back 120 (a long neck)", own);
        foreach (var (limits, why) in new[] { ("neck.back 120", "the reason is needed"), ("neck.back 120 ( )", "the reason is needed"), ("tail.back 120 (long)", "`tail.back` is no limit") })
            Has(why, With($"[motion]\nlimits = {limits}", () => _game.Call("check", ["walker:nod", "through=false"]).Text));
    }

    [Fact]
    public void A_joint_is_looked_at_between_two_frames_as_well()
    {
        // From one shoulder to the other the short way is round the back: the file has 98 degrees at most.
        _game.Write("assets/walker/between.anim", MotionTests.Clip("fps=30 end=30", ("Head", "r 0 0 0 0; r 14 0 98 0; r 15 0 -98 0; r 30 0 0 0")));
        var text = Check("walker:assets/walker/between.anim");
        Has("the head turned 180 degrees", text);
        Has("most at 14.5", text);
    }

    [Fact]
    public void A_foot_that_turns_on_its_ball_does_not_slide()
    {
        // About the front of the sole, 0.15 m ahead of the joint; and the same with nothing that stands still.
        _game.Write("assets/walker/pivot.anim", MotionTests.Clip("fps=30 end=30", ("LeftFoot", "r 0 0 0 0; r 30 0 0 0"), ("Head", "r 0 0 0 0; r 15 15 0 0; r 30 0 0 0"),
            ("LeftUpLeg", string.Join("; ", Enumerable.Range(0, 7).Select(i => i * 5).Select(f => { var a = f * 2f * MathF.PI / 180f; return FormattableString.Invariant($"r {f} 0 {f * 2} 0; t {f} {-0.15f * MathF.Sin(a):0.####} 0 {0.15f * (1f - MathF.Cos(a)):0.####}"); })))));
        Assert.DoesNotContain("slides", Check("walker:assets/walker/pivot.anim"));
        _game.Write("assets/walker/drag.anim", MotionTests.Clip("fps=30 end=30", ("LeftUpLeg", "t 0 0 0 0; t 30 0.12 0 0")));
        Has("the left foot slides 12 cm", Check("walker:assets/walker/drag.anim"));
    }

    // The game draws him 1 cm in the ground all the time: what sinks is told from where he stands. In it by more than a
    // foot may be is no ground of his.
    [Theory]
    [InlineData(-0.01f, -0.05f, "the left foot sinks 5 cm into the ground, frames 1")]
    [InlineData(0.01f, -0.05f, "the left foot sinks 5 cm into the ground, frames 1")]
    [InlineData(-0.04f, 0f, "the right foot sinks 4 cm into the ground, frames 0 to 39")]
    public void A_take_has_its_ground_where_his_feet_stand_still(float drawn, float dip, string expected)
    {
        // Now one foot is the lower, now the other, by a hair.
        var breath = string.Join("; ", Enumerable.Range(0, 10).Select(f => $"t {f} 0 {(f % 2 == 0 ? "0.0002" : "-0.0002")} 0"));
        _game.Write("assets/walker/taken.anim", MotionTests.Clip("fps=30 end=39 travels=#true", ("Hips", FormattableString.Invariant($"t 0 0 {drawn} 0")), ("LeftUpLeg", breath + FormattableString.Invariant($"; t 25 0 {dip} 0; ") + breath.Replace("t ", "t 3", StringComparison.Ordinal))));
        Has(expected, Check("walker:assets/walker/taken.anim"));
    }

    [Fact]
    public void A_limit_is_the_games_to_set_and_feet_may_be_its_own()
    {
        Assert.DoesNotContain("slides", With("[motion walker:walk_*]\nslide = 40", () => Check("walker:walk_skid")));
        var text = With("[motion walker]\nfeet = game", () => Check("walker:walk_skid"));
        Assert.DoesNotContain("slides", text);
        Has("; the feet not judged: walker:walk", With("[motion walker]\nfeet = game", () => Check("walker:walk*")));
        Has("not known: whether the feet slide or sink: the game puts them on the ground itself", text);
    }

    [Theory]
    [InlineData("walk_stiff", "the chest turns less against the hips: 0 deg, they 40 deg")]
    [InlineData("walk_stoop", "leans further forward: ")]
    [InlineData("walk_palm", "the right palm is turned further against the elbow: 130 deg, they 0 deg")]
    public void What_the_approved_ones_do_otherwise_is_told_with_both_numbers(string clip, string expected)
    {
        var text = With("[approved]\nwalks = walker:walk", () => Check("walker:" + clip));
        Assert.Matches("unlike its kind in [0-9]+ things?; no fault besides\nunlike walker:walk: ", text);
        Has(expected, text);
        Has("like the approved ones", Check("walker:" + clip));          // and without them it is not known
    }

    [Fact]
    public void An_approved_one_passes_and_its_faults_are_told_as_such()
    {
        var text = With("[approved]\nwalks = walker:walk_*", () => Check("walker:walk_skid"));
        Has("walker:walk_skid: nothing broken, and approved\nno fault here, though it is approved: ", text);
        Has("not known: whether it is still as it was accepted", text);
    }

    [Fact]
    public void A_changed_one_is_held_against_what_was_accepted()
    {
        var path = Path.Combine(_game.Root, "assets/walker/walk.anim");
        var was = File.ReadAllText(path);
        try
        {
            File.WriteAllText(path, Walk("root_speed=0.5", chest: 0f));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
            var text = With("[approved]\nwalks = walker:walk@HEAD", () => Check("walker:walk"));
            Has("broken in 2 places", text);
            Has("unlike walker:walk@HEAD: the chest turns less", text);
            Has("broken in 2 places that wasn't before", Check("walker:walk", "since=HEAD"));
        }
        finally { File.WriteAllText(path, was); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(4)); }
        Has("nothing broken that wasn't before", Check("walker:walk", "since=HEAD"));
        Has("(2 there already)", Check("walker:walk_skid", "since=HEAD"));
    }

    [Fact]
    public void What_half_of_the_approved_ones_do_is_no_fault()
    {
        _game.Write("assets/walker/skid_too.anim", Walk("root_speed=0.5"));
        var text = With("[approved]\nwalks = walker:walk_skid", () => Check("walker:assets/walker/skid_too.anim"));
        Has("nothing broken\nlike walker:walk_skid\nno fault here, it is so in walker:walk_skid: ", text);
        // A draft of the name of an approved one is not the approved one.
        _game.Write("tries/walk.anim", Walk("root_speed=0.5"));
        Has("broken in 2 places", With("[approved]\nwalks = walker:walk", () => Check("walker:tries/walk.anim")));
    }

    [Fact]
    public void All_of_a_meshs_clips_at_once_with_what_could_not_be_looked_at()
    {
        var text = _game.Call("check", "walker:walk*", "walker:jump", "through=false").Text;
        Has("walker:jump: NOT LOOKED AT: ", text);
        Has("walker:walk_skid: broken in 2 places", text);
        Has("nothing broken, but not known whether it is like the approved ones: none of its kind to hold it against: walker:walk, ", text);
        Assert.Equal((2, 1, 0), (_game.Call("check", "walker:walk", "walker:jump", "through=false").Code, _game.Call("check", "walker:walk*", "through=false").Code, _game.Call("check", "walker:walk", "through=false").Code));
        Assert.True(_game.Call("check", "walker:jump").Failed);
        // A clip and a mesh in one call: each its own check.
        var both = _game.Call("check", "walker:walk", "walker", "through=false");
        Assert.False(both.Failed, both.Text);
        Has("walker:walk", both.Text);
        Assert.Matches("(?m)^walker: ", both.Text);
        Assert.True(_game.Call("check", "walker:walk", "clip=nod").Failed);
    }

    [Fact]
    public void An_arm_in_the_body_is_found_and_one_beside_it_is_not()
    {
        _game.Write("assets/limbs.mesh", RigTests.Tubes(clips: "    clip beside \"limbs/beside.anim\"\n    clip inside \"limbs/inside.anim\"\n    clip deeper \"limbs/deeper.anim\"\n"));
        // The upper arm hangs 0.2 m beside a trunk 0.1 m thick; turned in, the forearm lies in it by half.
        _game.Write("assets/limbs/beside.anim", MotionTests.Clip("fps=30 end=20", ("LeftArm", "r 0 0 0 0; r 20 0 0 20")));
        _game.Write("assets/limbs/inside.anim", MotionTests.Clip("fps=30 end=20", ("LeftForeArm", "r 0 0 0 0; r 6 0 0 -55; r 20 0 0 -55")));
        _game.Write("assets/limbs/deeper.anim", MotionTests.Clip("fps=30 end=20", ("LeftForeArm", "r 0 0 0 0; r 6 0 0 -65; r 20 0 0 -65")));
        // Both at once: one's fault doesn't stand for the other's.
        var both = _game.Call("check", "limbs:inside", "limbs:deeper").Text;
        Has("limbs:inside: broken", both);
        Has("limbs:deeper: broken", both);
        string Of(string clip) => _game.Call("check", "limbs:" + clip).Text;
        Assert.DoesNotContain("goes ", Of("beside"));
        Has("cm into the body", Of("inside"));
        Has("cm2 of it seen", Of("inside"));
        var shown = _game.Call("check", "limbs:inside", "picture=true");
        Assert.Equal(1, shown.Code);
        Assert.True(File.Exists(Assert.Single(shown.Pictures)));
        Assert.False(_game.Call("edit", "limbs", "do=weights points near:0.2,1.075,0.04,0.06 smooth=1", "picture=false").Failed);
        Has("of this mesh as it is not saved", Of("inside"));
        _game.Call("edit", "limbs", "undo=all", "picture=false");
    }
}
