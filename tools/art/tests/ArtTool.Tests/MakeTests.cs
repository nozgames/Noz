//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Steps that make faces: they face outward by themselves, a sheet gets a thickness, and a closed hole shows no line.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class MakeTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string New(string vertices, string faces)
    {
        var name = $"made_{_next++}";
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        foreach (var v in vertices.Split(';')) text.Append($"    v {v.Trim()}\n");
        text.Append("}\nfaces part=body {\n");
        foreach (var f in faces.Split(';')) text.Append($"    f {f.Trim()}{(f.Contains("gradient") ? "" : " gradient=green")}\n");
        game.Write($"assets/{name}.mesh", text.Append("}\n").ToString());
        return name;
    }

    private Answer Edit(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);
    private (MeshFile Mesh, string Said) Done(string mesh, params string[] steps)
    {
        var answer = Edit(mesh, steps);
        Assert.False(answer.Failed, answer.Text);
        return (game.Studio.Model(mesh, game.Root).Source, answer.Text);
    }

    private static Vector3 Normal(MeshFile mesh, int face) => Choice.Normal(mesh, mesh.Faces.ElementAt(face));

    // Two squares side by side on the ground, up; the right one at x 0.1 to 0.2, its twin at -0.2 to -0.1.
    private string Ground() => New("0.1 0 0; 0.2 0 0; 0.2 0 -0.1; 0.1 0 -0.1; -0.1 0 0; -0.2 0 0; -0.2 0 -0.1; -0.1 0 -0.1", "0 1 2 3; 7 6 5 4");

    [Theory]
    [InlineData("0.2,0,0 0.3,0,0 0.3,0,-0.1 0.2,0,-0.1", false)]
    [InlineData("0.2,0,-0.1 0.3,0,-0.1 0.3,0,0 0.2,0,0", true)]
    public void A_face_turns_as_its_neighbour_does_and_its_twin_too(string corners, bool turned)
    {
        var name = Ground();
        var (mesh, said) = Done(name, $"add {corners} both=on");
        Assert.Equal(4, mesh.FaceCount);
        Assert.All(Enumerable.Range(0, 4), f => Assert.Equal(1f, Normal(mesh, f).Y, 3));
        Assert.Equal(12, mesh.Vertices.Count);
        Assert.Equal(turned, said.Contains("turned round"));
        Assert.Contains("2 faces added", said);
    }

    [Fact]
    public void A_face_is_turned_only_where_that_is_known_or_wished()
    {
        var alone = Done(Ground(), "add 0.5,0,-0.1 0.6,0,-0.1 0.6,0,0");
        Assert.Contains("facing as told: no open edge borders it", alone.Said);
        Assert.Equal("green", alone.Mesh.Faces.Last().Gradient);
        var kept = Done(Ground(), "add 0.2,0,-0.1 0.3,0,-0.1 0.3,0,0 0.2,0,0 turn=keep");
        Assert.Contains("against its neighbours as told", kept.Said);
        Assert.Contains("lies across the middle", Done(Ground(), "add -0.1,0,0 0.1,0,0 0.1,0,-0.1 -0.1,0,-0.1 both=on").Said);
        // A part of its own, and what it left can be named.
        var (mesh, _) = Done(Ground(), "add 0.2,0,0 0.3,0,0 0.3,0,-0.1 part=flap both=on", "colour last gradient=red");
        Assert.All(mesh.Groups.Single(g => g.Part == "flap").Faces, f => Assert.Equal("red", f.Gradient));
        Assert.Equal(2, mesh.Faces.Count(f => f.Gradient == "red"));
    }

    [Theory]
    [InlineData("0.2,0,0 0.3,0.05,0 0.3,0,-0.1 0.2,0,-0.1")]
    [InlineData("0.2,0,-0.1 0.3,0,-0.1 0.3,0.05,0 0.2,0,0")]
    public void The_diagonal_of_a_bent_face_is_told_or_taken(string corners)
    {
        var name = Ground();
        var (mesh, said) = Done(name, $"add {corners}");
        var told = System.Text.RegularExpressions.Regex.Match(said, "cut ([1-4])-([1-4])");
        Assert.True(told.Success, said);
        // It is the one the importer cuts.
        var face = mesh.Faces.Single(f => f.Vertices.Any(v => mesh.Vertices[v].X > 0.25f));
        var given = corners.Split(' ').Select(c => Steps.Three(c)!.Value).ToArray();
        var cut = MeshImporter.Triangulate(mesh.Vertices, face.Vertices, Choice.Normal(mesh, face));
        Vector3 At(int k) => mesh.Vertices[face.Vertices[k]];
        var ends = new[] { given[int.Parse(told.Groups[1].Value) - 1], given[int.Parse(told.Groups[2].Value) - 1] };
        Assert.All(cut, t => Assert.All(ends, e => Assert.Contains(new[] { At(t.Item1), At(t.Item2), At(t.Item3) }, p => Vector3.Distance(p, e) < 1e-4f)));
        foreach (var diagonal in new[] { "1-3", "2-4" })
        {
            (mesh, _) = Done(Ground(), $"add {corners} diagonal={diagonal}");
            Assert.Equal(4, mesh.FaceCount);
            var k = diagonal[0] - '1';
            Assert.All(mesh.Faces.Where(f => f.Vertices.Any(v => mesh.Vertices[v].X > 0.25f)), f => Assert.All(new[] { given[k], given[k + 2] }, e => Assert.Contains(f.Vertices, v => Vector3.Distance(mesh.Vertices[v], e) < 1e-4f)));
            Assert.All(Enumerable.Range(0, 4), f => Assert.True(Normal(mesh, f).Y > 0f));
        }
    }

    // A roof of two squares with a right angle between them.
    private string Roof(string more = "") => New("0 0.1 0; 0.1 0 0; 0.1 0 -0.2; 0 0.1 -0.2; -0.1 0 0; -0.1 0 -0.2", "0 1 2 3; 4 0 3 5" + more);

    [Theory]
    [InlineData(0.01f)]
    [InlineData(-0.01f)]
    public void A_sheet_gets_a_thickness_with_walls_at_its_rims(float by)
    {
        var (mesh, said) = Done(Roof(), FormattableString.Invariant($"thicken all by={by} gradient=red"));
        Assert.Contains("6 walls", said);
        Assert.Equal(2 + 2 + 6, mesh.FaceCount);
        Assert.Empty(Rim.Of(mesh));
        // As thick at the bend as at the ends: each reverse lies so far behind its front.
        var faces = mesh.Faces.ToArray();
        var backs = Enumerable.Range(0, faces.Length).Where(f => faces[f].Gradient == "red").ToArray();
        Assert.Equal(2, backs.Length);
        foreach (var back in backs)
        {
            var front = Enumerable.Range(0, 10).Single(f => !backs.Contains(f) && Vector3.Dot(Normal(mesh, f), Normal(mesh, back)) < -0.999f && MathF.Abs(Normal(mesh, f).Y) > 0.5f);
            Assert.All(faces[back].Vertices, v => Assert.Equal(0.01f, Vector3.Dot(mesh.Vertices[faces[front].Vertices[0]] - mesh.Vertices[v], Normal(mesh, front)), 3));
        }
        // All of it looks outward: its volume is that of the two plates.
        var volume = faces.Sum(f => Enumerable.Range(1, f.Vertices.Length - 2).Sum(k => Vector3.Dot(mesh.Vertices[f.Vertices[0]], Vector3.Cross(mesh.Vertices[f.Vertices[k]], mesh.Vertices[f.Vertices[k + 1]])) / 6f));
        Assert.InRange(volume, 0.0004f, 0.0006f);
        Assert.Equal(12, mesh.SharpEdges.Count);
    }

    [Fact]
    public void A_reverse_at_the_same_place_is_replaced_and_a_sheet_that_goes_on_is_told()
    {
        var (mesh, said) = Done(Roof("; 3 2 1 0 gradient=red; 5 3 0 4 gradient=red"), "thicken all by=0.01");
        Assert.Contains("2 faces gone that lay there as a reverse", said);
        Assert.Equal(10, mesh.FaceCount);
        Assert.Equal(2, mesh.Faces.Count(f => f.Gradient == "red"));
        Assert.Empty(Rim.Of(mesh));
        (_, said) = Done(Roof(), "thicken x>0.01 by=0.01");
        Assert.Contains("at 1 edges the sheet goes on", said);
        Assert.Contains("needs by=", Edit(Roof(), "thicken all").Text);
    }

    // A slab, and before it a block without a back whose bottom lies in the plane of the slab's: its open end is inside the
    // slab, or in front of it.
    private string Toe(float back) => New(
        "-0.1 0.0007 -0.2; 0.1 0.0007 -0.2; 0.1 0.0007 0; -0.1 0.0007 0; -0.1 0.1 -0.2; 0.1 0.1 -0.2; 0.1 0.1 0; -0.1 0.1 0;"
        + FormattableString.Invariant($"-0.03 0 {back}; 0.03 0 {back}; 0.03 0 0.1; -0.03 0 0.1; -0.03 0.05 {back}; 0.03 0.05 {back}; 0.03 0.05 0.1; -0.03 0.05 0.1"),
        "0 1 2 3; 7 6 5 4; 3 2 6 7; 1 0 4 5; 2 1 5 6; 0 3 7 4; 8 9 10 11; 15 14 13 12; 11 10 14 15; 10 9 13 14; 8 11 15 12");

    [Fact]
    public void A_hole_nobody_sees_is_not_closed_where_that_would_draw_a_line()
    {
        var inside = Toe(-0.05f);
        var answer = Edit(inside, "fill z>0.01");
        Assert.True(answer.Failed);
        Assert.Contains("nobody sees it", answer.Text);
        Assert.Contains("faces:0", answer.Text);
        Assert.Equal(12, Done(inside, "fill z>0.01 buried=on").Mesh.FaceCount);
        // Seen, it is closed, and outward.
        var (mesh, _) = Done(Toe(0.03f), "fill z>0.01");
        Assert.Equal(12, mesh.FaceCount);
        Assert.Empty(Rim.Of(mesh));
        Assert.Contains(Enumerable.Range(0, 12), f => Normal(mesh, f).Z < -0.99f && mesh.Vertices[mesh.Faces.ElementAt(f).Vertices[0]].Z > 0.02f);
    }

    [Fact]
    public void What_closes_a_hole_in_a_plane_is_a_piece_of_that_plane()
    {
        // A flat ring: its outline is no hole, what it goes round is one.
        var name = New("0 0 0; 0.3 0 0; 0.3 0 -0.3; 0 0 -0.3; 0.1 0 -0.1; 0.2 0 -0.1; 0.2 0 -0.2; 0.1 0 -0.2",
            "0 1 5 4 tone=0.8; 1 2 6 5 tone=0.8; 2 3 7 6 tone=0.8; 3 0 4 7 tone=0.8");
        var (mesh, _) = Done(name, "plane all to=top", "fill plane:top");
        Assert.Equal(5, mesh.FaceCount);
        var made = Enumerable.Range(0, 5).Single(f => mesh.Faces.ElementAt(f).Vertices.All(v => mesh.Vertices[v].X is > 0.05f and < 0.25f));
        Assert.Equal("top", mesh.Faces.ElementAt(made).Plane);
        Assert.Equal(0.8f, mesh.Faces.ElementAt(made).CornerTone(0), 3);
        Assert.True(Normal(mesh, made).Y > 0.99f);
    }

    // `add` takes no number from anybody: the next one may name vertices as well.
    [Fact]
    public void Vertices_keep_their_numbers_until_one_goes()
    {
        var name = Ground();
        Done(name, "add v1 0.3,0,0 0.3,0,-0.1 v2", "add v4 v7 0,0,-0.1 0,0,0", "move vertices:0 by=0,0.01,0");
        var gone = Edit(name, "delete faces:0", "add v4 v7 0,0.1,0");
        Assert.True(gone.Failed);
        Assert.Contains("changed the numbers", gone.Text);
    }

    // Two islands on the ground, a sharp edge between them: each its own mean by area, a colour of the palette for itself.
    [Fact]
    public void Each_plane_gets_its_mean_tone_and_no_two_colours_are_mixed()
    {
        const string points = "0 0 0; 1 0 0; 1 0 -1; 0 0 -1; 4 0 0; 4 0 -1; 0 1 0; 1 1 0; 2 1 0; 2 0 0; 3 0 0; 3 1 0";
        const string faces = "0 1 2 3 gradient=green tone=0.2; 1 4 5 2 gradient=green tone=0.4; 0 6 7 1 gradient=red tone=0.6; 9 8 11 10 gradient=red tone=0.9";
        var name = New(points, faces);
        // One plane of two colours, too.
        var (mesh, said) = Done(name, "plane faces:0-2 to=corner", "colour all tone=mean");
        Assert.Equal([0.35f, 0.35f, 0.6f, 0.9f], mesh.Faces.Select(f => f.CornerTone(0)));
        Assert.Contains("1 of 3 planes and islands given their mean tone, 2 faces", said);
        // Left out it stays, and a mark painted on it is named.
        var other = New(points, faces.Replace("tone=0.4", "tone=0.9"));
        (mesh, said) = Done(other, "colour all tone=mean except=faces:1,red");
        Assert.Equal([0.2f, 0.9f, 0.6f, 0.9f], mesh.Faces.Select(f => f.CornerTone(0)));
        Assert.Contains("painted on purpose", Done(other, "colour all tone=mean").Said);
        Assert.True(Edit(other, "colour all tone=mean gradient=red").Failed);
        Assert.True(Edit(other, "colour all tone=0.3 except=red").Failed);
    }
}
