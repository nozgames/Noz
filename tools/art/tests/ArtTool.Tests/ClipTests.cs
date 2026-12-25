//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clip: what its steps do to how a clip is played, that the user's own edits come along, what is said to be
//  broken by it, and the draft on its way into the file. The clips are written here, key by key.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using Xunit;

namespace ArtTool.Tests;

public sealed class ClipTests : IDisposable
{
    private const string Listed = "    clip wave \"doll/wave.anim\"\n    clip go \"doll/go.anim\"\n    clip sway \"doll/sway.anim\"\n    clip bow \"doll/bow.anim\"\n";
    // The right hand goes up, with a marker at its top; the user has bent the head and lifted the hips.
    private const string Edits = "edits {\n    bone Head {\n        r 10 0 0 0\n        r 20 30 0 0\n    }\n    bone RightHand {\n        r 12 0 40 0\n    }\n}\n";
    private readonly TestGame _game = new();

    public ClipTests()
    {
        _game.Write("assets/doll.mesh", MotionTests.Figure(Listed));
        _game.Write("assets/doll/wave.anim", MotionTests.Clip("fps=30 end=30", ("RightArm", "r 0 0 0 0; r 8 0 0 0; r 16 -150 0 0; r 30 -20 0 0"), ("LeftUpLeg", "r 0 0 0 0; r 30 20 0 10"))
            .Replace("bone RightArm", "markers {\n    marker top 16\n    marker right_hand 20\n}\nbone RightArm", StringComparison.Ordinal) + Edits);
        _game.Write("assets/doll/go.anim", MotionTests.Clip("fps=30 end=30", ("Hips", "t 0 0 0 0; t 30 0 0 3")));
        // Round and round once in 24 frames, and a little further.
        _game.Write("assets/doll/sway.anim", MotionTests.Clip("fps=30 end=33", ("Spine", string.Join("; ", Enumerable.Range(0, 34).Select(f => FormattableString.Invariant($"r {f} {20f * MathF.Sin(f * MathF.Tau / 24f):0.###} 0 {12f * MathF.Cos(f * MathF.Tau / 24f):0.###}"))))));
        _game.Write("assets/doll/bow.anim", MotionTests.Clip("fps=30 end=20 loop=#true", ("Spine", "r 0 0 0 0; r 10 40 0 0; r 20 0 0 0"), ("LeftUpLeg", "r 0 -30 0 0")));
        _game.Git("add", ".");
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a doll");
    }

    public void Dispose() => _game.Dispose();

    private Answer Clip(string clip, string steps, params string[] more) => Done(_game.Call("clip", [clip, "do=" + steps, "picture=false", .. more]));
    private static Answer Done(Answer answer) { Assert.False(answer.Failed, answer.Text); return answer; }
    private string File_(string name) => Path.Combine(_game.Root, "assets", "doll", name + ".anim");

    private Model Doll(string at = "") => _game.Studio.Model("doll" + at, _game.Root);

    // Where every joint is at a time, in model space.
    private static Vector3[] At(Model model, string clip, float time)
    {
        var take = model.Take(clip);
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(time, pose, new JointPose[pose.Length]);
        var (world, skin) = (new Matrix4x4[pose.Length], new Matrix4x4[pose.Length]);
        take.Mesh.ComputeSkin(pose, world, skin);
        return [.. world.Select(m => Vector3.Transform(new Vector3(0.05f, 0.1f, 0.02f), m))];
    }

    private static void Same(Vector3[] a, Vector3[] b, float within = 0.002f)
    {
        for (var j = 0; j < a.Length; j++) Assert.True(Vector3.Distance(a[j], b[j]) < within, $"joint {j}: {a[j]} and {b[j]}");
    }

