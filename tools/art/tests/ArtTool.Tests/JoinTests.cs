//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two pieces of a mesh made one, and weights that are set, copied within the mesh and blended.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class JoinTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string New(string text)
    {
        var name = $"joined_{_next++}";
        game.Write($"assets/{name}.mesh", text);
        return name;
    }

    private Answer Edit(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);
    private MeshFile Done(string mesh, params string[] steps)
    {
        var answer = Edit(mesh, steps);
        Assert.False(answer.Failed, answer.Text);
        return game.Studio.Model(mesh, game.Root).Source;
    }

    // Pipes one over the other, open at both ends, each of its bone and gradient, looking outward.
    private static string Pipes(params (int Sides, float From, float To, float Radius, float X, string Bone, string Gradient)[] pipes)
    {
        var (vertices, faces, first) = (new StringBuilder(), new StringBuilder(), 0);
        foreach (var (sides, from, to, radius, x, bone, gradient) in pipes)
        {
            foreach (var y in new[] { from, to })
                for (var i = 0; i < sides; i++)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.Tau / sides);
                    vertices.Append(FormattableString.Invariant($"    v {x + sin * radius:0.0000} {y} {cos * radius:0.0000} {{ w {bone} 1 }}\n"));
                }
            for (var i = 0; i < sides; i++) faces.Append($"    f {first + i} {first + (i + 1) % sides} {first + sides + (i + 1) % sides} {first + sides + i} gradient={gradient}\n");
            first += sides * 2;
        }
        return "version 1\npalette paint\nbones {\n    bone Hips { head 0 0 0; length 1 }\n    bone Head parent=Hips { head 0 1 0; length 1 }\n}\nvertices {\n" + vertices + "}\nfaces {\n" + faces + "}\n";
    }

    private static readonly string Two = Pipes((8, 0f, 0.1f, 0.05f, 0f, "Hips", "green"), (6, 0.105f, 0.2f, 0.048f, 0f, "Head", "red"));

    [Fact]
    public void A_ring_goes_onto_a_ring_with_other_numbers_of_sides()
    {
        var name = New(Two);
        var answer = Edit(name, "join red to green");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("6 of its 6 vertices went there", answer.Text);
        var mesh = game.Studio.Model(name, game.Root).Source;
        // Only the two far ends are open, and nobody's shape but the ring's has changed.
        var rims = Rim.Of(mesh);
        Assert.Equal([0f, 0.2f], rims.Select(r => mesh.Vertices[r.Vertices[0]].Y).Order());
        Assert.Equal(8, rims.Single(r => mesh.Vertices[r.Vertices[0]].Y == 0f).Vertices.Length);
        Assert.All(mesh.Vertices, v => Assert.Contains(v.Y, new[] { 0f, 0.1f, 0.2f }));
        // The seam is sharp, and its weights lie between the two pieces'.
        var seam = Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].Y == 0.1f).ToHashSet();
        Assert.Equal(seam.Count, mesh.SharpEdges.Count(e => seam.Contains(e.A) && seam.Contains(e.B)));
        Assert.Contains(seam, v => mesh.WeightsOf(v) is { Length: 2 });
    }

    [Fact]
    public void Who_moves_whose_weights_and_how_the_seam_is_are_said()
    {
        var mesh = Done(New(Two), "join red to green moves=to weights=first seam=soft");
        Assert.Empty(mesh.SharpEdges);
        Assert.Equal(2, Rim.Of(mesh).Count);
        Assert.DoesNotContain(mesh.Vertices, v => v.Y == 0.1f);
        Assert.Contains(Enumerable.Range(0, mesh.Vertices.Count), v => mesh.Vertices[v].Y == 0.105f && mesh.WeightsOf(v) is [{ Bone: "Head", Weight: 1f }]);
        mesh = Done(New(Two), "join red to green weights=to");
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].Y == 0.1f), v => Assert.Equal("Hips", Assert.Single(mesh.WeightsOf(v)!).Bone));
    }

    [Fact]
    public void Both_sides_are_joined_each_to_what_is_there()
    {
        // The pipes stand left and right; the right one below has another number of sides.
        var mesh = Done(New(Pipes((8, 0f, 0.1f, 0.05f, 0.2f, "Hips", "green"), (7, 0f, 0.1f, 0.05f, -0.2f, "Hips", "green"), (6, 0.105f, 0.2f, 0.048f, 0.2f, "Head", "red"), (6, 0.105f, 0.2f, 0.048f, -0.2f, "Head", "red"))),
            "join red x>0 to green both=on");
        Assert.Equal(4, Rim.Of(mesh).Count);
    }

    [Fact]
    public void What_lies_under_the_piece_goes()
    {
        // A cap without a bottom over the middle of a box's top, which is cut in nine.
        var name = New(TestGame.Box());
        Done(name, "cut facing:up across=x at=-0.2", "cut facing:up across=x at=0.2", "cut facing:up across=z at=-0.2", "cut facing:up across=z at=0.2",
            "add -0.2,2.01,0.2 0.2,2.01,0.2 0.2,2.4,0.2 -0.2,2.4,0.2 part=cap gradient=red", "add 0.2,2.01,-0.2 -0.2,2.01,-0.2 -0.2,2.4,-0.2 0.2,2.4,-0.2 part=cap gradient=red",
            "add 0.2,2.01,0.2 0.2,2.01,-0.2 0.2,2.4,-0.2 0.2,2.4,0.2 part=cap gradient=red", "add -0.2,2.01,-0.2 -0.2,2.01,0.2 -0.2,2.4,0.2 -0.2,2.4,-0.2 part=cap gradient=red", "add -0.2,2.4,0.2 0.2,2.4,0.2 0.2,2.4,-0.2 -0.2,2.4,-0.2 part=cap gradient=red");
        var answer = Edit(name, "join part:cap to part:body");
        Assert.Contains("1 face under it gone", answer.Text);
        Assert.Empty(Rim.Of(game.Studio.Model(name, game.Root).Source));
        Assert.StartsWith($"{name}: nothing broken", game.Call("check", name).Text);
    }

    [Fact]
    public void What_is_too_far_or_has_no_open_edge_is_told_with_what_to_do()
    {
        var far = Pipes((8, 0f, 0.1f, 0.05f, 0f, "Hips", "green"), (6, 0.2f, 0.3f, 0.048f, 0f, "Head", "red"));
        var text = Edit(New(far), "join red to green").Text;
        Assert.Contains("within=", text);
        Assert.Contains("100 mm away", text);
        Assert.Contains("no open edge", Edit(New(TestGame.Box()), "join facing:up to facing:front").Text);
        Assert.Contains("join <faces", Edit(New(far), "join red").Text);
    }

    // A cap over a box's top that has an edge under one of its four sides only.
    [Fact]
    public void An_edge_that_closes_nowhere_is_joined_as_far_as_it_goes()
    {
        var name = New(TestGame.Box());
        Done(name, "cut facing:up across=z at=0.2",
            "add -0.2,2.01,0.2 0.2,2.01,0.2 0.2,2.4,0.2 -0.2,2.4,0.2 part=cap gradient=red", "add 0.2,2.01,-0.2 -0.2,2.01,-0.2 -0.2,2.4,-0.2 0.2,2.4,-0.2 part=cap gradient=red",
            "add 0.2,2.01,0.2 0.2,2.01,-0.2 0.2,2.4,-0.2 0.2,2.4,0.2 part=cap gradient=red", "add -0.2,2.01,-0.2 -0.2,2.01,0.2 -0.2,2.4,0.2 -0.2,2.4,-0.2 part=cap gradient=red", "add -0.2,2.4,0.2 0.2,2.4,0.2 0.2,2.4,-0.2 -0.2,2.4,-0.2 part=cap gradient=red");
        var refused = Edit(name, "join part:cap to part:body within=0.05");
        Assert.True(refused.Failed);
        Assert.Contains("open=on", refused.Text);
        var answer = Edit(name, "join part:cap to part:body within=0.05 open=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("2 of its 4 vertices went there", answer.Text);
        Assert.Contains("still open: 3 edges", answer.Text);
    }

    // The open edge of an upper pipe, round the lower one: laid under it, and by its points as well.
    [Fact]
    public void A_row_is_tucked_under_another_surface()
    {
        static float Round(Vector3 p) => MathF.Sqrt(p.X * p.X + p.Z * p.Z);
        foreach (var how in new[] { "tuck red behind green by=0.002", "tuck points red y<0.09 behind green by=0.002" })
        {
            var mesh = Done(New(Pipes((8, 0f, 0.1f, 0.05f, 0f, "Hips", "green"), (8, 0.08f, 0.2f, 0.052f, 0f, "Head", "red"))), how);
            var row = mesh.Vertices.Where(v => MathF.Abs(v.Y - 0.08f) < 0.001f).ToArray();
            Assert.Equal(8, row.Length);
            Assert.All(row, v => Assert.InRange(Round(v), 0.0475f, 0.0482f));
            Assert.Equal(8, mesh.Vertices.Count(v => v.Y == 0.2f && MathF.Abs(Round(v) - 0.052f) < 1e-4f));
        }
        Assert.Contains("tuck <points or faces> behind <faces>", Edit(New(Two), "tuck red by=0.002").Text);
    }

    // The upper pipe's other end is named along with its open edge: 32 cm off, it is no row to be tucked.
    [Fact]
    public void What_lies_far_off_is_not_tucked_and_is_named()
    {
        var pipes = Pipes((8, 0f, 0.1f, 0.05f, 0f, "Hips", "green"), (8, 0.08f, 0.42f, 0.052f, 0f, "Head", "red"));
        var name = New(pipes);
        var said = Edit(name, "tuck points red behind green by=0.002");
        Assert.True(said.Failed);
        Assert.Contains("8 of its 16 vertices lie more than 5 cm from green", said.Text);
        Assert.Matches(@"\d+ at [-\d.]+,0\.42,[-\d.]+ 32 cm", said.Text);
        Done(name, "tuck points red behind green by=0.002 far=0.33");
    }

    // A plate 5 mm thick: a top, walls that end 1 mm below it on points of their own, and a bottom.
    private static string Plate(float gap = 0.001f)
    {
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        foreach (var y in new[] { 0.005f, 0.005f - gap, 0f })
            foreach (var (x, z) in new[] { (0f, 0f), (0.1f, 0f), (0.1f, -0.1f), (0f, -0.1f) }) text.Append(FormattableString.Invariant($"    v {x} {y:0.0000} {z}\n"));
        text.Append("}\nfaces part=body {\n    f 0 1 2 3 gradient=green plane=lapel_top\n    f 11 10 9 8 gradient=green plane=under\n");
        for (var k = 0; k < 4; k++) text.Append($"    f {8 + k} {8 + (k + 1) % 4} {4 + (k + 1) % 4} {4 + k} gradient=green plane=lapel_edge\n");
        return text.Append("}\n").ToString();
    }

    // Reaching farther than the wall is thick, it joins the top to its wall and never the top to the bottom.
    [Theory]
    [InlineData("weld all within=0.0055", true)]
    [InlineData("weld along=lapel_edge/lapel_top within=0.0055", false)]
    [InlineData("weld along=lapel_*/lapel_* within=0.0055", null)]
    public void A_weld_joins_no_two_sides_of_one_wall(string step, bool? left)
    {
        var answer = Edit(New(Plate()), step);
        if (left == null) { Assert.True(answer.Failed, answer.Text); return; }
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("4 vertices welded into others", answer.Text);
        Assert.Equal(left.Value, answer.Text.Contains("4 they are the two sides of one wall (the first at 0,0.005,0)", StringComparison.Ordinal));
        var mesh = Done(New(Plate()), step);
        Assert.Equal(6, mesh.FaceCount);
        Assert.Equal(8, mesh.Vertices.Count);
        Assert.Empty(Rim.Of(mesh));
    }

    [Fact]
    public void A_weld_of_a_closed_plate_says_why_it_joins_nothing()
    {
        var name = New(Plate());
        Done(name, "weld along=lapel_edge/lapel_top within=0.002");
        var refused = Edit(name, "weld all within=0.0055");
        Assert.True(refused.Failed);
        Assert.Contains("4 they are the two sides of one wall", refused.Text);
        Assert.Contains("no two points of that border", Edit(name, "weld along=lapel_edge/lapel_top within=0.002").Text);
        // The bottom has its points in common with the walls.
        Assert.Contains("no two points of that border", Edit(New(Plate()), "weld along=lapel_edge/lapel_top").Text);
    }

    [Fact]
    public void Weld_says_how_to_go_on_with_unlike_weights_and_blends_them()
    {
        var together = Pipes((6, 0f, 0.1f, 0.05f, 0f, "Hips", "green"), (6, 0.1f, 0.2f, 0.05f, 0f, "Head", "red"));
        var refused = Edit(New(together), "weld all");
        Assert.True(refused.Failed);
        Assert.Contains(": 6 places not welded, their weights differ, and there it tears in motion: `weld all weights=mean`", refused.Text);
        MeshWeight[][] Seam(string how) => Done(New(together), "weld all weights=" + how) is var mesh ? [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].Y == 0.1f).Select(v => mesh.WeightsOf(v)!)] : [];
        Assert.All(Seam("mean"), w => Assert.Equal([0.5f, 0.5f], w.Select(x => x.Weight)));
        Assert.All(Seam("first"), w => Assert.Equal("Hips", Assert.Single(w).Bone));
        Assert.All(Seam("red"), w => Assert.Equal("Head", Assert.Single(w).Bone));
        Assert.Equal(6, Seam("mean").Length);
    }

    [Fact]
    public void Weights_are_set_to_a_value_and_copied_from_other_faces_of_the_mesh()
    {
        var mesh = Done(New(Two), "weights red to=Head:3,Hips:1");
        Assert.All(Enumerable.Range(16, 12), v => Assert.Equal([0.75f, 0.25f], mesh.WeightsOf(v)!.Select(w => w.Weight)));
        Assert.Contains("no bone `Tail`", Edit(New(Two), "weights red to=Tail").Text);
        // A lining within a pipe that goes from one bone to the other takes its weights by height.
        var lined = New(Pipes((8, 0f, 1f, 0.05f, 0f, "Hips", "green"), (8, 0.25f, 0.75f, 0.04f, 0f, "Hips", "red")));
        mesh = Done(lined, "weights points green y>0.9 to=Head", "weights red like=green");
        Assert.All(Enumerable.Range(16, 16), v => Assert.Equal(mesh.Vertices[v].Y, mesh.WeightsOf(v)!.Single(w => w.Bone == "Head").Weight, 2));
    }
}
