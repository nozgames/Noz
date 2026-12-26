//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `weights` by where a corner lies: the rows round a joint. On two limbs straight up beside a trunk, of as many rows and sides as a test asks for.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class JointWeightTests(TestGame game) : IClassFixture<TestGame>
{
    private const float Joint = 1.3f, Root = 1f, Long = 0.3f;
    private static int _next;

    // sleeve: another layer over the left limb, 1 cm off, of fewer rows. glove: the left limb ends 3 cm before the joint, under one.
    private string Body(int rows = 20, int sides = 8, int across = 20, int around = 8, bool sleeve = false, bool glove = false)
    {
        var name = $"jointed_{_next++}";
        var (text, faces, count) = (new StringBuilder("version 1\npalette paint\nbones {\n    bone Spine { head 0 0 0; length 1 }\n"), new StringBuilder(), 0);
        foreach (var (side, x) in new[] { ("Left", 1f), ("Right", -1f) })
            text.Append(FormattableString.Invariant($"    bone {side}Shoulder parent=Spine {{ head {0.05f * x} {Root} 0; length 0.1 }}\n    bone {side}Arm parent={side}Shoulder {{ head {0.2f * x} {Root} 0; length {Long} }}\n    bone {side}ForeArm parent={side}Arm {{ head {0.2f * x} {Joint} 0; length {Long} }}\n"));
        text.Append("}\nvertices {\n");
        if (glove) { Tube("Left", 0.2f, 9, sides, 0.05f, Root, Joint - 0.03f, "skin"); Tube("Left", 0.2f, 5, sides, 0.055f, Joint - 0.05f, Joint + Long, "sleeve"); }
        else Tube("Left", 0.2f, rows, sides, 0.05f, Root, Joint + Long, "skin");
        Tube("Right", -0.2f, across, around, 0.05f, Root, Joint + Long, "skin");
        if (sleeve) Tube("Left", 0.2f, 6, 8, 0.06f, Joint - 0.09f, Joint + 0.09f, "sleeve");
        game.Write($"assets/{name}.mesh", $"{text}}}\nfaces part=figure {{\n{faces}}}\n");
        return name;

        void Tube(string side, float x, int high, int round, float radius, float from, float to, string plane)
        {
            var first = count;
            for (var row = 0; row <= high; row++)
                for (var s = 0; s < round; s++, count++)
                {
                    var (y, turn) = (from + (to - from) * row / high, (s + 0.5f) * MathF.Tau / round);
                    text.Append(FormattableString.Invariant($"    v {x + radius * MathF.Sin(turn):0.####} {y:0.####} {radius * MathF.Cos(turn):0.####} {{ w {side}{(y < Joint - 0.001f ? "Arm" : "ForeArm")} 1 }}\n"));
                }
            for (var row = 0; row < high; row++)
                for (var s = 0; s < round; s++)
                    faces.Append($"    f {first + row * round + s} {first + row * round + (s + 1) % round} {first + (row + 1) * round + (s + 1) % round} {first + (row + 1) * round + s} gradient={(plane == "sleeve" ? "red" : "green")} plane={plane}\n");
        }
    }

    private (MeshFile Mesh, string Said) Done(string name, params string[] steps)
    {
        var answer = game.Call("edit", [name, "picture=0", "save=true", .. steps.Select(s => "do=" + s)]);
        Assert.False(answer.Failed, answer.Text);
        return (MeshFile.Parse(File.ReadAllText(Path.Combine(game.Root, "assets", name + ".mesh")), name), answer.Text);
    }

    private static float On(MeshFile mesh, int v, string bone) => mesh.WeightsOf(v)?.Where(w => w.Bone == bone).Sum(w => w.Weight) ?? 0f;

    private static int[] Row(MeshFile mesh, float y, float x) => [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => MathF.Abs(mesh.Vertices[v].Y - y) < 0.002f && mesh.Vertices[v].X * x > 0f)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_rows_round_a_joint_get_a_share_each_on_both_sides(bool sleeve)
    {
        // The other side has rows of another width: each side by its own.
        var (mesh, said) = Done(Body(across: 24, around: 6, sleeve: sleeve), "weights joint=LeftForeArm rows=.07,.25,.5,.75,.93 both=on");
        Assert.Contains("LeftForeArm: rows at -6.0, -3.0, 0.0, 3.0, 6.0 cm from the joint hold 0.07, 0.25, 0.5, 0.75, 0.93", said);
        Assert.Contains("RightForeArm: rows at -5.0, -2.5, 0.0, 2.5, 5.0 cm", said);
        foreach (var (side, x, apart) in new[] { ("Left", 1f, 0.03f), ("Right", -1f, 0.025f) })
            for (var i = -3; i <= 3; i++)
            {
                var share = i switch { -3 => 0f, -2 => 0.07f, -1 => 0.25f, 0 => 0.5f, 1 => 0.75f, 2 => 0.93f, _ => 1f };
                var its = Row(mesh, Joint + i * apart, x);
                Assert.NotEmpty(its);
                Assert.All(its, v => Assert.Equal(share, On(mesh, v, side + "ForeArm"), 3));
                Assert.All(its, v => Assert.Equal(1f - share, On(mesh, v, side + "Arm"), 3));
            }
    }

    [Fact]
    public void Where_a_limb_ends_under_a_glove_the_rows_go_on_in_it()
    {
        var (mesh, said) = Done(Body(glove: true), "weights joint=LeftForeArm rows=.05,.3,.7,.96");
        Assert.Contains("rows at -6.0, -3.0, 2.0, 9.0 cm", said);
        Assert.All(Row(mesh, Joint - 0.03f, 1f), v => Assert.Equal(0.3f, On(mesh, v, "LeftForeArm"), 3));
        Assert.All(Row(mesh, Joint + 0.02f, 1f), v => Assert.Equal(0.7f, On(mesh, v, "LeftForeArm"), 3));
        // Its own edge lies over the arm and goes as that does there.
        Assert.All(Row(mesh, Joint - 0.05f, 1f), v => Assert.Equal(0.05f + 0.25f / 3f, On(mesh, v, "LeftForeArm"), 3));
    }

    [Fact]
    public void An_even_number_lies_round_the_joint_alike_and_what_was_faded_farther_goes_with_the_last_row()
    {
        var name = Body(rows: 21);
        Done(name, "weights all smooth=20");
        var (mesh, said) = Done(name, "weights joint=LeftForeArm rows=.2,.8");
        Assert.Contains("rows at -1.4, 1.4 cm", said);
        Assert.Contains("beyond them", said);
        for (var v = 0; v < mesh.Vertices.Count; v++)
            if (mesh.Vertices[v].X > 0f) Assert.True(mesh.Vertices[v].Y < Joint ? On(mesh, v, "LeftForeArm") <= 0.201f : On(mesh, v, "LeftForeArm") >= 0.799f);
        // Of an odd number none lies on the joint there, and that is told.
        Assert.Contains("no row lies on LeftForeArm's joint", Done(name, "weights joint=LeftForeArm rows=.2,.5,.8").Said);
    }

    [Theory]
    [InlineData("weights joint=LeftForeArm rows=.1,.3,.7,.9", 4, "4 rows round LeftForeArm's joint are wanted")]
    [InlineData("weights joint=LeftForeArm rows=.5,.3", 20, "each more than the one before")]
    [InlineData("weights joint=LeftForeArm rows=.5 smooth=3", 20, "does not go with joint=")]
    [InlineData("weights joint=Spine rows=.5", 20, "hangs on no bone")]
    [InlineData("weights all rows=.5 to=LeftArm", 20, "goes with joint=")]
    public void What_has_no_rows_is_told(string step, int rows, string why)
    {
        var said = game.Call("edit", Body(rows: rows), "picture=0", "do=" + step);
        Assert.True(said.Failed);
        Assert.Contains(why, said.Text);
    }

    [Fact]
    public void A_fade_centred_is_half_at_the_joint()
    {
        var name = Body();
        Assert.All(Row(Done(name, "weights x>0 fade=LeftArm,LeftForeArm over=0.12").Mesh, Joint, 1f), v => Assert.Equal(0f, On(Read(name), v, "LeftForeArm"), 3));
        var (mesh, _) = Done(name, "weights x>0 fade=LeftArm,LeftForeArm over=0.12 centre=on");
        Assert.All(Row(mesh, Joint, 1f), v => Assert.Equal(0.5f, On(mesh, v, "LeftForeArm"), 3));
        Assert.All(Row(mesh, Joint - 0.03f, 1f), v => Assert.Equal(0.25f, On(mesh, v, "LeftForeArm"), 3));
        Assert.All(Row(mesh, Joint + 0.06f, 1f), v => Assert.Equal(1f, On(mesh, v, "LeftForeArm"), 3));
    }

    private MeshFile Read(string name) => MeshFile.Parse(File.ReadAllText(Path.Combine(game.Root, "assets", name + ".mesh")), name);
}