    [Fact]
    public void A_cut_is_played_as_it_was_and_the_users_keys_come_along()
    {
        var file = File.ReadAllText(File_("wave"));
        var answer = Clip("doll:wave", "cut 6..22");
        Assert.Contains("a draft", answer.Text);
        Assert.Equal(file, File.ReadAllText(File_("wave")));
        var (was, now) = (Doll("@file"), Doll());
        Assert.Equal(16f, now.Take("wave").File.EndFrame);
        for (var f = 0; f <= 16; f++) Same(At(was, "wave", (f + 6) / 30f), At(now, "wave", f / 30f));
        var edits = now.Take("wave").File.Edits;
        Assert.Equal([4f, 14f], edits.Find("Head")!.Rotation.Select(k => k.Frame));
        Assert.Equal(new Vector3(30, 0, 0), edits.Find("Head")!.Rotation[1].Value);
        Assert.Equal([10f, 14f], now.Take("wave").File.Markers.Select(m => m.Frame));

        // A key outside goes, what it did inside stays; places by marker and in seconds.
        // A call that failed costs no good one, and an undo whose steps fail takes nothing.
        Assert.True(_game.Call("clip", "doll:wave", "do=cut 5..40", "picture=0").Failed);
        Assert.Contains("failed and left nothing to undo", _game.Call("clip", "doll:wave", "undo=1").Text);
        Assert.Contains("Nothing is taken back either", _game.Call("clip", "doll:wave", "undo=1", "do=cut 5..400").Text);
        Assert.Equal(16f, Doll().Take("wave").File.EndFrame);
        _game.Call("clip", "doll:wave", "undo=1");
        answer = Clip("doll:wave", "cut start..0.4s", "undo=1");
        Assert.Contains("taken back: `cut 6..22`", answer.Text);
        Assert.Contains("1 of the 3 keys edited by hand lay outside", answer.Text);
        Assert.Contains("without the markers", answer.Text);
        for (var f = 0; f <= 12; f++) Same(At(was, "wave", f / 30f), At(Doll(), "wave", f / 30f));

        Assert.Contains("0 to 12", _game.Call("clip", "doll:wave", "do=cut 5..40").Text);
        Assert.Contains("no marker `nowhere`", _game.Call("clip", "doll:wave", "do=cut nowhere..end").Text);
        Assert.Contains("None of the steps", _game.Call("clip", "doll:wave", "do=mirror", "do=fly").Text);
        Done(_game.Call("clip", "doll:wave", "undo=all"));
        Same(At(was, "wave", 0.7f), At(Doll(), "wave", 0.7f), 1e-5f);
    }

    [Fact]
    public void A_loop_finds_its_end_and_closes()
    {
        var answer = Clip("doll:sway", "loop");
        Assert.Contains("ends at frame 24 of 33", answer.Text);
        Assert.DoesNotContain("newly broken", answer.Text);
        var model = Doll();
        var take = model.Take("sway");
        Assert.True(take.Clip.Loop);
        Same(At(model, "sway", 0f), At(model, "sway", take.Clip.Duration), 1e-4f);

        // Kept as long as it is, it closes over the frames given.
        Clip("doll:sway", "loop end=keep over=10", "undo=1");
        model = Doll();
        Assert.Equal(33f, model.Take("sway").File.EndFrame);
        Same(At(model, "sway", 0f), At(model, "sway", 1.1f), 1e-4f);
        Same(At(Doll("@file"), "sway", 23f / 30f), At(model, "sway", 23f / 30f));
        Assert.Contains("loops now", _game.Call("compare", "doll", "clip=sway", "words=true").Text);

        // With the user's keys on it: they stay, and it closes all the same.
        Clip("doll:wave", "loop end=keep");
        model = Doll();
        Assert.Equal(3, model.Take("wave").File.Edits.KeyCount);
        Same(At(model, "wave", 0f), At(model, "wave", 1f), 1e-4f);
    }

