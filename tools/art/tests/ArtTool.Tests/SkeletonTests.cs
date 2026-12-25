//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is known of a skeleton (Skeleton) and the poses it is bent into besides its clips (TestPoses): a person's by the tool, any
//  other's by its game, with a first draft.
//

using System.Text;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class SkeletonTests : IDisposable
{
    private const string Ragdoll = "ragdoll {\n    body root { radius 0.1; length 0.2; mass 7 }\n    body shank.L { radius 0.05; length 0.2; mass 1; hinge 1 0 0 min=-20 max=80 }\n}\n";
    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    private string Call(string call, params string[] words)
    {
        var answer = _game.Call(call, words);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    private Skeleton Of(string mesh) => Skeleton.Of(_game.Studio.Game, _game.Studio.Model(mesh, _game.Root));
    private Model Model(string mesh) => _game.Studio.Model(mesh, _game.Root);
    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");

    // A trunk that lies, on two legs of two bones; a box each.
    private static string Beast(string more = "", string clips = "")
    {
        (string Name, string Parent, float X, float Y, float Z)[] bones =
            [("root", "", 0f, 1f, 0f), ("neck", "root", 0f, 1f, 0.5f), ("haunch.L", "root", 0.2f, 0.9f, -0.4f), ("shank.L", "haunch.L", 0.2f, 0.5f, -0.3f), ("haunch.R", "root", -0.2f, 0.9f, -0.4f), ("shank.R", "haunch.R", -0.2f, 0.5f, -0.3f)];
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var b in bones) text.Append(FormattableString.Invariant($"    bone {b.Name}{(b.Parent.Length > 0 ? " parent=" + b.Parent : "")} {{ head {b.X} {b.Y} {b.Z}; length 0.3 }}\n"));
        text.Append("}\n" + more + (clips.Length > 0 ? "clips {\n" + clips + "}\n" : "") + "vertices {\n");
        foreach (var b in bones)
        {
            var low = b.Name.StartsWith("shank", StringComparison.Ordinal) ? 0f : b.Y - 0.35f;
            foreach (var z in new[] { b.Z + 0.1f, b.Z - 0.1f })
                foreach (var (x, y) in new[] { (b.X - 0.1f, low), (b.X + 0.1f, low), (b.X + 0.1f, b.Y), (b.X - 0.1f, b.Y) })
                    text.Append(FormattableString.Invariant($"    v {x} {y} {z} {{ w {b.Name} 1 }}\n"));
        }
        text.Append("}\nfaces part=body {\n");
        for (var box = 0; box < bones.Length; box++) foreach (var side in TestGame.Sides) text.Append($"    f {string.Join(' ', side.Select(v => v + box * 8))} gradient=green\n");
        return text.Append("}\n").ToString();
    }

    [Fact]
    public void A_person_is_bent_into_the_tools_own_poses_and_nothing_is_written_for_it()
    {
        _game.Write("assets/tube.mesh", RigTests.Tubes(clips: ""));
        Assert.True(Of("tube").Person);
        Assert.Equal([1, -1], Of("tube").Feet.Select(f => f.Side));
        var text = Call("poses", "tube");
        Has("0 at rest, 3 elbows bent 90, 6 elbows bent 140, 9 arms up", text);
        Has("trunk turned", text);
        Assert.DoesNotContain("NOT KNOWN", text);
        // The elbow is really bent so far.
        var take = TestPoses.Of(_game.Studio.Game, Model("tube"))!;
        var mesh = Model("tube").Skeleton;
        var fore = Array.IndexOf(mesh.JointNames, "LeftForeArm");
        var (pose, offsets) = (new NoZ.JointPose[mesh.JointCount], new NoZ.JointPose[mesh.JointCount]);
        take.Sample(3f / take.Fps, pose, offsets);
        Assert.InRange(2f * MathF.Acos(MathF.Abs(System.Numerics.Quaternion.Dot(mesh.RestPose[fore].Rotation, pose[fore].Rotation))) * 180f / MathF.PI, 80f, 95f);
        Has("test poses come with the tool", _game.Call("poses", "tube", "draft=assets/tube_poses").Text);
        Assert.Empty(Directory.GetFiles(Path.Combine(_game.Root, "assets"), "*poses*"));
    }

    // An elbow with a hard border between its two bones: a calm clip hides it, a bent elbow shows it.
    [Fact]
    public void What_only_a_test_pose_shows_is_told_as_that()
    {
        _game.Write("assets/calm.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 -10 0 0; r 30 0 0 0")));
        _game.Write("assets/tube.mesh", RigTests.Tubes((p, sound) => p.X > 0.15f && p.Y is > 1.05f and < 1.36f ? [(p.Y > 1.2f ? "LeftArm" : "LeftForeArm", 1f)] : null, clips: "    clip calm \"calm.anim\"\n"));
        Has("nothing past the limits", Call("rig", "tube", "clip=calm", "picture=false", "all=true"));
        var text = Call("rig", "tube", "picture=false", "all=true");
        Has("1 clip and the test poses measured", text);
        Has("which no clip of its shows so; they turn LeftForeArm 10 of its ", text);
        Has("in poses frame ", text);
    }

    [Fact]
    public void A_rig_of_the_games_own_gets_a_draft_and_is_judged_by_it()
    {
        _game.Write("assets/beast.mesh", Beast(Ragdoll));
        var its = Of("beast");
        Assert.False(its.Person);
        var names = Model("beast").Skeleton.JointNames;
        Assert.Equal("root", names[its.Hips]);
        Assert.Equal(["shank.L", "shank.R"], its.Feet.Select(f => names[f.Joint]).Order());
        Assert.Equal((-20f, 80f), (its.LimitOf(Array.IndexOf(names, "shank.L"))!.Min, its.LimitOf(Array.IndexOf(names, "shank.L"))!.Max));
        Assert.Null(its.LimitOf(Array.IndexOf(names, "shank.R")));

        _game.Write("assets/beast_bare.mesh", Beast());
        var none = _game.Call("rig", "beast_bare", "picture=false");
        Assert.True(none.Failed);
        Has("neither test poses nor limits", none.Text);
        Has("test poses: NONE", Call("poses", "beast_bare"));
        Has("NO TEST POSES of its own", Call("poses", "beast"));
        Has("NOT KNOWN how far they go, so nobody judges that: ", Call("poses", "beast"));
        Has("how far its joints go, from its ragdoll: shank.L -20..80", Call("poses", "beast"));

        // Bent to the limits that are known, and that is not enough.
        Has("0 at rest, 3 shank back, 6 shank ahead\n", Call("poses", "beast"));
        Has("it has no clips, so by its joints' limits alone", Call("rig", "beast", "picture=false"));
        Has("skeleton.poses: no test poses for this skeleton: it is bent only to the limits of its joints", _game.Call("ready", "beast").Text);

        Has("[skeleton beast]", Call("poses", "beast", "draft=assets/beast_poses.anim"));
        Has("is there already", _game.Call("poses", "beast", "draft=assets/beast_poses.anim").Text);
        // Once for all of that skeleton, and what the game says goes before the ragdoll.
        _game.Write("art.cfg", "[skeleton beast*]\nposes = assets/beast_poses.anim\nfeet = shank.L\nhead = neck\nlimits = shank.L -5..30, neck 25\n");
        _game.Write("assets/beast_old.mesh", Beast());
        foreach (var mesh in new[] { "beast", "beast_old" })
        {
            var text = Call("poses", mesh);
            Has("head neck, feet shank.L\n", text);
            Has("shank ahead", text);
            Has("haunch chain ahead", text);
            Has("from art.cfg: neck 25, shank.L -5..30", text);
            Has("it has no clips, so by the test poses alone", Call("rig", mesh, "picture=false"));
        }
        _game.Write("art.cfg", "[skeleton beast*]\nfeet = shank.X\n");
        Has("has no bone `shank.X`", _game.Call("poses", "beast").Text);
        _game.Write("art.cfg", "[skeleton beast*]\nlimits = shank.L about 30\n");
        Has("a hinge as", _game.Call("poses", "beast").Text);
        _game.Write("art.cfg", "[skeleton beast*]\nposes = assets/none.anim\n");
        Has("there is no assets/none.anim", _game.Call("rig", "beast", "picture=false").Text);
    }

    // What the game says of a skeleton is a rule, its ragdoll is made for falling down, and where nobody says anything it is named.
    // His thighs and shins, called as a person's, make no person of him.
    [Fact]
    public void A_clip_bends_the_games_own_joints_as_far_as_the_game_says()
    {
        _game.Write("assets/kicks.anim", MotionTests.Clip("fps=30 end=30", ("shin.L", "r 0 0 0 0; r 15 60 0 0; r 30 0 0 0"), ("shin.R", "r 0 0 0 0; r 15 -40 0 0; r 30 0 0 0"), ("neck", "r 0 0 0 0; r 15 20 0 0; r 30 0 0 0")));
        _game.Write("assets/beast.mesh", Beast(Ragdoll.Replace("max=80", "max=30"), "    clip kicks \"kicks.anim\"\n").Replace("shank", "shin").Replace("haunch", "thigh"));
        var text = _game.Call("ready", "beast:kicks").Text;
        Assert.DoesNotContain("1. limit:", text);
        Has("shin.L is bent 60 degrees from rest, and its ragdoll lets it go to 30", text);
        Has("not judged: no limits for neck, shin.R", text);
        Has("feet = shin.L, shin.R", text);

        _game.Write("art.cfg", "[skeleton beast*]\nfeet = shin.L, shin.R\nlimits = shin.L -5..70, shin.R -10..70, neck 25\n");
        text = _game.Call("ready", "beast:kicks").Text;
        Has("1. limit: shin.R is bent -40 degrees from rest, and art.cfg lets it go to -10", text);
        Assert.DoesNotContain("shin.L is bent", text);
        Assert.DoesNotContain("not judged: no limits", text);
        Assert.DoesNotContain("not judged whether he slides", text);
    }
}
