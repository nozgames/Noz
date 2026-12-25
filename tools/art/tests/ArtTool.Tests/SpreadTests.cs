//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `weights .. spread=`: a bone's share falls evenly over the surface, never rises on the way, doesn't cross a gap, keeps
//  shut what lies at one place, moves layers alike and both sides of a body as mirror images.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class SpreadTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private const string Bones = "bones {\n    bone Hips { head 0 0 0; length 0.1 }\n    bone Spine parent=Hips { head 0 0.1 0; length 0.3 }\n"
        + "    bone LeftArm parent=Spine { head 0.5 0 0; rot 0 0 -90; length 0.3 }\n    bone LeftForeArm parent=LeftArm { head 0.8 0 0; rot 0 0 -90; length 0.2 }\n"
        + "    bone RightArm parent=Spine { head -0.5 0 0; rot 0 0 90; length 0.3 }\n    bone RightForeArm parent=RightArm { head -0.8 0 0; rot 0 0 90; length 0.2 }\n}\n";

    // A sheet of points, row by row, each with its weights; turned: it looks the other way.
    private static string Sheets(params (int Wide, int High, Func<int, int, Vector3> At, Func<int, int, string> Weights, bool Turned)[] sheets)
    {
        var (points, faces, n) = (new StringBuilder(), new StringBuilder(), 0);
        foreach (var (wide, high, at, weights, turned) in sheets)
        {
            for (var y = 0; y <= high; y++)
                for (var x = 0; x <= wide; x++)
                    points.Append(CultureInfo.InvariantCulture, $"    v {at(x, y).X:0.#####} {at(x, y).Y:0.#####} {at(x, y).Z:0.#####} {{ {weights(x, y)} }}\n");
            for (var y = 0; y < high; y++)
                for (var x = 0; x < wide; x++)
                {
                    int[] v = [n + y * (wide + 1) + x, n + y * (wide + 1) + x + 1, n + (y + 1) * (wide + 1) + x + 1, n + (y + 1) * (wide + 1) + x];
                    faces.Append($"    f {string.Join(' ', turned ? v.Reverse() : v)} gradient=green\n");
                }
            n += (wide + 1) * (high + 1);
        }
        return $"version 1\npalette paint\n{Bones}vertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n";
    }

    private MeshFile Done(string text, string step, out string said)
    {
        var name = $"spread_{_next++}";
        game.Write($"assets/{name}.mesh", text);
        var answer = game.Call("edit", name, "picture=0", "do=" + step);
        Assert.False(answer.Failed, answer.Text);
        said = answer.Text;
        var mesh = game.Studio.Model(name, game.Root).Source;
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count), v => { Assert.InRange(mesh.WeightsOf(v)!.Length, 1, 4); Assert.Equal(1f, mesh.WeightsOf(v)!.Sum(w => w.Weight), 2); });
        return mesh;
    }

    private static float Of(MeshFile mesh, int v, string bone = "LeftArm") => mesh.WeightsOf(v)!.Where(w => w.Bone == bone).Sum(w => w.Weight);

    // A strip along x, 5 cm a square: the trunk's up to 0.5, the arm's from there, the forearm's at the end.
    private static string Strip => Sheets((20, 3, (x, y) => new Vector3(x * 0.05f, y * 0.05f, 0f), (x, _) => x < 10 ? "w Hips 0.25; w Spine 0.75" : x < 18 ? "w LeftArm 1" : "w LeftForeArm 1", false));

    [Fact]
    public void It_falls_evenly_and_the_others_keep_their_proportion()
    {
        var mesh = Done(Strip, "weights all spread=LeftArm reach=0.2 whole=0.1", out var said);
        float[] row = [.. Enumerable.Range(21, 21).Select(v => Of(mesh, v))];
        Assert.Contains("LeftArm spread over", said);
        // Where it went over lies between 9 and 10: 0.475. Nothing from 0.275 on, all of it at 0.575.
        Assert.Equal(0f, row[5]);
        Assert.Equal(1f, row[12]);
        Assert.All(Enumerable.Range(0, 17), x => Assert.True(row[x + 1] >= row[x] - 1e-3f, $"{x}: {row[x]} {row[x + 1]}"));
        Assert.All(Enumerable.Range(6, 5), x => Assert.InRange(row[x + 1] - row[x], 0.12f, 0.17f));
        // What the trunk had goes back alike, also where the arm had all of it.
        Assert.All(Enumerable.Range(6, 6), x => Assert.Equal(3f, Of(mesh, 21 + x, "Spine") / Of(mesh, 21 + x, "Hips"), 0.1f));
        // The elbow is no border of it.
        Assert.Equal((0f, 1f), (Of(mesh, 21 + 18), Of(mesh, 21 + 18, "LeftForeArm")));
        Assert.Equal((1f, 0f), (Of(mesh, 21 + 17), Of(mesh, 21 + 17, "LeftForeArm")));
    }

    [Fact]
    public void A_look_tints_what_hangs_on_a_bone()
    {
        game.Write("assets/tinted.mesh", Strip);
        var model = game.Studio.Model("tinted", game.Root);
        Vector4 At(Model of, float x) => of.Pose()[0].Vertices.MinBy(v => MathF.Abs(v.Position.X - x)).Color0;
        // One bone: nothing, all. Several: each its own.
        var one = model.InShares(["LeftArm"]);
        var (none, all) = (At(one, 0f), At(one, 0.7f));
        Assert.True(MathF.Abs(none.X - none.Z) < 0.1f && all.X > 0.8f && all.Z < 0.2f);
        var two = model.InShares(["LeftArm", "LeftForeArm"]);
        Assert.True(At(two, 0.7f).X > 0.8f && At(two, 1f).Z > 0.8f);
        Assert.Contains("LeftArm moves 32 vertices, 32 of them alone", new Shares(model.Whole.Mesh, "tinted", ["LeftArm"]).Words);
        Assert.Contains("has no bone `Tail`: ", game.Call("look", "tinted", "weights=Tail").Text);
    }

    [Fact]
    public void Another_way_has_another_reach_and_one_bone_alone_can_give()
    {
        // A square whose right third is the arm's: to the left far, up and down nothing.
        var text = Sheets((20, 20, (x, y) => new Vector3(x * 0.05f, y * 0.05f, 0f), (x, y) => x > 9 && y is > 7 and < 13 ? "w LeftArm 1" : "w Hips 0.5; w Spine 0.5", false));
        var mesh = Done(text, "weights all spread=LeftArm reach=0.25,up:0,down:0 whole=0.05", out _);
        Assert.True(Of(mesh, 10 * 21 + 7) > 0.2f);
        Assert.True(Of(mesh, 15 * 21 + 14) < 0.02f && Of(mesh, 5 * 21 + 14) < 0.02f);
        mesh = Done(text, "weights all spread=LeftArm reach=0.25 gives=Spine", out _);
        Assert.All(Enumerable.Range(0, 9), x => Assert.Equal(0.5f, Of(mesh, 10 * 21 + x, "Hips"), 0.02f));
        // With a number: so much where it is named, and less from there on.
        mesh = Done(text, "weights all spread=RightArm:0.6 whole=box:0,0.4,-1,0.1,0.6,1 reach=0.2", out _);
        Assert.Equal(0.6f, Of(mesh, 10 * 21, "RightArm"), 0.01f);
        Assert.InRange(Of(mesh, 10 * 21 + 4, "RightArm"), 0.05f, 0.5f);
        Assert.Equal(0f, Of(mesh, 10 * 21 + 12, "RightArm"));
    }

    // Down along the arm, round the pit and up along the flank, 2 cm from one to the other.
    [Fact]
    public void It_goes_over_the_surface_and_not_over_a_gap()
    {
        Vector3 At(int x, int y)
        {
            var along = x * 0.03f;
            return along < 0.3f ? new Vector3(0.02f, 0.3f - along, y * 0.05f) : along < 0.33f ? new Vector3(0.01f, -0.01f, y * 0.05f) : new Vector3(0f, along - 0.33f, y * 0.05f);
        }
        var mesh = Done(Sheets((21, 2, At, (x, _) => x < 4 ? "w LeftArm 1" : "w Spine 1", false)), "weights all spread=LeftArm reach=0.12 whole=0.05", out var said);
        Assert.True(Of(mesh, 22 + 5) > 0.2f, said);
        // Beside the arm's beginning, two centimetres off, and on the way there.
        Assert.All(Enumerable.Range(9, 13), x => Assert.Equal(0f, Of(mesh, 22 + x)));
        Assert.DoesNotContain("of a layer", said);
    }

    [Fact]
    public void What_lies_at_one_place_stays_there_and_layers_go_alike()
    {
        static string Weights(int x, int _) => x < 10 ? "w Spine 1" : "w LeftArm 1";
        // Two pieces that meet along a row with points of their own, and a lining 4 mm behind, half a square aside.
        var mesh = Done(Sheets(
            (20, 2, (x, y) => new Vector3(x * 0.05f, y * 0.05f, 0f), Weights, false),
            (20, 2, (x, y) => new Vector3(x * 0.05f, 0.1f + y * 0.05f, 0f), Weights, false),
            (20, 4, (x, y) => new Vector3(x * 0.05f, y * 0.05f, -0.004f), (x, _) => x < 12 ? "w Spine 1" : "w LeftArm 1", true)),
            "weights all spread=LeftArm reach=0.2 whole=0.1", out var said);
        Assert.Contains("of a layer go as the one on them", said);
        Assert.All(Enumerable.Range(0, 21), x => Assert.Equal(mesh.WeightsOf(42 + x)!, mesh.WeightsOf(63 + x)!));
        Assert.All(Enumerable.Range(0, 21), x => Assert.InRange(Of(mesh, 126 + 42 + x) - Of(mesh, 42 + x), -0.06f, 0.06f));
    }

    [Fact]
    public void A_body_alike_on_both_sides_stays_so()
    {
        var text = Sheets((40, 2, (x, y) => new Vector3((x - 20) * 0.04f, y * 0.05f, 0f), (x, _) => x > 25 ? "w LeftArm 1" : x < 15 ? "w RightArm 1" : "w Spine 1", false));
        // So far that both meet over the middle.
        var mesh = Done(text, "weights x>-0.001 spread=LeftArm reach=0.3 whole=0.1 both=on", out _);
        for (var x = 0; x <= 40; x++)
        {
            Assert.Equal(Of(mesh, 41 + x), Of(mesh, 41 + 40 - x, "RightArm"), 0.002f);
            Assert.Equal(Of(mesh, 41 + x, "Spine"), Of(mesh, 41 + 40 - x, "Spine"), 0.002f);
        }
        Assert.InRange(Of(mesh, 41 + 23), 0.2f, 0.7f);
        Assert.Contains("reach=, whole= and gives= go with spread=", game.Call("edit", $"spread_{_next - 1}", "picture=0", "do=weights all to=Spine reach=0.2").Text);
    }
}