    [Fact]
    public void Its_length_changes_without_a_new_key_or_marker_by_marker()
    {
        Clip("doll:wave", "length 0.5s");
        var (was, now) = (Doll("@file"), Doll());
        Assert.Equal(60f, now.Take("wave").Fps);
        Assert.Equal(was.Take("wave").File.Bones.Select(b => b.Rotation.Count), now.Take("wave").File.Bones.Select(b => b.Rotation.Count));
        Same(At(was, "wave", 0.8f), At(now, "wave", 0.4f));

        Clip("doll:wave", "length top=0.2s end=0.8s", "undo=1");
        now = Doll();
        var file = now.Take("wave").File;
        Assert.Equal(0.8f, file.Duration, 3);
        Assert.Equal(0.2f, file.Markers.Single(m => m.Name == "top").Frame / file.Fps, 2);
        Same(At(was, "wave", 16f / 30f), At(now, "wave", 0.2f), 0.01f);
        Same(At(was, "wave", 1f), At(now, "wave", 0.8f));
        Assert.Contains("stay in their order", _game.Call("clip", "doll:wave", "do=length top=0.5s end=0.4s").Text);
    }

    // The hips go aside over feet that should stand, and sink; and a wide stand to join.
    private void Skates()
    {
        _game.Write("assets/doll.mesh", MotionTests.Figure(Listed + "    clip skate \"doll/skate.anim\"\n    clip wide \"doll/wide.anim\"\n"));
        _game.Write("assets/doll/skate.anim", MotionTests.Clip("fps=30 end=30", ("Hips", "t 0 0 -0.03 0; t 30 0.12 -0.05 0"), ("Head", "r 0 0 0 0; r 30 20 0 0")));
        _game.Write("assets/doll/wide.anim", MotionTests.Clip("fps=30 end=30", ("LeftUpLeg", "r 0 0 0 14"), ("LeftFoot", "r 0 0 0 -14"), ("Hips", "t 0 0 -0.01 0"), ("Head", "r 0 0 0 0; r 30 10 0 0")));
    }

    [Fact]
    public void Planted_the_feet_stand_and_the_body_goes_on()
    {
        Skates();
        Assert.Contains("slides 12 cm", _game.Call("check", "doll:skate", "through=false").Text);
        var planted = Clip("doll:skate", "plant").Text;
        Assert.True(planted.Contains("nothing broken", StringComparison.Ordinal), planted);
        var (was, now) = (new Motion(_game.Studio.Game, Doll("@file"), Doll("@file").Take("skate"), ""), new Motion(_game.Studio.Game, Doll(), Doll().Take("skate"), ""));
        foreach (var foot in now.Feet)
        {
            Assert.True(foot.Low.Min() > -0.006f, $"{foot.Name} is {foot.Low.Min()} under the ground");
            for (var f = 0; f < now.Count; f++) Assert.True(Vector3.Distance(Motion.Flat(foot.Middle[f]), Motion.Flat(foot.Middle[0])) < 0.01f, $"{foot.Name} at {f}");
        }
        for (var f = 0; f < now.Count; f++) Assert.True(Vector3.Distance(was.At[f][0], now.At[f][0]) < 0.001f);
        Assert.Contains("the feet stand already", Clip("doll:skate", "plant").Text);
    }

    [Fact]
    public void Across_a_join_a_foot_steps_where_it_would_slide()
    {
        Skates();
        _game.Write("assets/doll/still.anim", MotionTests.Clip("fps=30 end=30", ("Head", "r 0 0 0 0; r 30 20 0 0")));
        var answer = Clip("doll:stepped", "join wide over=0.3s", "from=assets/doll/still.anim");
        Assert.Contains("the L foot steps", answer.Text);
        Assert.Contains("nothing broken", answer.Text);
        var take = Clips.Find(_game.Studio, Doll(), "stepped", _game.Root, out _);
        var left = new Motion(_game.Studio.Game, Doll(), take, "").Feet.Single(f => f.Side > 0);
        Assert.InRange(left.Low[21..30].Max(), 0.02f, 0.08f);
    }

