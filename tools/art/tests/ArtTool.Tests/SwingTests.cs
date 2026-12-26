//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What swings, by the mesh's own numbers: the step that writes them, a clip with them, a cloth that goes through a thigh told with the clip
//  and the frames, the step that keeps it out, and a mesh that doesn't say how it swings.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class SwingTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    private const string Numbers = "swing {\n    bone Swing_Cloth rate=1.6 damp=0.5 follows=0.3 most=80\n}\n";

    // The tubes, and a cloth on a bone of its own 7 cm behind the left thigh. The leg goes back and stays there.
    private static string Clothed(string swing)
    {
        var text = RigTests.Tubes(clips: "    clip back \"back.anim\"\n    clip step \"step.anim\"\n    clip stand \"stand.anim\"\n");
        text = text.Replace("}\nclips {", "    bone Swing_Cloth parent=Hips { head 0.1 0.95 -0.11; rot 180 0 0; length 0.35 }\n}\nclips {");
        if (swing.Length > 0) text = text.Replace("version 1\n", "version 4\n").Replace("}\nvertices {", "}\n" + swing + "vertices {");
        var first = text.Split('\n').Count(l => l.StartsWith("    v ", StringComparison.Ordinal));
        var (vertices, faces) = ("", "");
        for (var row = 0; row < 6; row++)
        {
            foreach (var x in new[] { 0.06f, 0.14f }) vertices += FormattableString.Invariant($"    v {x} {0.95f - row * 0.07f:0.##} -0.11 {{ w Swing_Cloth 1 }}\n");
            if (row > 0) faces += $"    f {first + row * 2 - 2} {first + row * 2 - 1} {first + row * 2 + 1} {first + row * 2} gradient=red\n";
        }
        return text.Replace("}\nfaces part=figure {\n", vertices + "}\nfaces part=figure {\n" + faces);
    }

    public SwingTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/cloak.mesh"))) return;
        game.Write("assets/back.anim", MotionTests.Clip("fps=30 end=40", ("LeftUpLeg", "r 0 0 0 0; r 10 0 0 0; r 20 45 0 0; r 40 45 0 0")));
        game.Write("assets/step.anim", MotionTests.Clip("fps=30 end=20 loop=#true", ("Hips", "t 0 0 0 0; t 10 0.1 0 0; t 20 0 0 0")));
        game.Write("assets/stand.anim", MotionTests.Clip("fps=30 end=20 loop=#true", ("Hips", "t 0 0 0 0")));
        game.Write("assets/cloak.mesh", Clothed(Numbers));
        game.Write("assets/dumb.mesh", Clothed(""));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a cloak");
    }

    private static Quaternion Turn(Model model, string clip, float time)
    {
        var take = model.Take(clip);
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(time, pose, new JointPose[pose.Length]);
        var joint = Array.IndexOf(take.Mesh.JointNames, "Swing_Cloth");
        return Quaternion.Normalize(pose[joint].Rotation * Quaternion.Conjugate(take.Mesh.RestPose[joint].Rotation));
    }

    private static float Degrees(Quaternion turn) => 2f * MathF.Acos(Math.Clamp(MathF.Abs(turn.W), 0f, 1f)) * (180f / MathF.PI);

    [Fact]
    public void InAClipTheBonesSwingAndALoopEndsAsItBegins()
    {
        var model = _game.Studio.Model("cloak", _game.Root);
        Assert.InRange(Degrees(Turn(model, "stand", 0.3f)), 0f, 0.5f);
        var turns = Enumerable.Range(0, 21).Select(f => Turn(model, "step", f / 30f)).ToArray();
        Assert.True(turns.Max(Degrees) > 2f, $"{turns.Max(Degrees)}");
        Assert.InRange(Degrees(turns[0] * Quaternion.Conjugate(turns[^1])), 0f, 1f);
        // Without numbers it hangs as it was modelled.
        Assert.InRange(Degrees(Turn(_game.Studio.Model("dumb", _game.Root), "step", 0.2f)), 0f, 0.01f);
    }

    [Fact]
    public void AClothThatGoesThroughAThighIsToldWithTheClipAndTheFrames()
    {
        var said = _game.Call("check", "cloak").Text;
        Assert.Contains("what swings goes through 1 limb", said.Split('\n')[0]);
        Assert.Matches(@"what hangs on Swing_Cloth goes through the left thigh in back, frames \d+ to 40, [\d.]+ cm deep", said);
        Assert.Matches(@"look (mesh=)?cloak shots=""back:", said);
        Assert.DoesNotContain("goes through the left thigh", _game.Call("check", "cloak", "clip=stand").Text);
    }

    // Knocked off backwards the cloth stays behind, which is ahead of him, in the leg that stands: no clip shows that, and the answer says so.
    [Fact]
    public void WhatTheClipsAloneDontShowIsSaidAndCanBeAskedFor()
    {
        var plain = _game.Call("check", "cloak").Text;
        Assert.Contains("seen in its clips alone", plain);
        Assert.Contains("pushed=0,0,-20", plain);
        Assert.DoesNotContain("drawn=1", plain);                    // no row of it is drawn
        var pushed = _game.Call("check", "cloak", "pushed=0,0,-9").Text;
        Assert.Matches(@"goes through the left thigh in (step|stand|back)[^\n]*, pushed at 9 m/s", pushed);
        Assert.DoesNotContain("seen in its clips alone", pushed);
        Assert.True(_game.Call("check", "cloak", "drawn=2").Failed);
        Assert.True(_game.Call("check", "cloak", "pushed=fast").Failed);

        var take = _game.Studio.Model("cloak", _game.Root).Take("stand");
        Assert.InRange(take.Swung!.Turns.Max(t => MathF.Abs(1f - MathF.Abs(Quaternion.Dot(t, take.Swung.Turns[0])))), 0f, 1e-4f);
        var knocked = take.Moved(0f, new Vector3(0f, 0f, -9f)).Swung!;
        Assert.True(knocked.Turns.Max(t => Degrees(Quaternion.Normalize(t * Quaternion.Conjugate(knocked.Turns[0])))) > 10f);
        Assert.Same(take, take.Moved(0f, default));
    }

    [Fact]
    public void TheStepItNamesKeepsItOut()
    {
        var said = _game.Call("check", "cloak", "why=true").Text;
        var step = System.Text.RegularExpressions.Regex.Match(said, "to try: edit (mesh=)?cloak (do=\"swing body [^\n]*)");
        Assert.True(step.Success, said);
        Assert.Contains("past=+thigh_l", step.Value);
        _game.Write("assets/mended.mesh", File.ReadAllText(Path.Combine(_game.Root, "assets/cloak.mesh")));
        string[] steps = [.. System.Text.RegularExpressions.Regex.Matches(step.Value, "do=\"([^\"]*)\"").Select(m => "do=" + m.Groups[1].Value)];
        Assert.False(_game.Call("edit", ["mended", "picture=false", .. steps]).Failed);
        var model = _game.Studio.Model("mended", _game.Root);
        var (was, now) = (SwingThrough.Found(_game.Studio, _game.Studio.Model("cloak", _game.Root), null, new Args([], _game.Root)), SwingThrough.Found(_game.Studio, model, null, new Args([], _game.Root)));
        Assert.True(now.Sum(h => h.Depth) < was.Sum(h => h.Depth) * 0.61f);
    }

    // A cloth that swings held against one that hangs still would be broken anew in all it does.
    [Theory]
    [InlineData("cloak", "dumb", "the older one has no `swing` block")]
    [InlineData("dumb", "cloak", "its `swing` block is missing")]
    public void WhereOneOfTwoHasNoNumbersBothSwingByTheOthers(string mesh, string since, string line)
    {
        var said = _game.Call("check", mesh, "since=" + since).Text;
        Assert.Contains(line, said);
        Assert.Contains("1 limb that what swings goes through", said);
        Assert.DoesNotContain("goes through the left thigh", said);
        Assert.DoesNotContain("`swing` block", _game.Call("check", mesh, "since=" + mesh).Text);
    }

    // Two that swing, and one of them has no row in one of the meshes: that one alone is lent, with the body it stays out of.
    [Fact]
    public void ASingleRowThatOnlyOneOfTwoHasIsLentToTheOther()
    {
        const string body = "    body thigh_l LeftUpLeg radius=0.05 { to 0 -0.4 0 }\n", tail = "    bone Swing_Tail rate=1.5 damp=0.5 most=40\n", cloth = "    bone Swing_Cloth rate=1.6 damp=0.5 follows=0.3 most=80";
        string Tailed(string rows) => Clothed("swing {\n" + rows + "}\n").Replace("}\nclips {", "    bone Swing_Tail parent=Hips { head 0 0.95 -0.11; rot 180 0 0; length 0.2 }\n}\nclips {");
        _game.Write("assets/both.mesh", Tailed(tail + cloth + "\n"));
        _game.Write("assets/bodied.mesh", Tailed(body + tail + cloth + " past=\"thigh_l\"\n"));
        _game.Write("assets/tail.mesh", Tailed(tail));
        _game.Write("assets/bodies.mesh", Tailed(body));

        var made = _game.Call("check", "both", "since=tail").Text;
        Assert.Contains("the older one's `swing` has no row for Swing_Cloth: ", made);
        Assert.DoesNotContain("goes through the left thigh", made);
        Assert.Contains("its `swing` has no row any more for Swing_Cloth, ", _game.Call("check", "tail", "since=both").Text);

        var (lent, whole) = (Since.Hung(_game.Studio, _game.Studio.Model("tail", _game.Root), _game.Studio.Model("bodied", _game.Root)), _game.Studio.Model("bodied", _game.Root));
        Assert.Equal(["Swing_Tail", "Swing_Cloth"], lent.Source.Swing!.Bones.Select(b => b.Bone));
        Assert.Equal("thigh_l", lent.Source.Swing.Bodies.Single().Name);
        Assert.Same(whole, Since.Hung(_game.Studio, whole, _game.Studio.Model("tail", _game.Root)));

        // The bodies stand, and nothing is left that stays out of them.
        Assert.Contains("its `swing` has bodies but no bone row any more (Swing_Tail, Swing_Cloth)", _game.Call("check", "bodies", "since=both").Text);
        Assert.DoesNotContain("no bone row", _game.Call("check", "both", "since=bodied").Text);
    }

    [Fact]
    public void OneThatDoesntSayHowItSwingsIsToldSo()
    {
        var said = _game.Call("check", "dumb").Text;
        Assert.Contains("the mesh doesn't say how it swings", said);
        Assert.DoesNotContain("goes through the left thigh", said);
    }

    [Fact]
    public void TheStepWritesRowsChangesThemAndTakesThemAway()
    {
        // Two that swing: a row for all of which each has one of its own already is refused.
        _game.Write("assets/rows.mesh", Clothed("").Replace("}\nclips {", "    bone Swing_Tail parent=Hips { head 0 0.95 -0.11; rot 180 0 0; length 0.2 }\n}\nclips {"));
        Assert.False(_game.Call("edit", "rows", "picture=false", "do=swing body thigh_l on=LeftUpLeg to=0,-0.4,0 radius=0.05 both=on", "do=swing bone Swing_* rate=1.5 most=60 past=thigh_l,thigh_r", "do=swing bone Swing_Cloth rate=2 most=30", "save=true").Failed);
        var swing = NoZ.Editor.Graphics3D.MeshFile.Load(Path.Combine(_game.Root, "assets/rows.mesh")).Swing!;
        Assert.Equal(["thigh_l", "thigh_r"], swing.Bodies.Select(b => b.Name));
        Assert.Equal("RightUpLeg", swing.Bodies[1].Bone);
        Assert.Equal(["Swing_Cloth", "Swing_*"], swing.Bones.Select(b => b.Bone));       // the one for fewer bones first
        Assert.True(_game.Call("edit", "rows", "picture=false", "do=swing bone Swing_* past=+shin").Failed);
        Assert.False(_game.Call("edit", "rows", "picture=false", "do=delete swing Swing_Cloth,thigh_r", "do=swing bone Swing_* firm=on", "save=true").Failed);
        swing = NoZ.Editor.Graphics3D.MeshFile.Load(Path.Combine(_game.Root, "assets/rows.mesh")).Swing!;
        Assert.Equal(["thigh_l"], swing.Bones.Single().Past);
        Assert.True(swing.Bones.Single().Firm);
    }
}
