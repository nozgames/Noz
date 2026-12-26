//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clip's step `pose`: that a hand is where the words put it and stays there, that it is few keys on the
//  layer a user edits, that what the user changed stays when the words are run again, and that the other
//  steps take a pose along. On the doll of boxes, 1.7 m high, arms of half a metre that hang.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class PoseTests : IDisposable
{
    private const string Up = "pose at 0.4s | hand_r to Head -0.25 -0.1 0.2 | at 0.7s hold | at 0.9s off";
    private readonly TestGame _game = new();

    public PoseTests()
    {
        // A staff of 1.2 m through the right hand, along the way he looks.
        var staff = TestGame.Box(0.03f).Replace("-0.5 ", "-0.015 ", StringComparison.Ordinal).Replace(" 0.5 ", " 0.015 ", StringComparison.Ordinal).Replace(" 0.5\n", " 0.6\n", StringComparison.Ordinal).Replace(" -0.5\n", " -0.6\n", StringComparison.Ordinal);
        _game.Write("assets/staff.mesh", staff);
        _game.Write("assets/doll.mesh", MotionTests.Figure("    clip sway \"doll/sway.anim\"\n    clip swing \"doll/swing.anim\"\n")
            .Replace("clips {", "props {\n    prop staff \"staff.mesh\" bone=RightHand\n}\nclips {", StringComparison.Ordinal));
        _game.Write("assets/doll/sway.anim", MotionTests.Clip("fps=30 end=30 loop=#true", ("Spine", "r 0 0 0 0; r 15 12 10 0; r 30 0 0 0"), ("LeftArm", "r 0 0 0 0; r 15 20 0 0; r 30 0 0 0")));
        // The right hand goes from his chest forward and back, what it holds upright.
        _game.Write("assets/doll/swing.anim", MotionTests.Clip("fps=30 end=40", ("RightArm", "r 0 -20 0 0; r 20 -45 0 0; r 40 -20 0 0"), ("RightForeArm", "r 0 -70 50 0; r 20 -60 60 0; r 40 -70 50 0"), ("Spine", "r 0 0 0 0; r 20 5 20 0; r 40 0 0 0")));
    }

    public void Dispose() => _game.Dispose();

    private string Clip(string clip, string steps, params string[] more)
    {
        var answer = _game.Call("clip", [clip, "do=" + steps, "picture=false", .. more]);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    private string Fails(string steps)
    {
        var answer = _game.Call("clip", "doll:sway", "do=" + steps, "picture=false");
        Assert.True(answer.Failed, answer.Text);
        return answer.Text;
    }

    private Take Take(string clip, string at = "") => _game.Studio.Model("doll" + at, _game.Root).Take(clip);

    // Every joint's frame in model space.
    private static Matrix4x4[] At(Take take, float frame)
    {
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(frame / take.Fps, pose, new JointPose[pose.Length]);
        var (world, skin) = (new Matrix4x4[pose.Length], new Matrix4x4[pose.Length]);
        take.Mesh.ComputeSkin(pose, world, skin);
        return world;
    }

    private static Vector3 Of(Take take, float frame, string joint) => At(take, frame)[Array.IndexOf(take.Mesh.JointNames.ToArray(), joint)].Translation;
    private static void Near(Vector3 a, Vector3 b, float within = 0.012f) => Assert.True(Vector3.Distance(a, b) < within, $"{a} and {b}: {Vector3.Distance(a, b) * 100f:0.0} cm");

    [Fact]
    public void A_clip_written_out_as_words_and_played_again_is_the_same_motion()
    {
        var file = Path.Combine(_game.Root, "swing.pose");
        var answer = _game.Call("clip", "doll:swing", "words=" + file);
        Assert.False(answer.Failed, answer.Text);
        var text = File.ReadAllText(file);
        Assert.Contains("hand_r to chest", text);
        // Few moments, and at each only what changed: the feet stand all the while.
        Assert.InRange(text.Split('\n').Count(l => l.StartsWith("at ", StringComparison.Ordinal)), 3, 12);
        Assert.Equal(1, text.Split('\n').Count(l => l.Contains("foot_l", StringComparison.Ordinal)));
        Clip("doll:again", "pose " + file.Replace('\\', '/'), "from=rest", "save=true");
        var (was, now) = (Take("swing"), Take("again"));
        Assert.Equal(was.Last, now.Last);
        for (var f = 0; f <= 40; f += 2)
            foreach (var joint in new[] { "RightHand", "LeftHand", "RightForeArm", "Head", "LeftFoot" }) Near(Of(was, f, joint), Of(now, f, joint), 0.045f);
        Assert.True(_game.Call("clip", "doll:swing", "words=" + file).Failed);
    }

    [Fact]
    public void Elbows_a_flat_foot_and_the_side_of_a_staff_are_said_as_one_would()
    {
        Clip("doll:sway", "pose at 0.4s | hands to chest 0.3 0 0.3 | elbows out | knees out ahead | at 0.9s off");
        var up = At(Take("sway"), 12);
        Vector3 On(Matrix4x4[] at, string joint) => at[Array.IndexOf(Take("sway").Mesh.JointNames.ToArray(), joint)].Translation;
        Assert.True(On(up, "LeftForeArm").X > On(up, "LeftHand").X - 0.02f && On(up, "RightForeArm").X < On(up, "RightHand").X + 0.02f);
        // In the air, toes down; then flat on the ground where they are.
        _game.Write("assets/doll/sway.anim", MotionTests.Clip("fps=30 end=30", ("Hips", "t 0 0 0.2 0"), ("LeftFoot", "r 0 40 0 0"), ("RightFoot", "r 0 40 0 0")));
        Clip("doll:sway", "pose at 0.5s | feet to ground | hips by 0 -0.2 0");
        var flat = At(Take("sway"), 15);
        foreach (var foot in new[] { "LeftFoot", "RightFoot" })
        {
            Assert.Equal(0.05f, On(flat, foot).Y, 0.01f);
            var sole = Vector3.TransformNormal(Vector3.UnitZ, flat[Array.IndexOf(Take("sway").Mesh.JointNames.ToArray(), foot)]);
            Assert.True(MathF.Abs(Vector3.Normalize(sole).Y) < 0.03f, $"{sole}");
        }
        // The staff runs ahead: one palm faces up under it, the other down over it.
        float Palm(string way)
        {
            _game.Call("clip", "doll:swing", "undo=all", "picture=false");
            Clip("doll:swing", $"pose at 0.5s | hand_l on staff 0.2 ahead, palm {way}");
            var at = At(Take("swing"), 15);
            var staff = On(at, "RightHand");
            return On(at, "LeftHand").Y - staff.Y;
        }
        Assert.True(Palm("up") < Palm("down"), $"{Palm("up")} {Palm("down")}");
    }

    [Fact]
    public void A_figure_that_wears_items_has_clips_of_its_own()
    {
        _game.Write("assets/hat.mesh", "version 1\nparent \"doll.mesh\"\npalette paint\nvertices {\n    v -0.1 1.7 0 { w Head 1 }\n    v 0.1 1.7 0 { w Head 1 }\n    v 0 1.8 0 { w Head 1 }\n}\nfaces {\n    f 0 1 2 gradient=red\n}\n");
        _game.Write("assets/guard.mesh", "version 1\nparent \"doll.mesh\"\npalette paint\nclips {\n    clip sway \"doll/sway.anim\"\n}\nitems {\n    item \"hat.mesh\"\n}\n");
        var answer = _game.Call("clip", "guard:salute", "from=sway", "do=" + Up, "save=true", "picture=false");
        Assert.False(answer.Failed, answer.Text);
        var kit = File.ReadAllText(Path.Combine(_game.Root, "assets/guard.mesh"));
        Assert.Contains("clip salute", kit);
        Assert.Contains("item \"hat.mesh\"", kit);
        Assert.DoesNotContain("vertices", kit);
        Assert.DoesNotContain("salute", File.ReadAllText(Path.Combine(_game.Root, "assets/doll.mesh")));
        var take = _game.Studio.Model("guard", _game.Root).Take("salute");
        Near(Of(take, 12, "Head") + new Vector3(-0.25f, -0.1f, 0.2f), Of(take, 12, "RightHand"));
    }

    [Fact]
    public void A_hand_goes_where_it_is_told_stays_there_and_comes_back()
    {
        var file = Path.Combine(_game.Root, "assets/doll/sway.anim");
        var was = Take("sway");
        var text = Clip("doll:sway", Up);
        var now = Take("sway");
        Assert.Contains("RightArm", text);
        Near(Of(now, 12, "Head") + new Vector3(-0.25f, -0.1f, 0.2f), Of(now, 12, "RightHand"));
        // The head goes on swaying and takes the hand along: it is where it was on the head.
        Vector3 On(int frame) { Matrix4x4.Invert(At(now, frame)[Array.IndexOf(now.Mesh.JointNames.ToArray(), "Head")], out var head); return Vector3.Transform(Of(now, frame, "RightHand"), head); }
        for (var f = 13; f <= 21; f++) Near(On(12), On(f));
        foreach (var f in new[] { 0, 5, 6, 27, 30 }) Near(Of(was, f, "RightHand"), Of(now, f, "RightHand"), 0.001f);
        // What was not named moves as before.
        for (var f = 0; f <= 30; f += 3) Near(Of(was, f, "LeftHand"), Of(now, f, "LeftHand"), 0.0005f);
        // Few keys, at the moments, on the layer of the user; the clip under them is as it was.
        // One joint after the other: the upper arm is there first, the hand at the moment, and out of the hold so too.
        Assert.Equal([6f, 11f, 21f, 26f], now.File.Edits.Find("RightArm")!.Rotation.Select(k => k.Frame));
        Assert.Equal([7f, 12f, 22f, 27f], now.File.Edits.Find("RightForeArm")!.Rotation.Select(k => k.Frame));
        Assert.All(now.File.Edits.Bones, b => Assert.StartsWith("Right", b.Name));
        Assert.Equal(was.File.Bones.Select(b => (b.Name, b.Rotation.Count)), now.File.Bones.Select(b => (b.Name, b.Rotation.Count)));
        Clip("doll:sway", "pose off", "save=1");
        Assert.DoesNotContain("posed", File.ReadAllText(file));
        Assert.True(Take("sway").File.Edits.IsEmpty);
    }

    [Fact]
    public void What_the_user_moved_stays_when_the_words_are_run_again()
    {
        var file = Path.Combine(_game.Root, "assets/doll/sway.anim");
        Clip("doll:sway", Up, "save=1");
        var clip = AnimFile.Load(file);
        // As the editor writes it: one key turned, one moved to another frame.
        File.WriteAllText(file, AnimFile.WithEdits(File.ReadAllText(file), clip.Edits.WithKey("RightForeArm", AnimChannel.Rotation, 12, new Vector3(0, 70, 0)).Retimed("RightArm", 21, 23)));
        var text = Clip("doll:sway", Up.Replace("-0.25", "-0.3", StringComparison.Ordinal));
        Assert.Contains("changed by hand since, and left so", text);
        Assert.Contains("RightForeArm at 12", text);
        Assert.Contains("RightArm at 21 (gone)", text);
        var edits = Take("sway").File.Edits;
        Assert.Equal(new Vector3(0, 70, 0), edits.Key("RightForeArm", AnimChannel.Rotation, 12)!.Value.Value);
        Assert.False(edits.HasKey("RightArm", AnimChannel.Rotation, 21));
        Assert.True(edits.HasKey("RightArm", AnimChannel.Rotation, 23));
        // And again: it does not forget.
        Assert.Contains("RightForeArm at 12", Clip("doll:sway", Up));
        Assert.DoesNotContain("changed by hand", Clip("doll:sway", Up + " anew"));
        var now = Take("sway");
        Near(Of(now, 12, "Head") + new Vector3(-0.25f, -0.1f, 0.2f), Of(now, 12, "RightHand"));
    }

    [Fact]
    public void Keys_the_user_had_before_the_pose_come_back_when_it_goes()
    {
        var file = Path.Combine(_game.Root, "assets/doll/sway.anim");
        File.WriteAllText(file, AnimFile.WithEdits(File.ReadAllText(file), AnimEdits.Empty.WithKey("RightArm", AnimChannel.Rotation, 12, new Vector3(-30, 0, 0)).WithKey("RightArm", AnimChannel.Rotation, 0, default)));
        var was = Take("sway").File.Edits;
        Clip("doll:sway", Up);
        Assert.NotEqual(new Vector3(-30, 0, 0), Take("sway").File.Edits.Key("RightArm", AnimChannel.Rotation, 12)!.Value.Value);
        Clip("doll:sway", "pose off");
        Assert.True(was.SameAs(Take("sway").File.Edits), string.Join("; ", Take("sway").File.Edits.Bones.SelectMany(b => b.Rotation.Select(k => $"{b.Name} {k.Frame} {k.Value}").Concat(b.Translation.Select(k => $"{b.Name} t {k.Frame} {k.Value}")))));
    }

    [Fact]
    public void A_clip_made_again_from_another_keeps_what_was_changed_by_hand()
    {
        Clip("doll:hail", Up, "from=sway", "save=1");
        var file = Path.Combine(_game.Root, "assets/doll/hail.anim");
        var count = AnimFile.Load(file).Edits.KeyCount;
        File.WriteAllText(file, AnimFile.WithEdits(File.ReadAllText(file), AnimFile.Load(file).Edits.WithKey("RightForeArm", AnimChannel.Rotation, 12, new Vector3(0, 70, 0))));
        Assert.Contains("RightForeArm at 12", Clip("doll:hail", Up, "from=sway"));
        var edits = Take("hail").File.Edits;
        Assert.Equal(new Vector3(0, 70, 0), edits.Key("RightForeArm", AnimChannel.Rotation, 12)!.Value.Value);
        Assert.InRange(edits.KeyCount, count - 2, count + 2);
    }

    [Fact]
    public void The_second_hand_stays_on_what_the_first_one_moves()
    {
        var text = Clip("doll:swing", "pose at 0 | hand_l on staff 0.2 up");
        var now = Take("swing");
        Vector3 On(int frame) { Matrix4x4.Invert(At(now, frame)[Array.IndexOf(now.Mesh.JointNames.ToArray(), "RightHand")], out var hand); return Vector3.Transform(Of(now, frame, "LeftHand"), hand); }
        var first = On(0);
        Assert.True(first.Z is > 0.1f and < 0.3f, $"{first}: {text}");
        Assert.True(new Vector2(first.X, first.Y).Length() < 0.12f, $"{first}");
        for (var f = 1; f <= 40; f++) Near(first, On(f));
        Assert.Contains("keep hand_l at its place", text);
        Assert.True(now.File.Edits.Frames().Length < 20, string.Join(" ", now.File.Edits.Frames()));
    }

    [Fact]
    public void The_other_steps_take_a_pose_along()
    {
        Clip("doll:sway", Up);
        var one = Take("sway");
        Clip("doll:sway", "mirror; marker top=12");
        var other = Take("sway");
        for (var f = 0; f <= 30; f += 3) Near(Of(one, f, "RightHand") * new Vector3(-1, 1, 1), Of(other, f, "LeftHand"), 0.004f);
        Assert.All(other.File.Edits.Bones, b => Assert.StartsWith("Left", b.Name));
        Assert.DoesNotContain("changed by hand", Clip("doll:sway", "pose off"));
        Assert.True(Take("sway").File.Edits.IsEmpty);

        Clip("doll:sway", "mirror; " + Up);
        one = Take("sway");
        Clip("doll:sway", "cut 3..30; length 2s; marker top=9");
        other = Take("sway");
        for (var f = 3; f <= 30; f += 3) Near(Of(one, f, "RightHand"), Of(other, f - 3, "RightHand"), 0.002f);
        // Its keys are known still: run again they give way.
        Assert.DoesNotContain("changed by hand", Clip("doll:sway", "pose at top | hand_r to Head -0.25 0.1 0.2"));
        Near(Of(Take("sway"), 9, "Head") + new Vector3(-0.25f, 0.1f, 0.2f), Of(Take("sway"), 9, "RightHand"));
    }

    [Fact]
    public void Turns_ways_and_moves_are_his_own()
    {
        // Turned to his left the left shoulder goes back; the feet stay where they are when the hips go down.
        Clip("doll:sway", "pose at 0 | hips by 0 -0.1 0 | chest turn left 30, lean ahead 20 | arm_r points out | head turn right 40");
        var (was, now) = (Take("sway", "@file"), Take("sway"));
        for (var f = 0; f <= 30; f += 5)
        {
            Near(Of(was, f, "LeftFoot"), Of(now, f, "LeftFoot"));
            Near(Of(was, f, "Hips") - new Vector3(0, 0.1f, 0), Of(now, f, "Hips"), 0.001f);
        }
        // A foot put elsewhere stays level, also under a leg that leans.
        var level = At(now, 0)[Array.IndexOf(now.Mesh.JointNames.ToArray(), "LeftFoot")];
        Clip("doll:sway", "pose off; pose at 0 | hips by 0 -0.1 0, lean left 6 | feet to ground 0.25 0 0.1");
        var there = At(Take("sway"), 0)[Array.IndexOf(now.Mesh.JointNames.ToArray(), "LeftFoot")];
        Near(new Vector3(0.25f, 0.05f, 0.1f), there.Translation);
        Near(Vector3.TransformNormal(Vector3.UnitZ, level), Vector3.TransformNormal(Vector3.UnitZ, there), 0.02f);
        Assert.True(Of(now, 0, "LeftArm").Z < Of(now, 0, "RightArm").Z - 0.1f);
        Assert.True(Of(now, 0, "Neck").Z > Of(was, 0, "Neck").Z + 0.03f);
        Near(Of(now, 0, "RightArm") + new Vector3(-0.25f, 0, 0), Of(now, 0, "RightForeArm"), 0.002f);

        // From where the clip has it; and both at once, outward.
        Clip("doll:sway", "pose off; pose at 0.5s | hand_l by 0 0.1 0.05");
        Near(Of(was, 15, "LeftHand") + new Vector3(0, 0.1f, 0.05f), Of(Take("sway"), 15, "LeftHand"), 0.002f);
        // A chest that is turned takes along what the hand moves from.
        Clip("doll:sway", "pose off; pose at 0.5s | chest turn left 40");
        var carried = Of(Take("sway"), 15, "LeftHand");
        Clip("doll:sway", "pose off; pose at 0.5s | chest turn left 40 | hand_l by 0 0.1 0.05");
        Near(carried + new Vector3(0, 0.1f, 0.05f), Of(Take("sway"), 15, "LeftHand"), 0.004f);
        Clip("doll:sway", "pose off; pose at 0.5s | hands to chest 0.3 0 0.3, elbow out");
        now = Take("sway");
        Near(Of(now, 15, "Spine2") + new Vector3(0.3f, 0, 0.3f), Of(now, 15, "LeftHand"), 0.002f);
        Near(Of(now, 15, "Spine2") + new Vector3(-0.3f, 0, 0.3f), Of(now, 15, "RightHand"), 0.002f);
    }

    [Fact]
    public void A_clip_is_made_from_rest_as_long_as_what_is_done_in_it()
    {
        Clip("doll:cheer", "pose at 0.5s | arms points up 20 out | at 1s | arms points out", "from=rest", "save=1");
        var now = Take("cheer");
        Assert.Equal(30f, now.File.EndFrame);
        Assert.True(Of(now, 15, "LeftHand").Y > 1.85f);
        Near(new Vector3(0.7f, 1.45f, 0), Of(now, 30, "LeftHand"), 0.003f);
        Near(new Vector3(0.2f, 0.95f, 0), Of(now, 0, "LeftHand"), 0.003f);
    }

    [Fact]
    public void Feet_stand_while_the_hips_come_down_and_go_up_again()
    {
        Clip("doll:sway", "pose at 0.4s over 0.2s | hips by 0.04 -0.12 0 | at 0.7s off");
        var (was, now) = (Take("sway", "@file"), Take("sway"));
        Assert.True(Of(now, 12, "Hips").Y < Of(was, 12, "Hips").Y - 0.1f);
        for (var f = 0; f <= 30; f++)
            foreach (var foot in new[] { "LeftFoot", "RightFoot" }) Near(Of(was, f, foot), Of(now, f, foot), 0.016f);
    }

    [Fact]
    public void A_draft_is_compared_and_checked_beside_the_others_and_its_text_is_named_as_it_is_found()
    {
        Clip("doll:low", "pose at 0.4s | hips by 0 -0.1 0 | at 0.7s off", "from=sway");
        var beside = _game.Call("compare", "doll", "clip=sway", "with=low", "words=true");
        Assert.False(beside.Failed, beside.Text);
        Assert.Contains("against low", beside.Text);
        var check = _game.Call("check", "doll:sway,low", "picture=false").Text;
        Assert.DoesNotContain("calls of their own", check);
        Assert.Contains("doll:low", check);
        Directory.CreateDirectory(Path.Combine(_game.Root, "texts"));
        var words = _game.Call("clip", "doll:swing", "words=texts/swing.pose").Text;
        Assert.Contains("pose texts/swing.pose", words);
        Clip("doll:again", "pose texts/swing.pose", "from=rest");
    }

    [Fact]
    public void What_does_not_go_is_said_with_what_does()
    {
        Assert.Contains("ahead", Fails("pose at 0.3s | hand_r to Head 0.1 0 0, palm forwards"));
        Assert.Contains("hand_l, hand_r", Fails("pose at 0.3s | paw to Head 0.1 0 0"));
        Assert.Contains("three numbers", Fails("pose at 0.3s | hand_r to Head up"));
        Assert.Contains("no `hat`", Fails("pose at 0.3s | hand_r to hat 0 0 0"));
        Assert.Contains("the clip ends at 1s", Fails("pose at 3s | hand_r to Head 0.1 0 0"));
        Assert.Contains("a moment comes first", Fails("pose hand_r to Head 0.1 0 0"));
        Assert.Contains("no pose", Fails("pose off"));
        var far = Clip("doll:sway", "pose at 0.3s | hand_r to Head 0 0.8 0");
        Assert.True(far.Contains("cm short of its place", StringComparison.Ordinal) && far.Contains("the arm is 50 cm long", StringComparison.Ordinal), far);
    }

    // One hand on the staff the other holds is a grip; the arm straight across it is through it.
    [Fact]
    public void An_arm_through_the_staff_the_other_hand_holds_is_told_by_check_and_a_hand_on_it_is_not()
    {
        string Across(string steps)
        {
            Clip("doll:swing", steps);
            return _game.Call("check", "doll:swing", "through=true").Text;
        }
        Assert.DoesNotContain("the other hand holds", Across("pose at 0 | hand_l on staff 0.2 up"));
        Assert.Contains("the left forearm goes through the staff the other hand holds, frames ", Across("pose at 0 | hand_l to hand_r 0.2 0.15 0 | at 0.5s | hand_l to hand_r -0.2 0.15 0 | at 1s | hand_l to hand_r 0.2 0.15 0"));
    }

    [Fact]
    public void Parts_go_at_times_of_their_own_in_one_text()
    {
        const string Body = "at 0.2s | chest turn right 30 | at 0.5s off", Arm = "at 0.4s | hand_l to Head 0.25 -0.1 0.2 | at 0.8s off";
        // As the two laid over each other by hand.
        Clip("doll:two", $"pose body: {Body}; pose arm: {Arm}", "from=sway", "save=1");
        Clip("doll:sway", $"pose track body | {Body} | track arm | {Arm}");
        var (one, two) = (Take("sway"), Take("two"));
        for (var f = 0; f <= 30; f += 2) Near(Of(one, f, "LeftHand"), Of(two, f, "LeftHand"), 0.002f);
        // The arm is on its way while the chest goes back already, and the hand is where it was told to be.
        Assert.Equal(["pose/arm", "pose/body"], one.File.Posed.Select(p => p.Name).Where(n => !n.EndsWith("/was", StringComparison.Ordinal)));
        Near(Of(one, 12, "LeftHand"), Of(one, 12, "Head") + new Vector3(0.25f, -0.1f, 0.2f));
        // Run again with one track less, that one is gone; `off` takes all.
        var text = Clip("doll:sway", $"pose track arm | {Arm}");
        Assert.DoesNotContain("changed by hand", text);
        Assert.Equal(["pose/arm"], Take("sway").File.Posed.Select(p => p.Name).Where(n => !n.EndsWith("/was", StringComparison.Ordinal)));
        Clip("doll:sway", "pose off");
        Assert.Empty(Take("sway").File.Posed);
        for (var f = 0; f <= 30; f += 5) Near(Of(Take("sway"), f, "LeftHand"), Of(Take("sway", "@file"), f, "LeftHand"), 0.002f);
        Assert.Contains("names a moment", Fails($"pose track body | track arm | {Arm}"));
    }

    // How far a hand goes in each frame.
    private static float[] Steps(Take take, string joint, int from, int to) => [.. Enumerable.Range(from, to - from).Select(f => Vector3.Distance(Of(take, f, joint), Of(take, f + 1, joint)))];

    [Fact]
    public void What_hits_is_fastest_as_it_gets_there()
    {
        string Blow(string word) => $"pose at 0.3s | hand_r to chest -0.25 0.05 -0.1 | at 0.5s {word} | hand_r to chest -0.05 0 0.45 | at 0.8s hold";
        Clip("doll:soft", Blow(""), "from=rest", "save=1");
        Clip("doll:stop", Blow("hit"), "from=rest", "save=1");
        Clip("doll:past", Blow("hit through"), "from=rest", "save=1");
        Clip("doll:off", Blow("hit back"), "from=rest", "save=1");
        var soft = Steps(Take("soft"), "RightHand", 9, 15);
        Assert.True(soft[^1] < 0.6f * soft.Max(), "a moment is slowed down into");
        foreach (var clip in new[] { "stop", "past", "off" })
        {
            var way = Steps(Take(clip), "RightHand", 9, 15);
            Assert.True(way[^1] >= 0.95f * way.Max() && way[^1] > 1.5f * way.Average(), $"{clip}: {string.Join(' ', way.Select(w => $"{w * 100f:0.0}"))}");
            // It is where it was told to be, when it was told to be there.
            Near(Of(Take(clip), 15, "RightHand"), Of(Take("soft"), 15, "RightHand"), 0.002f);
        }
        // With the chest and the hips behind it too: they don't stop before it lands.
        Clip("doll:whole", "pose at 0.3s | chest turn right 35 | hips turn right 10 | hand_r to chest -0.25 0.05 -0.1 | at 0.5s hit | chest turn left 30 | hips turn left 10 | hand_r to chest -0.05 0 0.45 | at 0.8s hold", "from=rest", "save=1");
        var whole = Steps(Take("whole"), "RightHand", 9, 15);
        Assert.True(whole[^1] >= 0.9f * whole.Max(), string.Join(' ', whole.Select(w => $"{w * 100f:0.0}")));
        // What `check` has to know of it stands in a marker.
        Assert.Contains("`marker hit=15`", Clip("doll:named", Blow("hit"), "from=rest"));
        Assert.DoesNotContain("knows a blow by its marker", Clip("doll:named", "marker hit=15; " + Blow("hit")));
        Assert.Contains("takes the force out of it", Clip("doll:late", Blow("hit") + "; follow", "from=rest"));
        // His feet stand while he goes on past it.
        Clip("doll:past2", "pose at 0.3s | chest turn right 35 | hips turn right 15 | hand_r to chest -0.25 0.05 -0.1 | at 0.5s hit through | chest turn left 30 | hips turn left 15 | hand_r to chest -0.05 0 0.45 | at 0.8s hold", "from=rest", "save=1");
        for (var f = 15; f <= 24; f++) Near(Of(Take("past2"), f, "LeftFoot"), Of(Take("past2"), 9, "LeftFoot"), 0.012f);
        float Ahead(string clip, int frame) => Of(Take(clip), frame, "RightHand").Z - Of(Take(clip), 15, "RightHand").Z;
        Assert.InRange(Steps(Take("stop"), "RightHand", 15, 24).Max(), 0f, 0.008f);
        Assert.True(Ahead("off", 17) < -0.01f);
        Assert.True(Vector3.Distance(Of(Take("past"), 17, "RightHand"), Of(Take("past"), 15, "RightHand")) > 0.02f);
        Near(Of(Take("past"), 24, "RightHand"), Of(Take("past"), 15, "RightHand"));
        Assert.Contains("hit through", Fails("pose at 0.3s bang | hand_r to chest 0 0 0.4"));
    }

    [Fact]
    public void A_foot_named_at_the_same_place_again_is_there_again()
    {
        // The hips are a few centimetres elsewhere at the end, and the foot isn't.
        // Lower from the start: his legs are straight as modelled, and reach nothing ahead of him.
        Clip("doll:step", "pose at 0 | foot_l to ground 0.12 0 0.2 | hips by 0 -0.03 0 | at 0.5s | foot_l to ground 0.12 0.1 0.35 | at 0.7s hold | at 1s | foot_l to ground 0.12 0 0.2 | hips by 0.03 -0.03 0.05 | at 1.3s hold", "from=rest", "save=1");
        var take = Take("step");
        Near(Of(take, 30, "LeftFoot"), Of(take, 0, "LeftFoot"), 0.004f);
        for (var f = 31; f <= 39; f++) Near(Of(take, f, "LeftFoot"), Of(take, 0, "LeftFoot"), 0.01f);
        // A step of a length is a step.
        Clip("doll:gone", "pose at 0 | foot_l to ground 0.12 0 0.2 | at 1s | foot_l to ground 0.12 0 0.2 | hips by 0 -0.03 0.4 | at 1.3s hold", "from=rest", "save=1");
        Assert.InRange(Of(Take("gone"), 30, "LeftFoot").Z - Of(Take("gone"), 0, "LeftFoot").Z, 0.35f, 0.45f);
    }

    [Fact]
    public void Plant_ends_a_foot_where_it_began()
    {
        const string Step = "pose follow 0 | at 0 | foot_l to ground 0.12 0 0.1 | at 0.3s hold | at 0.5s | foot_l to ground 0.12 0.12 0.15 | at 0.7s | foot_l to ground 0.12 0 0.12 | at 1.1s hold";
        Clip("doll:back", Step, "from=rest", "save=1");
        Assert.InRange(Of(Take("back"), 33, "LeftFoot").Z - Of(Take("back"), 0, "LeftFoot").Z, 0.015f, 0.025f);
        Clip("doll:back", "plant");
        Near(Of(Take("back"), 33, "LeftFoot"), Of(Take("back"), 0, "LeftFoot"), 0.004f);
    }
}