    [Fact]
    public void A_fault_is_the_same_one_on_the_other_side()
    {
        _game.Write("assets/doll/lame.anim", MotionTests.Clip("fps=30 end=30", ("LeftUpLeg", "t 0 0 0 0; t 30 0.12 0 0")));
        Assert.Contains("was so before: the right foot slides 12 cm", Clip("doll:lame", "mirror", "from=assets/doll/lame.anim").Text);
    }

    [Fact]
    public void Markers_are_set_moved_and_taken_away()
    {
        Assert.Contains("markers: hit at frame 12, top at frame 18", Clip("doll:wave", "marker hit=0.4s top=18 right_hand=off").Text);
        Assert.Equal([("hit", 12f), ("top", 18f)], Doll().Take("wave").File.Markers.Select(m => (m.Name, m.Frame)));
        Clip("doll:wave", "cut hit..end");
        Assert.Equal(18f, Doll().Take("wave").File.EndFrame);
        Assert.Contains("no marker `hot`", _game.Call("clip", "doll:wave", "do=marker hot=off").Text);
        Assert.Contains("the frames 0 to 18", _game.Call("clip", "doll:wave", "do=marker hit=40").Text);
    }

    [Fact]
    public void Mirrored_the_users_keys_are_on_the_other_side_and_twice_is_nothing()
    {
        Assert.Contains("left and right changed over", Clip("doll:wave", "mirror").Text);
        var (was, now) = (Doll("@file"), Doll());
        var file = now.Take("wave").File;
        Assert.Equal(new Vector3(0, -40, 0), file.Edits.Find("LeftHand")!.Rotation.Single().Value);
        Assert.Null(file.Edits.Find("RightHand"));
        Assert.Contains(file.Markers, m => m.Name == "left_hand");
        var (left, right) = (now.Take("wave").Mesh.FindJoint("LeftHand"), now.Take("wave").Mesh.FindJoint("RightHand"));
        var (a, b) = (new Motion(_game.Studio.Game, was, was.Take("wave"), "").At[16][right], new Motion(_game.Studio.Game, now, now.Take("wave"), "").At[16][left]);
        Assert.True(Vector3.Distance(a with { X = -a.X }, b) < 0.002f);
        Clip("doll:wave", "mirror");
        for (var f = 0; f <= 30; f += 3) Same(At(was, "wave", f / 30f), At(Doll(), "wave", f / 30f), 0.004f);
    }

    [Fact]
    public void It_stands_or_travels()
    {
        Assert.Contains("root_speed, 3.0 m/s", Clip("doll:go", "in_place").Text);
        var motion = new Motion(_game.Studio.Game, Doll(), Doll().Take("go"), "");
        Assert.True(Vector3.Distance(motion.At[0][0], motion.At[^1][0]) < 0.001f);
        Assert.Equal(3f, Doll().Take("go").File.RootSpeed, 2);
        Clip("doll:go", "travel");
        Same(At(Doll("@file"), "go", 0.5f), At(Doll(), "go", 0.5f));
        Assert.Equal(0f, Doll().Take("go").File.RootSpeed);
        Assert.Contains("in_place first", _game.Call("clip", "doll:go", "do=travel 2").Text);
    }

