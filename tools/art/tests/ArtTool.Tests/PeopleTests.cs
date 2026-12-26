//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip held against recorded people: made-up recordings of one habit (a thigh is raised with its knee bent as far), and clips that keep to it or not.
//

using System.Numerics;
using MeshConvert.Hands;
using MeshConvert.Joints;
using MeshConvert.Tests;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class PeopleTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public PeopleTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/walker.mesh"))) return;
        game.Write("assets/walker.mesh", MotionTests.Figure("    clip step \"walker/step.anim\"\n    clip kick \"walker/kick.anim\"\n"));
        game.Write("assets/walker/step.anim", MotionTests.Clip("fps=30 end=30", ("LeftUpLeg", "r 0 0 0 0; r 15 -70 0 0; r 30 0 0 0"), ("LeftLeg", "r 0 0 0 0; r 15 70 0 0; r 30 0 0 0")));
        game.Write("assets/walker/kick.anim", MotionTests.Clip("fps=30 end=30", ("LeftUpLeg", "r 0 0 0 0; r 15 -80 0 0; r 30 0 0 0")));
        for (var i = 1; i <= 10; i++) Record($"step_{i}", i * 9f);
        Record("odd", 5f);
        game.Write(".noz/people/index.csv", "file,grade\n" + string.Concat(Enumerable.Range(1, 10).Select(i => $"step_{i}.glb,good\n")) + "odd.glb,maybe\n");
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a walker");
    }

    private void Record(string name, float up)
    {
        static int J(string bone) => Array.FindIndex(MotionTests.Bones, b => b.Name == bone);
        float[] Bent(float to) => [.. new[] { 0f, to, 0f }.SelectMany(d => Quaternion.CreateFromAxisAngle(Vector3.UnitX, d * MathF.PI / 180f) is var q ? new[] { q.X, q.Y, q.Z, q.W } : [])];
        var glb = new TestGlb();
        foreach (var (bone, parent, head) in MotionTests.Bones)
            glb.Joints.Add(new TestGlb.Joint { Name = bone, Parent = parent == null ? -1 : J(parent), Translation = head - (parent == null ? default : MotionTests.Bones[J(parent)].Head) });
        glb.Animations.Add(("take", [new TestGlb.Channel { Joint = J("LeftUpLeg"), Path = "rotation", Times = [0, 0.5f, 1], Values = Bent(-up) }, new TestGlb.Channel { Joint = J("LeftLeg"), Path = "rotation", Times = [0, 0.5f, 1], Values = Bent(up) }]));
        File.WriteAllBytes(_game.Write($".noz/people/{name}.glb", ""), glb.Build());
    }

    private string Check(string clip, string config)
    {
        var path = Path.Combine(_game.Root, "art.cfg");
        try
        {
            _game.Write("art.cfg", config + "\n");
            return _game.Call("check", [$"walker:{clip}", "through=false"]).Text;
        }
        finally { File.Delete(path); }
    }

    private const string Folder = "[recorded]\nfolder = .noz/people\n";

    [Fact]
    public void A_leg_raised_as_no_recorded_one_is_broken_and_the_nearest_is_named()
    {
        var text = Check("kick", Folder);
        Assert.Contains("broken in 1 place", text);
        Assert.Contains("the left thigh raised forward 80 with the left knee bent 0 is ", text);
        Assert.Contains("degrees from every one of 10 recorded clips", text);
        Assert.Matches(@"the nearest recorded one: step_\d+\.glb:\d+", text);
    }

    // A recorded one is its own nearest, and nothing of it is counted off; a leg nobody has costs it.
    [Fact]
    public void A_score_is_whole_beside_itself_and_less_for_what_nobody_does()
    {
        float Score(string clip)
        {
            var text = Check(clip, Folder);
            var said = System.Text.RegularExpressions.Regex.Match(text, @"score (\d+) of 100: .*pairs (\d+).*; beside \w+\.glb");
            Assert.True(said.Success, text);
            return float.Parse(said.Groups[2].Value);
        }
        Assert.Equal(100f, Score("step"));
        Assert.InRange(Score("kick"), 0f, 95f);
    }

    [Fact]
    public void What_people_do_is_clean() => Assert.DoesNotContain("recorded clips", Check("step", Folder), StringComparison.Ordinal);

    [Fact]
    public void Without_a_folder_it_is_said_that_nobody_looked()
    {
        foreach (var (config, why) in new[] { ("", "no folder of recorded clips is named"), ("[recorded]\nfolder = .noz/nobody", "is not on this PC") })
        {
            var text = Check("kick", config);
            Assert.Contains("not known: whether it moves as people do: ", text);
            Assert.Contains(why, text);
            Assert.Contains("nothing broken", text);
        }
    }

    [Fact]
    public void Its_own_limit_with_a_reason_lets_it_be() =>
        Assert.DoesNotContain("recorded clips", Check("kick", Folder + "[motion walker:kick]\nlimits = people.leg 90 (a doll's leg)"), StringComparison.Ordinal);

    [Fact]
    public void A_joint_can_be_left_out_for_a_body_and_the_answer_says_so()
    {
        var text = Check("kick", Folder + "[motion walker]\nlimits = people.hip off (a doll kicks as it likes), people.knee off (so does its shin)");
        Assert.DoesNotContain("recorded clips", text, StringComparison.Ordinal);
        Assert.Contains("people.hip off (a doll kicks as it likes)", text);
        Assert.Contains("only people.arm and its like can be left out", Check("kick", Folder + "[motion walker]\nlimits = knee.back off (it goes round)"));
    }

    // A thing turned in the fist, and the hand turned with it: it is where it was, and so is the shoulder.
    [Fact]
    public void A_thing_turned_in_the_fist_stays_where_it_was()
    {
        var hand = new Hand { Bone = 2, Along = Vector3.UnitX, Radial = Vector3.UnitY, Volar = Vector3.UnitZ };
        var limb = new Limb { Side = "right", Upper = 0, Fore = 1, Hand = 2, Fingers = hand };
        var thing = new HeldThing("pole", 1, Vector3.UnitY, new(0.05f, 0f, 0.02f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f), new(0.05f, 0.1f, 0.02f));
        Matrix4x4[] world = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0.3f, -0.1f, 0f), Matrix4x4.CreateRotationZ(0.3f) * Matrix4x4.CreateTranslation(0.45f, 0.1f, 0f)];
        foreach (var grip in Regrip.All(thing, hand).Where(g => MathF.Abs(g.Lean) <= 15f && !g.Flip))
        {
            var (at, turn) = thing.Turned(grip.Turn);
            var its = Grips.Held(limb, world, grip.Turn, thing.Palm, 0f);
            var was = Matrix4x4.CreateFromQuaternion(thing.Turn) * Matrix4x4.CreateTranslation(thing.At) * world[2];
            var now = Matrix4x4.CreateFromQuaternion(NoZ.Editor.Graphics3D.AnimMath.EulerXyz(turn)) * Matrix4x4.CreateTranslation(at) * its[2];
            foreach (var p in new[] { Vector3.Zero, Vector3.UnitY, Vector3.UnitZ })
                Assert.True(Vector3.Distance(Vector3.Transform(p, was), Vector3.Transform(p, now)) < 1e-3f, grip.Says);
            Assert.Equal(Vector3.Zero, its[0].Translation);
        }
    }

    [Fact]
    public void An_elbow_swung_leaves_hand_and_bones_as_they_are()
    {
        var limb = new Limb { Side = "right", Upper = 0, Fore = 1, Hand = 2, Fingers = new Hand { Bone = 2, Along = Vector3.UnitX } };
        Matrix4x4[] world = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0.3f, -0.1f, 0f), Matrix4x4.CreateTranslation(0.5f, 0.1f, 0f)];
        var its = NaturalArm.Turned(limb, world, [-1, 0, 1], 60f, 0f, 1f);
        Assert.True(Vector3.Distance(its[2].Translation, world[2].Translation) < 1e-5f);
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, its[2]), Vector3.UnitX) < 1e-4f);
        Assert.True(Vector3.Distance(its[1].Translation, world[1].Translation) > 0.05f);
        for (var j = 0; j < 2; j++) Assert.Equal(Vector3.Distance(world[j].Translation, world[j + 1].Translation), Vector3.Distance(its[j].Translation, its[j + 1].Translation), 4);
    }
}
