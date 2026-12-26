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

    // Two squares, each with its outer far corner raised, its twin's corners the other way round: whatever is laid over another
    // sheet is split over the same corners in both layers and on both sides, where it lies furthest out.
    private string Bent(string up = "0.02") => New($"0.1 0 0; 0.2 0 0; 0.2 {up} -0.1; 0.1 0 -0.1; -0.1 0 0; -0.2 0 0; -0.2 {up} -0.1; -0.1 0 -0.1", "0 1 2 3; 7 6 5 4");

    // Each triangle that lies flat, seen from above, by its corners' places in centimetres.
    private static string[] Lying(MeshFile mesh, bool up, int mirror = 1) => [.. mesh.Faces.Where(f => Choice.Normal(mesh, f).Y * (up ? 1f : -1f) > 0.5f)
        .Select(f => string.Join(' ', f.Vertices.Select(v => $"{(int)MathF.Round(mesh.Vertices[v].X * 100f) * mirror},{(int)MathF.Round(mesh.Vertices[v].Z * 100f)}").Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("thicken all by=0.005", 1, 1)]
    [InlineData("thicken all by=-0.005", 1, 1)]
    [InlineData("cloth all off=0.01 edge=0.005 to=vest;delete part:body", 1, 1)]
    [InlineData("corners new both=on a=0.1,0.5,0 b=0.2,0.5,0 c=0.2,0.52,-0.1 d=0.1,0.5,-0.1;planes both=on lid=d,c,b,a:green/0.5;delete y<0.4", 1, 0)]
    public void A_bent_face_is_split_alike_in_both_layers_and_on_both_sides(string steps, int fronts, int backs)
    {
        var (mesh, said) = Done(Bent(), steps.Split(';'));
        Assert.Contains("2 bent faces split along the outward diagonal", said);
        var (top, under) = (Lying(mesh, true), Lying(mesh, false));
        Assert.Equal(4 * fronts, top.Length);
        Assert.Equal(4 * backs, under.Length);
        if (backs > 0) Assert.Equal(top, under);
        Assert.Equal(top, Lying(mesh, true, -1));
        // The raised corner is on the line across.
        Assert.Contains("10,0 20,-10 20,0", top);
        Assert.Contains("10,-10 10,0 20,-10", top);
    }

    [Fact]
    public void What_is_hardly_bent_stays_a_quad()
    {
        var (mesh, said) = Done(Bent("0.001"), "thicken all by=0.005");
        Assert.DoesNotContain("split", said);
        Assert.All(mesh.Faces, f => Assert.Equal(4, f.Vertices.Length));
        // Its rim alone has a back: the front is split as the back is.
        (mesh, said) = Done(Bent(), "thicken all by=0.005 rim=0.03");
        Assert.Contains("2 bent faces split", said);
        Assert.Equal(4, mesh.Faces.Count(f => Choice.Normal(mesh, f).Y > 0.5f));
    }

    [Fact]
    public void What_is_extruded_gets_its_planes_names()
    {
        var (mesh, said) = Done(Ground(), "plane all to=coat", "extrude x>0 by=0.02 wall=lapel_edge top=lapel_top");
        Assert.Contains("plane lapel_edge: ", said);
        Assert.Equal(["coat", "lapel_edge", "lapel_edge", "lapel_edge", "lapel_edge", "lapel_top"], mesh.Faces.Select(f => f.Plane).Order(StringComparer.Ordinal));
        Assert.Equal(0.02f, mesh.Vertices[mesh.Faces.Single(f => f.Plane == "lapel_top").Vertices[0]].Y, 4);
        // The border between the two is sharp all round.
        var top = mesh.Faces.Single(f => f.Plane == "lapel_top").Vertices;
        Assert.All(Enumerable.Range(0, 4), k => Assert.Contains(mesh.SharpEdges, e => MeshTopology.Key(e.A, e.B) == MeshTopology.Key(top[k], top[(k + 1) % 4])));
        // `last` is what was lifted, and without the words nothing is named.
        (mesh, _) = Done(Ground(), "extrude x>0 by=0.02 both=on", "colour last gradient=red");
        Assert.Equal(2, mesh.Faces.Count(f => f.Gradient == "red"));
        Assert.All(mesh.Faces, f => Assert.Equal("", f.Plane));
    }

    // A mask with a mouth: the back goes only so deep from both its edges, and what lies between them stays a sheet.
    [Fact]
    public void A_sheet_gets_a_back_only_so_deep_from_its_edges()
    {
        var (vertices, faces) = (new List<string>(), new List<string>());
        for (var z = 0; z <= 6; z++) for (var x = 0; x <= 6; x++) vertices.Add(FormattableString.Invariant($"{x * 0.1f:0.0} 0 {-z * 0.1f:0.0}"));
        for (var z = 0; z < 6; z++) for (var x = 0; x < 6; x++) if (x != 1 || z != 1) faces.Add($"{z * 7 + x} {z * 7 + x + 1} {z * 7 + x + 8} {z * 7 + x + 7}");
        var name = New(string.Join(';', vertices), string.Join(';', faces));
        var (mesh, said) = Done(name, "thicken all by=0.01 rim=0.03 gradient=red");
        Assert.Contains("28 walls at the open edges, a back behind", said);
        Assert.Contains("30 mm deep", said);
        var backs = mesh.Faces.Where(f => f.Gradient == "red").ToArray();
        Assert.All(backs, f => Assert.All(f.Vertices, v => Assert.Equal(-0.01f, mesh.Vertices[v].Y, 4)));
        Assert.All(backs, f => Assert.True(Choice.Normal(mesh, f).Y < -0.99f));
        // Each place of the back is near an edge; in the middle of the sheet there is none.
        float Edge(Vector3 p) => MathF.Min(MathF.Min(MathF.Min(p.X, 0.6f - p.X), MathF.Min(-p.Z, 0.6f + p.Z)), new Vector2(MathF.Max(MathF.Abs(p.X - 0.15f) - 0.05f, 0f), MathF.Max(MathF.Abs(p.Z + 0.15f) - 0.05f, 0f)).Length());
        Assert.All(backs.SelectMany(f => f.Vertices), v => Assert.True(Edge(mesh.Vertices[v]) < 0.0301f || Edge(mesh.Vertices[v]) < 0.0501f && mesh.Vertices[v].X < 0.21f && mesh.Vertices[v].Z > -0.21f, $"{mesh.Vertices[v]}"));
        Assert.True(backs.Length < 35 && Rim.Of(mesh).Count > 0, $"{backs.Length}");
        Assert.Contains("more than 0", Edit(name, "thicken all by=-0.01 rim=0.03").Text);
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
        // One with bones moves: what is out of sight at rest may be seen in a clip, so it is closed and told.
        var file = Path.Combine(game.Root, "assets", $"{inside}.mesh");
        game.Write("assets/moved_toe.mesh", File.ReadAllText(file).Replace("palette paint\n", "palette paint\nbones {\n    bone Root { head 0 0 0; length 0.1 }\n}\n", StringComparison.Ordinal));
        Assert.Contains("nobody sees that hole at rest", Done("moved_toe", "fill z>0.01").Said);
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

    // An open box out of two halves that only lie on each other: their seam is no hole, and the answer has the step before.
    [Fact]
    public void A_seam_nobody_welded_is_not_filled()
    {
        var name = New("0 0 0; 0.1 0 0; 0.1 0 0.1; 0 0 0.1; 0 0.1 0; 0.1 0.1 0; 0.1 0.1 0.1; 0 0.1 0.1; 0 0 0; 0.1 0 0; 0.1 0 0.1; 0 0.1 0; 0.1 0.1 0.1",
            "0 1 2 3; 3 2 6 7; 0 3 7 4; 9 8 11 5; 10 9 5 12");
        var refused = Edit(name, "fill all");
        Assert.True(refused.Failed);
        Assert.Contains("are not welded", refused.Text);
        var weld = System.Text.RegularExpressions.Regex.Match(refused.Text, "`(weld points near:[^`]*)`").Groups[1].Value;
        var (mesh, _) = Done(name, weld, "fill all");
        Assert.Equal((8, 6), (mesh.Vertices.Count, mesh.FaceCount));
        Assert.Empty(Rim.Of(mesh));
    }

    [Fact]
    public void What_closes_a_hole_is_no_odd_patch()
    {
        // A box without its lid, two of its walls red and one of those the longest; and a low hill without its top.
        string Box() => New("0 0 0; 0.3 0 0; 0.3 0 0.1; 0 0 0.1; 0 0.1 0; 0.3 0.1 0; 0.3 0.1 0.1; 0 0.1 0.1",
            "0 1 2 3; 3 2 6 7 gradient=red tone=0.4; 1 0 4 5 gradient=red tone=0.6; 0 3 7 4; 2 1 5 6");
        const string Hill = "0 0 0; 0.3 0 0; 0.3 0 -0.3; 0 0 -0.3; 0.1 0.03 -0.1; 0.2 0.03 -0.1; 0.2 0.03 -0.2; 0.1 0.03 -0.2", Slopes = "0 1 5 4 tone=0.8; 1 2 6 5 tone=0.8; 2 3 7 6 tone=0.8; 3 0 4 7 tone=0.8";
        MeshFace Lid(MeshFile mesh) => mesh.Faces.Single(f => f.Vertices.Min(v => mesh.Vertices[v].Y) > 0.02f);
        var (mesh, _) = Done(Box(), "plane all by=island", "fill all");
        Assert.Equal(("red", 0.5f, ""), (Lid(mesh).Gradient, MathF.Round(Lid(mesh).CornerTone(0), 2), Lid(mesh).Plane));
        (mesh, _) = Done(New(Hill, Slopes), "plane all to=top", "fill all");
        Assert.Equal(("top", 0.8f), (Lid(mesh).Plane, MathF.Round(Lid(mesh).CornerTone(0), 2)));
        (mesh, _) = Done(New(Hill, Slopes), "plane all to=top", "fill all to=lid gradient=red tone=-0.2");
        Assert.Equal(("lid", "red", 0.6f), (Lid(mesh).Plane, Lid(mesh).Gradient, MathF.Round(Lid(mesh).CornerTone(0), 2)));
        Assert.All(mesh.Faces.Where(f => f.Plane == "top"), f => Assert.Equal(("green", 0.8f), (f.Gradient, MathF.Round(f.CornerTone(0), 2))));
        Assert.Contains("no gradient `rde`", Edit(New(Hill, Slopes), "fill all gradient=rde").Text);
    }

    // A strip folded back under itself, and a third layer that is a piece of its own.
    [Fact]
    public void What_goes_along_softly_hangs_together_with_what_is_moved()
    {
        string Layers() => New("0 0 0; 0.05 0 0; 0.1 0 0; 0.5 0 0; 0 0 -0.1; 0.05 0 -0.1; 0.1 0 -0.1; 0.5 0 -0.1; 0 -0.02 0; 0.05 -0.02 0; 0 -0.02 -0.1; 0.05 -0.02 -0.1; 0 -0.04 0; 0.05 -0.04 0; 0.05 -0.04 -0.1; 0 -0.04 -0.1",
            "0 1 5 4; 1 2 6 5; 2 3 7 6; 3 9 11 7; 9 8 10 11; 12 13 14 15 gradient=red");
        int[] Moved(MeshFile mesh) => [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].Y is var y && MathF.Abs(y) > 1e-4f && MathF.Abs(y + 0.02f) > 1e-4f && MathF.Abs(y + 0.04f) > 1e-4f)];
        var (mesh, said) = Done(Layers(), "move points y>-0.01 x<0.01 by=0,0.03,0 soft=0.08");
        Assert.Equal([0, 1, 4, 5], Moved(mesh));
        Assert.Contains("8 vertices of what does not hang together with it there stay", said);
        (mesh, _) = Done(Layers(), "move points y>-0.01 x<0.01 by=0,0.03,0 soft=0.08 in=all");
        Assert.Equal([0, 1, 4, 5, 8, 9, 10, 11, 12, 13, 14, 15], Moved(mesh));
        (mesh, _) = Done(Layers(), "move points y>-0.01 x<0.01 by=0,0.03,0 soft=0.08 in=red");
        Assert.Equal([0, 4, 12, 13, 14, 15], Moved(mesh));
        Assert.Contains("goes along with soft=", Edit(Layers(), "move points x<0.01 by=0,0.03,0 in=red").Text);
    }

    [Fact]
    public void What_has_no_twin_is_told_with_its_place()
    {
        var name = New("0.1 0 0; 0.2 0 0; 0.2 0 -0.1; 0.1 0 -0.1; -0.1 0 0; -0.2 0 0; -0.2 0 -0.1; -0.1 0 -0.1; 0.15 0 0.05", "0 1 2 3; 7 6 5 4; 0 8 1");
        var (mesh, said) = Done(name, "move points x>0 by=0,0.02,0 both=on");
        Assert.Contains("1 vertex without a twin on the other side, done on this one alone: vertices:8, near:0.15,0,0.05", said);
        // Most or all without one: refused, and nothing is done.
        var none = Edit(name, "move points z>0.01 by=0,0.02,0 both=on");
        Assert.True(none.Failed);
        Assert.Contains("`move points z>0.01 by=0,0.02,0 both=on`: 1 of 1 vertex have no twin on the other side, near:0.15,0.02,0.05", none.Text);
        Assert.Contains("nothing is done. Each side by a step of its own: `move points z>0.01 by=0,0.02,0`", none.Text);
        Assert.Equal(0.02f, mesh.Vertices[8].Y, 4);
    }

    // The numbers are those from before the first step, whatever goes or comes between.
    [Fact]
    public void Vertices_are_named_by_the_numbers_from_before_the_call()
    {
        var name = Ground();
        Done(name, "add v1 0.3,0,0 0.3,0,-0.1 v2", "add v4 v7 0,0,-0.1 0,0,0", "move vertices:0 by=0,0.01,0");
        var gone = Edit(Ground(), "delete faces:0", "add v0 v7 0,0.1,0");
        Assert.True(gone.Failed);
        Assert.Contains("a step before it took vertex 0 away", gone.Text);
        var (mesh, _) = Done(Ground(), "delete faces:0", "add v4 v7 0,0.1,0", "move vertices:5 by=0,0.5,0");
        Assert.Equal(2, mesh.FaceCount);
        Assert.Equal(-0.2f, mesh.Vertices.MaxBy(v => v.Y).X, 4);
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
        // A seam little darker than the plane it runs over is told as well, with the words that keep it.
        var seamed = New("0 0 0; 1 0 0; 1 0 -1; 0 0 -1; 1.1 0 0; 1.1 0 -1; 2.1 0 0; 2.1 0 -1", "0 1 2 3 gradient=green tone=0.6; 1 4 5 2 gradient=green tone=0.54; 4 6 7 5 gradient=green tone=0.6");
        (_, said) = Done(seamed, "colour all tone=mean");
        Assert.Contains("a seam or a mark painted on purpose? faces:1 green 0.54 -> 0.6: undo=1, then the same with except=faces:1", said);
        Assert.False(game.Call("edit", seamed, "undo=1", "picture=0").Failed);
        Done(seamed, "colour all tone=0.6");
        Assert.DoesNotContain("painted", Done(seamed, "colour all tone=mean").Said);
        Assert.True(Edit(other, "colour all tone=0.3 except=red").Failed);
    }
}