    [Fact]
    public void A_layer_takes_the_bones_above_a_joint()
    {
        // Over a bow that goes round: the arms are the wave's, held at its end.
        var answer = Clip("doll:both", "layer wave from=Spine2", "from=bow");
        Assert.Contains("from Spine2 upward", answer.Text);
        var model = Doll();
        var take = Clips.Find(_game.Studio, model, "both", _game.Root, out _);
        var (bow, wave) = (model.Take("bow"), model.Take("wave"));
        JointPose Local(Take of, string joint, int frame) => of.Clip.GetFrame(frame)[of.Mesh.FindJoint(joint)];
        Assert.True(Quaternion.Dot(Local(take, "Spine", 10).Rotation, Local(bow, "Spine", 10).Rotation) > 0.99999f);
        Assert.True(Quaternion.Dot(Local(take, "RightArm", 14).Rotation, Local(wave, "RightArm", 14).Rotation) > 0.99999f);
        Assert.True(Quaternion.Dot(Local(take, "LeftUpLeg", 14).Rotation, Local(bow, "LeftUpLeg", 14).Rotation) > 0.99999f);
        // The one plays once, so both do, to its end, and the legs stay as they are in the clip they come from.
        Assert.Contains("which plays once, so this does: 1.00 s", answer.Text);
        for (var f = 0; f <= 30; f++)
        {
            var (made, legs) = (new Motion(_game.Studio.Game, model, take, "").At[f], new Motion(_game.Studio.Game, model, bow, "").At[f % 20]);
            foreach (var joint in new[] { "Hips", "LeftFoot", "RightFoot" }) Assert.True(Vector3.Distance(made[take.Mesh.FindJoint(joint)], legs[take.Mesh.FindJoint(joint)]) < 0.001f, $"{joint} at {f}");
        }
        Assert.Contains("no bone `Tail`", _game.Call("clip", "doll:both", "do=layer wave from=Tail").Text);

        // The user's keys on what is replaced are told to be gone.
        Assert.Contains("3 keys edited by hand on those bones are gone", Clip("doll:wave", "layer bow from=Spine2").Text);
    }

    [Fact]
    public void Two_are_joined_and_a_hard_join_is_found()
    {
        var answer = Clip("doll:wave", "join bow over=0.2s");
        var file = Doll().Take("wave").File;
        Assert.Equal(44f, file.EndFrame);
        Assert.Equal(3, file.Edits.KeyCount);
        Same(At(Doll("@file"), "wave", 0.5f), At(Doll(), "wave", 0.5f));
        Same(At(Doll(), "bow", 0.4f), At(Doll(), "wave", 24f / 30f + 0.4f));
        Assert.DoesNotContain("in one frame", answer.Text);
        answer = Clip("doll:wave", "join bow over=0", "undo=1");
        Assert.Matches("newly broken: LeftUpLeg turns \\d+ degrees in one frame, frames 29 to 30", answer.Text);
        // `check` says the same of it, and it is found at another rate than the bake's as well.
        Clip("doll:wave", "speed 0.8");
        Assert.Matches("LeftUpLeg turns \\d+ degrees in one frame, frames 29 to 30", _game.Call("check", "doll:wave", "through=false").Text);

        // On from where the first one stands.
        Assert.Contains("goes on where the first one is", Clip("doll:go", "join bow over=2").Text);
        Assert.InRange(new Motion(_game.Studio.Game, Doll(), Doll().Take("go"), "").At[^1][0].Z, 2.7f, 3.1f);
    }

    [Fact]
    public void A_split_makes_clips_that_save_lists()
    {
        var answer = Clip("doll:wave", "split raise=0..16 lower=16..30");
        Assert.Contains("save doll:raise doll:lower", answer.Text);
        Same(At(Doll("@file"), "wave", 0.8f), Played("lower", 0.8f - 16f / 30f));
        Assert.Contains("doll:raise saved", Done(_game.Call("save", "doll")).Text);
        var mesh = File.ReadAllText(Path.Combine(_game.Root, "assets/doll.mesh"));
        Assert.Equal(MotionTests.Figure(Listed + "    clip lower \"doll/lower.anim\"\n    clip raise \"doll/raise.anim\"\n"), mesh);
        Assert.Contains("lower", Doll().Clips);
        Assert.Empty(_game.Studio.Drafts.Unsaved());
        Assert.Contains("split comes last", _game.Call("clip", "doll:wave", "do=split a=0..5 b=5..9", "do=mirror").Text);

        Vector3[] Played(string clip, float time)
        {
            var take = Clips.Find(_game.Studio, Doll(), clip, _game.Root, out _);
            var pose = new JointPose[take.Mesh.JointCount];
            take.Sample(time, pose, new JointPose[pose.Length]);
            var (world, skin) = (new Matrix4x4[pose.Length], new Matrix4x4[pose.Length]);
            take.Mesh.ComputeSkin(pose, world, skin);
            return [.. world.Select(m => Vector3.Transform(new Vector3(0.05f, 0.1f, 0.02f), m))];
        }
    }

