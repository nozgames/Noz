//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `weights` by where a corner lies: the rows round a joint, a share by distance, and the other side by its place where it is cut
//  otherwise. On two limbs straight up beside a trunk, of as many rows and sides as a test asks for.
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

    [Fact]
    public void A_share_by_distance_is_exactly_that_and_nothing_past_the_last()
    {
        var name = Body();
        Done(name, "weights all to=LeftShoulder share=0.3");
        const string Step = "weights x>0 to=LeftShoulder at=LeftArm by=8:.5,14:.28,17:0";
        var (mesh, said) = Done(name, Step);
        Assert.Contains("held some and hold nothing of it now", said);
        var far = Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].X > 0f).Select(v => (Far: Vector3.Distance(mesh.Vertices[v], new(0.2f, Root, 0f)), Share: On(mesh, v, "LeftShoulder"), Sum: mesh.WeightsOf(v)!.Sum(w => w.Weight))).OrderBy(v => v.Far).ToArray();
        Assert.All(far, v => Assert.Equal(1f, v.Sum, 3));
        Assert.All(far.Where(v => v.Far <= 0.08f), v => Assert.Equal(0.5f, v.Share, 3));
        Assert.All(far.Where(v => v.Far >= 0.17f), v => Assert.Equal(0f, v.Share));
        Assert.Contains(far, v => v.Share is > 0.28f and < 0.5f);
        Assert.All(far.Zip(far.Skip(1)), p => Assert.True(p.Second.Share <= p.First.Share + 0.001f));
        // Set, not added; and the other side was not named.
        var again = Done(name, Step).Mesh;
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count), v => Assert.Equal(On(mesh, v, "LeftShoulder"), On(again, v, "LeftShoulder"), 3));
        Assert.All(Row(mesh, Joint, -1f), v => Assert.Equal(0.3f, On(mesh, v, "LeftShoulder"), 3));
    }

    [Theory]
    [InlineData("weights x>0 to=LeftShoulder by=8:.5", "needs at=")]
    [InlineData("weights x>0 to=LeftShoulder at=LeftArm by=8:.5,4:0", "goes outward")]
    [InlineData("weights x>0 to=LeftShoulder at=LeftArm", "all three")]
    [InlineData("weights x>0 to=LeftShoulder at=RightArm by=2:.5", "the nearest is")]
    public void A_share_by_distance_that_can_not_be_is_told(string step, string why)
    {
        var said = game.Call("edit", Body(), "picture=0", "do=" + step);
        Assert.True(said.Failed);
        Assert.Contains(why, said.Text);
    }

    [Fact]
    public void The_other_side_cut_otherwise_is_done_by_its_place()
    {
        var name = Body(across: 23, around: 11);
        var (mesh, said) = Done(name, "weights x>0 to=LeftShoulder at=LeftArm by=8:.5,14:.28,17:0 both=on");
        Assert.Contains("the other side is cut otherwise there", said);
        Assert.DoesNotContain("without a twin", said);
        var its = Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].X < 0f).Select(v => (Far: Vector3.Distance(mesh.Vertices[v], new(-0.2f, Root, 0f)), Share: On(mesh, v, "RightShoulder"), Wrong: On(mesh, v, "LeftShoulder"))).ToArray();
        Assert.All(its, v => Assert.Equal(0f, v.Wrong));
        Assert.All(its.Where(v => v.Far < 0.06f), v => Assert.Equal(0.5f, v.Share, 1));
        Assert.Contains(its, v => v.Share is > 0.05f and < 0.4f);
        Assert.All(its.Where(v => v.Far > 0.21f), v => Assert.Equal(0f, v.Share));
    }

    [Fact]
    public void Where_nothing_lies_opposite_it_is_told()
    {
        // The sleeve is on one side only, a centimetre over the skin, whose other side takes from the skin and not from it.
        var name = Body(sleeve: true);
        var (_, said) = Done(name, "weights x>0 to=LeftShoulder at=LeftArm by=30:.5,60:0 both=on");
        Assert.DoesNotContain("cut otherwise", said);
        var none = game.Call("edit", Body(across: 1, around: 3), "picture=0", "do=weights box:0.24,1.2,-0.1,0.3,1.25,0.1 to=LeftForeArm both=on");
        Assert.False(none.Failed, none.Text);
        Assert.Contains("have no twin", none.Text);
    }

    // Two legs down from the hips that touch on the middle of the body: what lies there is of both.
    [Theory]
    [InlineData("weights joint=LeftUpLeg rows=.2,.5,.8 both=on")]
    [InlineData("weights x>-0.001 to=LeftUpLeg at=LeftUpLeg by=0:.5,20:1 both=on")]
    [InlineData("weights x>-0.001 to=LeftUpLeg between=0,1.1,0:0,0.8,0 both=on")]
    [InlineData("weights x>-0.001 to=LeftUpLeg share=0.5 both=on")]
    public void What_lies_on_the_middle_is_of_both_sides(string step)
    {
        var name = $"jointed_{_next++}";
        var (points, faces, count) = (new StringBuilder(), new StringBuilder(), 0);
        foreach (var x in new[] { 0.1f, -0.1f })
        {
            for (var row = 0; row <= 20; row++)
                for (var s = 0; s < 8; s++)
                    points.Append(FormattableString.Invariant($"    v {x + 0.1f * MathF.Sin(s * MathF.Tau / 8):0.####} {1.2f - row * 0.03f:0.####} {0.1f * MathF.Cos(s * MathF.Tau / 8):0.####} {{ w Hips 1 }}\n"));
            for (var row = 0; row < 20; row++)
                for (var s = 0; s < 8; s++) faces.Append($"    f {count + row * 8 + s} {count + row * 8 + 8 + s} {count + row * 8 + 8 + (s + 1) % 8} {count + row * 8 + (s + 1) % 8} gradient=green\n");
            count += 21 * 8;
        }
        const string Down = "rot 180 0 0; length 0.4";
        game.Write($"assets/{name}.mesh", $"version 1\npalette paint\nbones {{\n    bone Hips {{ head 0 1.2 0; {Down} }}\n    bone LeftUpLeg parent=Hips {{ head 0.1 0.9 0; {Down} }}\n    bone RightUpLeg parent=Hips {{ head -0.1 0.9 0; {Down} }}\n}}\nvertices {{\n{points}}}\nfaces part=figure {{\n{faces}}}\n");
        var (mesh, _) = Done(name, step);
        int[] middle = [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => MathF.Abs(mesh.Vertices[v].X) < 1e-3f)];
        Assert.Equal(42, middle.Length);
        Assert.All(middle, v => Assert.Equal(On(mesh, v, "LeftUpLeg"), On(mesh, v, "RightUpLeg"), 0.0015f));
        Assert.Contains(middle, v => On(mesh, v, "LeftUpLeg") > 0.2f);
        Assert.All(Enumerable.Range(0, count / 2), v => Assert.Equal(0f, mesh.Vertices[v].X > 0.01f ? On(mesh, v, "RightUpLeg") : 0f));
    }

    [Fact]
    public void Two_ways_to_say_a_share_are_refused()
    {
        var answer = game.Call("edit", Body(), "picture=0", "do=weights all to=LeftArm between=0,1,0:0,2,0 at=LeftArm by=0:1,10:0");
        Assert.True(answer.Failed);
        Assert.Contains("between= and by=", answer.Text);
    }
}
