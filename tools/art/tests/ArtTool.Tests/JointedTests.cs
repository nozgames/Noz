//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  as=figure: a jointed figure from any skeleton: stiff, as long as its bones are, its sides told apart, going where the skin goes; and the calls that
//  show it, two clips in step among them.
//

using System.Numerics;
using NoZ;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class JointedTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public JointedTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/jointed.mesh"))) return;
        const string Clips = "    clip rise \"jointed/rise.anim\"\n    clip late \"jointed/late.anim\"\n";
        game.Write("assets/jointed.mesh", MotionTests.Figure(Clips));
        game.Write("assets/beast.mesh", Beast);
        game.Write("assets/jointed/rise.anim", MotionTests.Clip("fps=30 end=30", ("RightArm", "r 0 0 0 0; r 10 -90 0 0; r 30 -90 0 0")));
        game.Write("assets/jointed/late.anim", MotionTests.Clip("fps=30 end=40", ("RightArm", "r 0 0 0 0; r 10 0 0 0; r 20 -90 0 0; r 40 -90 0 0")));
        game.Write("assets/crate_plain.mesh", "version 1\npalette paint\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n}\nfaces {\n    f 0 1 2 3 gradient=red\n}\n");
    }

    // Four legs, a root on the ground that its hind legs and the tail hang on, the head far ahead.
    private static string Beast
    {
        get
        {
            (string Name, string? Parent, float X, float Y, float Z)[] bones =
            [
                ("root", null, 0f, 0.02f, -0.3f), ("spine", "root", 0f, 0.6f, -0.3f), ("chest", "spine", 0f, 0.62f, 0.2f), ("neck", "chest", 0f, 0.65f, 0.35f), ("head", "neck", 0f, 0.75f, 0.5f),
                ("thigh.L", "root", 0.12f, 0.55f, -0.4f), ("paw.L", "thigh.L", 0.12f, 0.06f, -0.4f), ("thigh.R", "root", -0.12f, 0.55f, -0.4f), ("paw.R", "thigh.R", -0.12f, 0.06f, -0.4f),
                ("arm.L", "chest", 0.12f, 0.55f, 0.2f), ("forepaw.L", "arm.L", 0.12f, 0.06f, 0.2f), ("arm.R", "chest", -0.12f, 0.55f, 0.2f), ("forepaw.R", "arm.R", -0.12f, 0.06f, 0.2f),
                ("tail", "root", 0f, 0.6f, -0.5f), ("tail_end", "tail", 0f, 0.4f, -0.9f),
            ];
            var text = "version 1\npalette paint\nbones {\n" + string.Concat(bones.Select(b => FormattableString.Invariant($"    bone {b.Name}{(b.Parent == null ? "" : " parent=" + b.Parent)} {{ head {b.X} {b.Y} {b.Z}; length 0.1 }}\n"))) + "}\nvertices {\n";
            // A tent of skin on each, ahead and down.
            foreach (var b in bones) foreach (var (x, y, z) in new[] { (-0.03f, -0.02f, 0f), (0.03f, -0.02f, 0f), (0f, -0.02f, 0.12f), (0f, 0.03f, 0f) }) text += FormattableString.Invariant($"    v {b.X + x} {b.Y + y} {b.Z + z} {{ w {b.Name} 1 }}\n");
            text += "}\nfaces {\n";
            for (var i = 0; i < bones.Length; i++) foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 3), (2, 1, 3), (1, 0, 3) }) text += $"    f {i * 4 + a} {i * 4 + b} {i * 4 + c} gradient=red\n";
            return text + "}\n";
        }
    }

    private Model Of(string mesh) => _game.Studio.Model(mesh, _game.Root).InFigure();
    private static MeshVertex3D[] Solids(Model model) => [.. model.Pose().SelectMany(s => s.Vertices)];
    private static bool Blue(MeshVertex3D v) => v.Color0.Z > 0.9f && v.Color0.X < 0.5f;
    private static bool Orange(MeshVertex3D v) => v.Color0.X > 0.9f && v.Color0.Z < 0.5f;

    [Fact]
    public void His_left_is_blue_and_his_right_orange()
    {
        var its = Solids(Of("jointed"));
        Assert.Contains(its, Blue);
        Assert.Contains(its, Orange);
        Assert.All(its.Where(Blue), v => Assert.True(v.Position.X > 0f, $"{v.Position}"));
        Assert.All(its.Where(Orange), v => Assert.True(v.Position.X < 0f, $"{v.Position}"));
    }

    [Fact]
    public void Every_solid_is_seen_from_outside_and_has_a_normal_of_length_one()
    {
        foreach (var mesh in new[] { "jointed", "beast" })
            Assert.All(Solids(Of(mesh)), v => Assert.InRange(v.Normal.Length(), 0.99f, 1.01f));
    }

    [Fact]
    public void In_a_clip_it_goes_where_the_arm_goes_and_stays_as_long()
    {
        var motion = Motion.Of(_game.Studio, _game.Studio.Model("jointed", _game.Root), "rise", new Args([], _game.Root).With("as", "figure"));
        Vector3[] At(float time) => [.. ((ISource)motion).At(time, "").Surfaces.Where(s => s.Name == Jointed.Word).SelectMany(s => s.Vertices).Where(Orange).Select(v => v.Position)];
        var (first, last) = (At(0f), At(1f));
        Assert.Equal(first.Length, last.Length);
        Assert.Contains(first.Zip(last), p => Vector3.Distance(p.First, p.Second) > 0.2f);
        // Stiff: the three corners of a face are as far from each other as they were.
        for (var i = 0; i + 2 < first.Length; i += 3) Assert.Equal(Vector3.Distance(first[i], first[i + 1]), Vector3.Distance(last[i], last[i + 1]), 3);
    }

    [Fact]
    public void A_beast_whose_root_lies_on_the_ground_has_its_trunk_between_its_legs()
    {
        var its = Solids(Of("beast"));
        // Grey between the hind legs is the trunk and no block from the ground up.
        Assert.DoesNotContain(its, v => !Blue(v) && !Orange(v) && v.Position.Y < 0.25f && MathF.Abs(v.Position.X) < 0.05f);
        Assert.Contains(its, v => !Blue(v) && !Orange(v) && v.Position.Z < -0.35f && v.Position.Y is > 0.45f and < 0.8f);
        Assert.Contains(its, v => v.Position.Z < -0.8f);            // the tail
    }

    [Fact]
    public void A_mesh_without_bones_has_no_figure()
    {
        var answer = _game.Call("look", "crate_plain", "as=figure");
        Assert.True(answer.Failed);
        Assert.Contains("no bones", answer.Text);
    }

    [Fact]
    public void Look_compare_film_and_curves_show_it()
    {
        foreach (var call in new string[][] { ["look", "jointed", "as=figure"], ["look", "beast", "as=figure"], ["look", "jointed", "clip=rise", "as=figure"], ["compare", "jointed", "clip=late", "with=rise", "as=figure"], ["look", "jointed", "clip=rise", "film=true", "as=figure"], ["look", "jointed", "clip=rise", "with=late", "meet=10,20", "curves=true", "as=figure"] })
        {
            var answer = _game.Call(call[0], call[1..]);
            Assert.False(answer.Failed, $"{string.Join(' ', call)}: {answer.Text}");
            Assert.True(File.Exists(answer.Pictures[0]));
        }
    }

    [Fact]
    public void Two_clips_on_a_sheet_stand_in_step_by_the_moment_they_meet_in()
    {
        var studio = _game.Studio;
        var motions = new[] { "rise", "late" }.Select(c => Motion.Of(studio, studio.Model("jointed", _game.Root), c, new Args([], _game.Root))).ToArray();
        var picks = Flipbook.InStep(motions, ["rise", "late"], [new Pick(0f, "", 0f), new Pick(0.9f, "", 0f), new Pick(1f, "", 0f)], new Args([], _game.Root).With("meet", "10,20"));
        Assert.Contains(picks[0], p => MathF.Abs(p.Time - 10f / 30f) < 1e-4f);
        Assert.Equal(picks[0].Length, picks[1].Length);
        foreach (var (mine, other) in picks[0].Zip(picks[1])) Assert.Equal(mine.Time + 10f / 30f, other.Time, 3);
        Assert.Contains("two clips", _game.Call("look", "jointed", "clip=rise", "meet=10").Text);
    }
}