    [Fact]
    public void A_key_the_user_sets_meanwhile_goes_where_it_belongs()
    {
        Clip("doll:wave", "cut 6..22");
        Clip("doll:wave", "mirror");
        // In the editor, on the whole clip: another key at 18.
        File.WriteAllText(File_("wave"), File.ReadAllText(File_("wave")).Replace("r 20 30 0 0", "r 18 0 0 50\n        r 20 30 0 0", StringComparison.Ordinal));
        var answer = Done(_game.Call("save", "doll:wave"));
        Assert.Contains("done again", answer.Text);
        var saved = AnimFile.Load(File_("wave"));
        Assert.Equal(16f, saved.EndFrame);
        Assert.Equal([4f, 12f, 14f], saved.Edits.Find("Head")!.Rotation.Select(k => k.Frame));
        Assert.Equal(-50f, saved.Edits.Find("Head")!.Rotation[1].Value.Z, 2);

        // Saved, they are not done a second time.
        File.WriteAllText(File_("wave"), File.ReadAllText(File_("wave")).Replace("fps=30", "fps=24", StringComparison.Ordinal));
        Clip("doll:wave", "speed 2");
        Assert.Equal((48f, 16f), (Doll().Take("wave").Fps, Doll().Take("wave").File.EndFrame));

        // Another clip in its place: what the user made on it stays on top.
        answer = Clip("doll:wave", "speed 1", "from=bow", "undo=all");
        Assert.Contains("stay on top", answer.Text);
        Assert.NotNull(Doll().Take("wave").File.Edits.Find("Head"));
    }

    // ---- its joints ----

    [Fact]
    public void Keys_that_tremble_are_smoothed_where_they_do()
    {
        // The left arm goes up, and shakes by eight degrees on the way.
        _game.Write("assets/doll/wave.anim", MotionTests.Clip("fps=30 end=30", ("LeftArm", string.Join("; ", Enumerable.Range(0, 31).Select(f => $"r {f} {-3 * f + (f is > 12 and < 18 && f % 2 == 0 ? 8 : 0)} 0 0")))) + Edits);
        var before = At(Doll(), "wave", 0f);
        var answer = Clip("doll:wave", "smooth");
        Assert.Contains("LeftArm was 8 degrees off its way at frame", answer.Text);
        Same(before, At(Doll(), "wave", 0f));
        var file = Doll().Take("wave").File;
        Assert.Equal(2, file.Edits.Find("Head")!.Rotation.Length);
        // Asked for again there is little left; and what doesn't tremble is let be.
        Assert.Contains("degrees off its way", Clip("doll:wave", "smooth LeftArm 10..20 passes=2").Text);
        Assert.Contains("nothing trembles", Clip("doll:bow", "smooth 1..5").Text);
        Assert.Contains("1 to 50", _game.Call("clip", "doll:wave", "do=smooth passes=0").Text);
    }

    [Fact]
    public void A_roll_is_shared_by_the_arm_and_nothing_moves()
    {
        _game.Write("assets/doll/wave.anim", MotionTests.Clip("fps=30 end=10", ("RightArm", "r 0 0 0 40"), ("RightHand", "r 0 0 0 0; r 10 0 80 0")));
        var (before, take) = (At(Doll(), "wave", 1f / 3f), Doll().Take("wave"));
        var hand = Array.FindIndex(take.Mesh.JointNames, n => n == "RightHand");
        var answer = Clip("doll:wave", "untwist arm_r");
        Assert.Contains("RightHand had 80 degrees of it", answer.Text);
        var after = At(Doll(), "wave", 1f / 3f);
        // The hand is where it was and as it was; the upper arm rolled about itself.
        Assert.True(Vector3.Distance(before[hand], after[hand]) < 0.002f);
        var pose = new JointPose[take.Mesh.JointCount];
        take = Doll().Take("wave");
        take.Sample(1f / 3f, pose, new JointPose[pose.Length]);
        var roll = 2f * MathF.Atan2(MathF.Abs(pose[hand].Rotation.Y), MathF.Abs(pose[hand].Rotation.W)) * 180f / MathF.PI;
        Assert.InRange(roll, 10f, 30f);
        Assert.Contains("arm_l, arm_r", _game.Call("clip", "doll:wave", "do=untwist nose").Text);
    }

    [Fact]
    public void A_thigh_rolls_with_the_way_its_knee_bends_and_nothing_moves()
    {
        // The knee bends 40 degrees aside of where the kneecap looks; straight before and after it says nothing.
        _game.Write("assets/doll/wave.anim", MotionTests.Clip("fps=30 end=20", ("LeftLeg", "r 0 0 40 0; r 10 60 40 0; r 20 0 40 0")));
        var times = Enumerable.Range(0, 21).Select(f => f / 30f).ToArray();
        var before = times.Select(t => At(Doll(), "wave", t)).ToArray();
        var answer = Clip("doll:wave", "hinge");
        Assert.Contains("leg_l bent 34 degrees aside of its knee (frame 10), 0 now", answer.Text);
        var take = Doll().Take("wave");
        var thigh = Array.FindIndex(take.Mesh.JointNames, n => n == "LeftUpLeg");
        // A point beside each joint: where it is and how it is turned. The thigh alone is rolled.
        foreach (var (time, places) in times.Zip(before))
        {
            var after = At(Doll(), "wave", time);
            after[thigh] = places[thigh];
            Same(places, after, 0.001f);
        }
        foreach (var time in times)
        {
            var pose = new JointPose[take.Mesh.JointCount];
            take.Sample(time, pose, new JointPose[pose.Length]);
            Assert.Equal(40f, 2f * MathF.Atan2(pose[thigh].Rotation.Y, pose[thigh].Rotation.W) * 180f / MathF.PI, 1.5f);
        }
        Assert.Contains("nothing changed", Clip("doll:wave", "hinge").Text);
        Assert.Contains("arm_l, arm_r, leg_l, leg_r", _game.Call("clip", "doll:wave", "do=hinge nose").Text);
    }

    [Fact]
    public void It_has_more_frames_a_second_and_goes_round_when_it_is_told_to()
    {
        var times = new[] { 0f, 0.2f, 0.4f, 0.8f, 1f };
        var before = times.Select(t => At(Doll(), "wave", t)).ToArray();
        Clip("doll:wave", "fps 60");
        var take = Doll().Take("wave");
        Assert.Equal((60f, 60f, 32f), (take.Fps, take.Last, take.File.Markers[0].Frame));
        Assert.Equal([20f, 40f], take.File.Edits.Find("Head")!.Rotation.Select(k => k.Frame));
        foreach (var (time, pose) in times.Zip(before)) if (time is 0f or 0.4f or 0.8f or 1f) Same(pose, At(Doll(), "wave", time), 0.02f);
        // Only the word: no pose changes, and what does not fit is told.
        Assert.Contains("newly broken: the loop does not close", Clip("doll:wave", "loop on").Text);
        Assert.True(Doll().Take("wave").File.Loop);
    }

    // ---- several, and another's ----

    [Fact]
    public void Several_are_done_at_once_or_none()
    {
        var text = Done(_game.Call("clip", "doll:*")).Text;
        Assert.Contains("bow: 0.67 s, 20 frames, loops", text);
        Assert.Contains("wave: 1.00 s, 30 frames, plays once", text);
        text = Clip("doll:wave,bow", "speed 2").Text;
        Assert.Contains("2 drafts, not in their files yet: save doll", text);
        Assert.Equal((60f, 60f), (Doll().Take("wave").Fps, Doll().Take("bow").Fps));
        // The second has no marker to cut at: the first is as it was.
        var answer = _game.Call("clip", "doll:wave,bow", "do=cut start..top");
        Assert.True(answer.Failed);
        Assert.Contains("doll:bow: step 1: no marker `top`", answer.Text);
        Assert.Contains("None of them is changed", answer.Text);
        Assert.Equal(30f, Doll().Take("wave").Last);
        // It failed for both: an undo takes the good call of neither, and says so once.
        text = Done(_game.Call("clip", "doll:wave,bow", "undo=1")).Text;
        Assert.Equal(3, text.Split("failed and left nothing to undo").Length);
        Assert.Equal((60f, 60f), (Doll().Take("wave").Fps, Doll().Take("bow").Fps));
        Done(_game.Call("clip", "doll:wave,bow", "undo=1"));
        Assert.Equal((30f, 30f), (Doll().Take("wave").Fps, Doll().Take("bow").Fps));
    }

    [PictureFact]
    public void All_of_another_mesh_are_put_onto_this_one()
    {
        _game.Write("assets/giant.mesh", MotionTests.Figure("", 1.5f));
        _game.Write("assets/doll/layer.anim", "version 1\nanim fps=30 end=20 additive=bow\nedits {\n    bone Head {\n        r 0 10 0 0\n    }\n}\n");
        _game.Write("assets/doll.mesh", MotionTests.Figure(Listed + "    clip nod \"doll/layer.anim\"\n"));
        var text = Done(_game.Call("clip", "giant:*", "from=doll", "save=true")).Text;
        Assert.Contains("giant:wave: from doll:wave, put onto `giant` from doll, another skeleton", text);
        Assert.Contains("doll:nod is additive: left as it is", text);
        var giant = _game.Studio.Model("giant", _game.Root);
        Assert.Equal(["bow", "go", "sway", "wave"], giant.Clips.Order());
        Assert.Equal(16f, giant.Take("wave").File.Markers[0].Frame);
        Assert.True(File.Exists(Path.Combine(_game.Root, "assets/giant/wave.anim")));

        // How it is put on, and held against the skeleton it is from.
        var answer = Done(_game.Call("clip", "giant:wave", "from=doll:wave", "fit=feet=fk keep=Spine,Head fps=60", "source=true"));
        Assert.Equal(2, answer.Pictures.Count);
        Assert.Contains("held against its own skeleton: swung bones follow the source to", answer.Text);
        Assert.Equal(60f, _game.Studio.Model("giant", _game.Root).Take("wave").Fps);
        Assert.Contains("what is `legs=ik`", _game.Call("clip", "giant:wave", "from=doll:wave", "fit=legs=ik").Text);
        Assert.Contains("there is no `from`", _game.Call("clip", "giant:wave", "fit=feet=fk", "do=mirror").Text);
        Assert.Contains("nothing to hold it against", _game.Call("clip", "doll:wave", "from=bow", "source=true").Text);
    }

    [PictureFact]
    public void Before_and_after_are_seen()
    {
        var answer = _game.Call("clip", "doll:wave", "do=cut 6..22; loop");
        Assert.False(answer.Failed, answer.Text);
        Assert.True(Image.Load(Assert.Single(answer.Pictures)).Width > 500);
        Assert.Contains("saved to assets/doll/wave.anim", _game.Call("clip", "doll:wave", "do=speed 2", "save=true").Text);
        Assert.Contains("needs `from`", _game.Call("clip", "doll:wave").Text);
        Assert.Contains("has no clip `new` yet", _game.Call("clip", "doll:new", "do=mirror").Text);
    }
}
