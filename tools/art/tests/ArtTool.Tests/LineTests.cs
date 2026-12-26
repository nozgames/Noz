//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What goes by a line drawn in a view, planes taken from another mesh, several meshes in one call, and what is
//  held shown as its draft has it.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class LineTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string New(string text, string name = "lined")
    {
        name = $"{name}_{_next++}";
        game.Write($"assets/{name}.mesh", text);
        return name;
    }

    private Answer Edit(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);
    private MeshFile Now(string mesh) => game.Studio.Model(mesh, game.Root).Source;
    private MeshFile Done(string mesh, params string[] steps)
    {
        var answer = Edit(mesh, steps);
        Assert.False(answer.Failed, answer.Text);
        return Now(mesh);
    }

    private static float Area(MeshFile mesh) => mesh.Faces.Sum(f => Choice.Area(mesh, f).Length() / 2f);

    // A sheet of so many squares of 0.1 in x and y, looking to the front, bulging forward in its middle.
    private static string Sheet(int wide, int high, float bulge = 0f, string more = "")
    {
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        for (var y = 0; y <= high; y++)
            for (var x = 0; x <= wide; x++)
                text.Append(FormattableString.Invariant($"    v {x * 0.1f:0.0000} {y * 0.1f:0.0000} {bulge * MathF.Sin(MathF.PI * x / wide):0.0000}\n"));
        text.Append("}\nfaces part=body {\n");
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
                text.Append($"    f {y * (wide + 1) + x} {y * (wide + 1) + x + 1} {(y + 1) * (wide + 1) + x + 1} {(y + 1) * (wide + 1) + x} gradient=green{more}\n");
        return text.Append("}\n").ToString();
    }

    [Fact]
    public void A_cut_goes_along_a_drawn_line_with_its_bend_inside_a_face()
    {
        var name = New(Sheet(4, 4, 0.05f));
        // In at the left, a bend in the middle of a face, out at the top.
        var line = "0,0.13,0:0.23,0.16,0:0.27,0.4,0";
        var mesh = Done(name, $"cut all line={line} view=front");
        Assert.Equal(0.4f * 0.4f, mesh.Faces.Sum(f => MathF.Abs(Choice.Area(mesh, f).Z) / 2f), 4);
        Assert.Single(Rim.Of(mesh));
        Assert.Contains(mesh.Vertices, v => Vector2.Distance(new(v.X, v.Y), new(0.23f, 0.16f)) < 0.0002f && v.Z > 0.03f);
        // Every face lies on one side of it: what the line parts can be named, and its border is that line.
        var drawn = Drawn.Parse("", line, "front");
        foreach (var face in mesh.Faces)
        {
            var side = drawn.Left(Choice.Middle(mesh, face));
            Assert.All(face.Vertices, v => Assert.True(drawn.Left(Vector3.Lerp(mesh.Vertices[v], Choice.Middle(mesh, face), 0.02f)) == side));
        }
        var left = new Choice(mesh, $"side:{line}@front");
        // What a step says of it, and the words for the other side.
        var answer_ = game.Call("edit", New(Sheet(4, 4)), "picture=0", "do=colour side:0,0.2,0:0.4,0.2,0@front tone=0.9");
        Assert.Contains("`side:` is what lies above the line, seen from front; the other side: side:0.4,0.2,0:0,0.2,0@front", answer_.Text);
        Assert.Contains("is what lies below the line", Drawn.SideOf("side:0.4,0.2,0:0,0.2,0@front"));
        // From behind the same line goes the other way.
        Assert.Contains("is what lies below the line", Drawn.SideOf("side:0,0.2,0:0.4,0.2,0@back"));
        Assert.Contains("is what lies left of the line", Drawn.SideOf("side:0,0,0:0,1,0@front"));
        Assert.Contains(Enumerable.Range(0, mesh.FaceCount), f => left.Faces[f] && Choice.Middle(mesh, mesh.Faces.ElementAt(f)).Y > 0.35f);
        Assert.DoesNotContain(Enumerable.Range(0, mesh.FaceCount), f => left.Faces[f] && Choice.Middle(mesh, mesh.Faces.ElementAt(f)).Y < 0.1f);
    }

    // A line that passes corners by a few millimetres goes through them, on a mesh as large as a body; what is left so short is told.
    [Fact]
    public void A_cut_leaves_no_slivers()
    {
        const string line = "cut all line=0,0.103,0:2,0.163,0 view=front";
        float Shortest(MeshFile mesh) => Choice.Edges([.. mesh.Faces]).Keys.Min(e => Vector3.Distance(mesh.Vertices[e.Item1], mesh.Vertices[e.Item2]));
        var name = New(Sheet(20, 20));
        Assert.DoesNotContain("shorter than", Edit(name, line).Text);
        Assert.True(Shortest(Now(name)) > 0.004f);
        name = New(Sheet(20, 20));
        var told = Edit(name, line + " snap=0.001").Text;
        Assert.True(told.Contains("edge shorter than 5 mm is new, about 0,0.1,0", StringComparison.Ordinal), told);
        // Across a row it is exact, unless it is told.
        name = New(Sheet(20, 20));
        Assert.Contains("21 edges shorter than 5 mm are new", Edit(name, "cut all across=y at=0.103").Text);
        Assert.Contains("no face of these crosses", Edit(New(Sheet(20, 20)), "cut all across=y at=0.103 snap=0.004").Text);
    }

    [Fact]
    public void A_line_round_a_place_cuts_it_out()
    {
        var round = "0.12,0.12,0:0.28,0.12,0:0.28,0.28,0:0.12,0.28,0";
        Assert.Contains("8 faces on both sides", Edit(New(Sheet(4, 4)), $"cut all line={round}:0.12,0.12,0").Text);
        var mesh = Done(New(Sheet(4, 4)), $"cut all line={round}:0.12,0.12,0", $"plane inside:{round}@front to=patch tone=0.9");
        Assert.Equal(0.16f * 0.16f, mesh.Faces.Where(f => f.Plane == "patch").Sum(f => Choice.Area(mesh, f).Length() / 2f), 4);
        Assert.Equal(0.16f, Area(mesh), 4);
        Assert.Single(Rim.Of(mesh));
        // Turned away, or ending inside a face, it says so.
        Assert.Contains("turned away from that view", Edit(New(Sheet(2, 2)), "cut all line=0,0.05,0:0.2,0.05,0 view=back").Text);
        Assert.Contains("an end of it lies inside a face", Edit(New(Sheet(3, 1)), "cut all line=0,0.05,0:0.25,0.05,0").Text);
    }

    [Fact]
    public void A_cut_on_one_side_is_made_on_the_other_too()
    {
        var mesh = Done(New(TestGame.Box()), "cut all across=x at=0", "cut facing:front x>0 line=0,0.5,0.5:0.5,1,0.5 both=on");
        var at = mesh.Vertices.Select(v => (MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3))).ToHashSet();
        Assert.All(new[] { (0f, 0.5f, 0.5f), (0.5f, 1f, 0.5f), (-0.5f, 1f, 0.5f) }, p => Assert.Contains(p, at));
        Assert.Empty(Rim.Of(mesh));
        Assert.Equal(10f, Area(mesh), 3);
    }

    [Fact]
    public void A_border_is_laid_straight_and_stays_on_the_surface()
    {
        // A tower on the border can't be pressed flat: refused, the faces would lie on their backs.
        var name = New(Sheet(6, 6, 0.06f));
        var answer = Edit(name, "plane y<0.3 to=low", "plane x>0.2 x<0.4 to=low", "straight plane:low corners=0,0.3,0:0.6,0.3,0");
        Assert.True(answer.Failed);
        Assert.Contains("faces over", answer.Text);
        name = New(Sheet(6, 6, 0.06f));
        var before = Done(name, "move points y>0.29 y<0.31 x>0.09 x<0.11 by=0,0.03,0", "move points y>0.29 y<0.31 x>0.29 x<0.31 by=0,-0.025,0", "plane y<0.3 to=low tone=0.3");
        answer = Edit(name, "straight plane:low corners=0,0.3,0:0.6,0.3,0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("moved by 30 mm at most", answer.Text);
        var after = Now(name);
        var border = after.Faces.Where(f => f.Plane == "low").SelectMany(f => f.Vertices).Intersect(after.Faces.Where(f => f.Plane != "low").SelectMany(f => f.Vertices)).ToArray();
        Assert.Equal(7, border.Length);
        Assert.All(border, v => Assert.Equal(0.3f, after.Vertices[v].Y, 3));
        Assert.All(border, v => Assert.True(Choice.Nearest(before, [.. before.Faces], after.Vertices[v]).Distance < 0.0003f));
    }

    // A row and a column of a grid by their two ends, by number or by a place on each.
    [Theory]
    [InlineData("row:12..17", "12 13 14 15 16 17")]
    [InlineData("row:17..14", "14 15 16 17")]
    [InlineData("row:2..32", "2 8 14 20 26 32")]
    [InlineData("row:0.25,0.05,0:0.25,0.35,0", "2 8 14 20")]
    [InlineData("row:12..14+row:30..31", "12 13 14 30 31")]
    [InlineData("row:12..17 not:faces:13", "12 14 15 16 17")]
    [InlineData("row:7..7", "7")]
    [InlineData("row:14", "12 13 14 15 16 17")]
    [InlineData("column:14", "2 8 14 20 26 32")]
    [InlineData("column:0.25,0.05,0", "2 8 14 20 26 32")]
    [InlineData("row:14 x<0.35", "12 13 14")]
    public void A_row_of_faces_is_named_by_its_ends(string words, string faces)
    {
        var mesh = Done(New(Sheet(6, 6, 0.05f)), $"plane {words} to=strip");
        Assert.Equal(faces, string.Join(' ', mesh.Faces.Select((f, i) => (f.Plane, i)).Where(f => f.Plane == "strip").Select(f => f.i)));
    }

    [Fact]
    public void A_row_that_is_none_says_where_it_ends_and_round_a_limb_it_goes_the_shorter_way()
    {
        var name = New(Sheet(6, 6));
        var said = Edit(name, "plane row:12..20 to=strip").Text;
        Assert.Contains("face 20 is in no row of quads with face 12", said);
        Assert.Contains("17, an open edge", said);
        Assert.Contains("the last face is 35", Edit(name, "plane row:12..99 to=strip").Text);
        Assert.Contains("from one face to another", Edit(name, "plane row:twelve to=strip").Text);
        // After a cut from the outer piece on, the numbers being those from before it.
        Assert.Equal(7, Done(New(Sheet(6, 6)), "cut all across=x at=0.05", "plane row:12..17 to=strip").Faces.Count(f => f.Plane == "strip"));
        // A face of three corners ends it.
        Done(name, "delete faces:14", "add 0.2,0.2,0 0.3,0.2,0 0.3,0.3,0", "add 0.2,0.2,0 0.3,0.3,0 0.2,0.3,0");
        Assert.Contains("which has 3 corners", Edit(name, "plane row:0.05,0.25,0:0.55,0.25,0 to=strip").Text);
        // Through one face: to its plane's border, or past it, and the answer says which way that is.
        name = New(Sheet(6, 6));
        said = Edit(name, "plane x<0.3 to=low", "plane row:0.05,0.25,0 to=strip").Text;
        Assert.Contains("goes round the upright: 3 faces, to 14, where low ends at what is in no plane and to 12, an open edge", said);
        Assert.Contains("6 faces, to", Edit(name, "plane row:12:past to=strip2").Text);
        Assert.Contains("a strip goes over quads", Edit(New(Sheet(2, 2)), "delete faces:0", "add 0,0,0 0.1,0,0 0.1,0.1,0", "plane row:0.07,0.03,0 to=strip").Text);
        // Nine quads round: from 0 to 7 over 8.
        var mesh = Done(New(Lump(Matrix4x4.Identity, false)), "plane row:0..7 to=strip");
        Assert.Equal([0, 7, 8], mesh.Faces.Select((f, i) => (f.Plane, i)).Where(f => f.Plane == "strip").Select(f => f.i));
    }

    // A drawn V: a corner so near the line that it is taken for on it goes there too, along its edge; on a border it stays.
    [Fact]
    public void A_drawn_line_does_not_waver_from_corner_to_corner()
    {
        const string Line = "0.05,0.497,0:0.5,0.103,0:0.95,0.497,0";
        var name = New(Sheet(10, 6, 0.06f));
        var said = Edit(name, $"cut all line={Line} snap=0.012");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("close to it moved onto it", said.Text);
        var mesh = Now(name);
        var drawn = Drawn.Parse("", Line, "front");
        var on = Border(mesh, f => drawn.Left(Choice.Middle(mesh, f)));
        Assert.True(on.Length > 8, $"{on.Length}");
        Assert.All(on.Where(v => mesh.Vertices[v].Y < 0.49f), v => Assert.InRange(MathF.Abs(MathF.Abs(mesh.Vertices[v].X - 0.5f) * (0.394f / 0.45f) + 0.103f - mesh.Vertices[v].Y), 0f, 0.0003f));
        // The same where that corner is on a border of planes.
        name = New(Sheet(10, 6, 0.06f));
        Edit(name, "plane y<0.2 to=low", $"cut all line=0,0.203,0:1,0.203,0 snap=0.012");
        Assert.All(Border(Now(name), f => f.Plane == "low"), v => Assert.Equal(0.2f, Now(name).Vertices[v].Y, 4));
    }

    // It runs over corners all the way: they go onto it, and nothing is cut.
    [Fact]
    public void A_line_along_edges_takes_them_onto_it()
    {
        var name = New(Sheet(6, 6));
        var answer = Edit(name, "cut all line=-0.1,0.304,0:0.7,0.304,0 snap=0.01");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("6 edges lay along it already", answer.Text);
        var mesh = Now(name);
        Assert.Equal((49, 36), (mesh.Vertices.Count, mesh.FaceCount));
        Assert.All(Enumerable.Range(22, 5), v => Assert.Equal(0.304f, mesh.Vertices[v].Y, 4));
    }

    private static int[] Border(MeshFile mesh, Func<MeshFace, bool> one) => [.. mesh.Faces.Where(one).SelectMany(f => f.Vertices).Intersect(mesh.Faces.Where(f => !one(f)).SelectMany(f => f.Vertices))];

    // Between two planes and no other: the faces' own outline goes elsewhere, and a third plane's border lies near.
    [Fact]
    public void One_border_between_two_planes_is_laid_straight_and_no_other()
    {
        var name = New(Sheet(6, 6, 0.06f));
        string[] planes = ["plane y<0.3 to=vest", "plane y>0.3 x<0.4 to=coat", "plane y>0.3 x>0.4 to=arm", "move points y>0.29 y<0.31 x>0.09 x<0.11 by=0,0.03,0", "move points y>0.29 y<0.31 x>0.49 x<0.51 by=0,0.03,0"];
        var before = Done(name, planes);
        var answer = Edit(name, "straight border=vest/coat corners=0,0.3,0:0.4,0.3,0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("1 point of the border on straight lines, moved by 30 mm", answer.Text);
        var mesh = Now(name);
        Assert.All(Enumerable.Range(0, 49), v => Assert.Equal(v == 22 ? 0.3f : before.Vertices[v].Y, mesh.Vertices[v].Y, 3));
        Assert.Contains("meet at no edge", Edit(name, "plane y>0.5 to=top", "straight border=vest/top corners=0,0.3,0:0.4,0.3,0").Text);
        Assert.Contains("no plane `hat`", Edit(name, "straight border=vest/hat corners=0,0.3,0:0.4,0.3,0").Text);
        Assert.Contains("moves= is one of the two", Edit(name, "straight border=vest/coat corners=0,0.3,0:0.4,0.3,0 moves=arm").Text);
    }

    // Places written as for a line of `cut`, at no depth in particular: the border's points are the nearest as seen, not those
    // of a slope that comes nearer to that depth.
    [Fact]
    public void The_corners_of_a_border_are_found_as_seen_when_their_depth_is_not_its_own()
    {
        var name = New(Sheet(6, 6));
        Done(name, "plane y<0.3 to=vest", "plane y>0.3 to=coat", "move points y>0.29 y<0.31 x>0.29 x<0.31 by=0,0.03,0", "rotate all by=0,50,0 about=0,0,0");
        var before = Now(name).Vertices[24];
        var answer = Edit(name, "straight border=vest/coat corners=0,0.3,0:0.2571,0.3,0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal((0.33f, 0.3f), (MathF.Round(before.Y, 3), MathF.Round(Now(name).Vertices[24].Y, 3)));
        Assert.DoesNotContain("stays where it is", answer.Text);
    }

    // Two planes with points of their own at one place: both go, or the one asked for alone. And a border at the side is laid from there.
    [Theory]
    [InlineData("", 2)]
    [InlineData(" moves=coat", 1)]
    public void A_border_of_two_pieces_moves_on_both_or_on_the_one_asked_for(string moves, int moved)
    {
        // A sheet in x = 0.1 that looks to the left: y up, z back; the lower and the upper row have points of their own between them.
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        foreach (var y in new[] { 0f, 0.1f, 0.1f, 0.2f })
            for (var z = 0; z < 3; z++) text.Append(FormattableString.Invariant($"    v 0.1 {(y == 0.1f && z == 1 ? 0.12f : y):0.00} {-0.1f * z:0.0}\n"));
        text.Append("}\nfaces part=body {\n");
        foreach (var (row, plane) in new[] { (0, "vest"), (6, "coat") })
            for (var z = 0; z < 2; z++) text.Append($"    f {row + z} {row + z + 1} {row + z + 4} {row + z + 3} gradient=green plane={plane}\n");
        var name = New(text.Append("}\n").ToString());
        var answer = Edit(name, "straight border=vest/coat corners=0.1,0.1,0:0.1,0.1,-0.2" + moves);
        Assert.False(answer.Failed, answer.Text);
        var mesh = Now(name);
        Assert.Equal(moved, new[] { 4, 7 }.Count(v => MathF.Abs(mesh.Vertices[v].Y - 0.1f) < 1e-4f));
        Assert.Equal(0.1f, mesh.Vertices[7].Y, 4);
        Assert.DoesNotContain("shares points", answer.Text);
    }

    // An uneven, closed little thing, turned and moved as a whole, its faces in another order.
    private static string Lump(Matrix4x4 at, bool planes, int from = 0)
    {
        const int Around = 9, High = 7;
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        for (var y = 0; y <= High; y++)
            for (var i = 0; i < Around; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / Around);
                var wide = 0.03f + 0.012f * MathF.Sin(y * 1.7f + i * i * 0.9f) + 0.01f * MathF.Sin(i * 2.3f);
                var p = Vector3.Transform(new Vector3(sin * wide, y * 0.02f + 0.004f * MathF.Sin(i * 3.1f + y), cos * wide), at);
                text.Append(FormattableString.Invariant($"    v {p.X:0.0000} {p.Y:0.0000} {p.Z:0.0000}\n"));
            }
        text.Append("}\nfaces part=body {\n");
        for (var n = 0; n < Around * High; n++)
        {
            var f = (n + from) % (Around * High);
            var (y, i) = (f / Around, f % Around);
            text.Append($"    f {y * Around + i} {y * Around + (i + 1) % Around} {(y + 1) * Around + (i + 1) % Around} {(y + 1) * Around + i} gradient={(planes ? $"red tone=0.{2 + i / 3 * 2} plane=side_{i / 3}" : "green tone=0.5")}\n");
        }
        return text.Append("}\n").ToString();
    }

    [Fact]
    public void Planes_come_from_another_mesh_that_has_the_same_faces_elsewhere()
    {
        var with = New(Lump(Matrix4x4.Identity, true), "with");
        var turned = Matrix4x4.CreateFromYawPitchRoll(0.7f, 0.4f, -1.1f) * Matrix4x4.CreateTranslation(0.3f, 0.8f, -0.1f);
        var to = New(Lump(turned, false, from: 17), "to");
        var answer = Edit(to, $"plane all like={with}");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("3 planes of", answer.Text);
        Assert.DoesNotContain("without their like", answer.Text);
        var faces = Now(to).Faces.ToArray();
        for (var n = 0; n < faces.Length; n++) Assert.Equal(($"side_{(n + 17) % 63 % 9 / 3}", "green"), (faces[n].Plane, faces[n].Gradient));
        Assert.Equal(0.2f, faces.First(f => f.Plane == "side_0").CornerTone(0), 3);

        // Without names its planes are what lies between its sharp lines.
        var lines = string.Concat(Enumerable.Range(0, 3).SelectMany(i => Enumerable.Range(0, 7).Select(y => $"    sharp {y * 9 + i * 3} {(y + 1) * 9 + i * 3}\n")));
        var lined = New(Lump(Matrix4x4.Identity, true).Replace(" plane=side_0", "").Replace(" plane=side_1", "").Replace(" plane=side_2", "").Replace("palette paint\n", "palette paint\nsmooth_angle 180\n") + "edges {\n" + lines + "}\n", "lines");
        answer = Edit(New(Lump(turned, false, from: 17), "to"), $"plane all like={lined}");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("3 planes of", answer.Text);
        Assert.Contains("between its sharp lines", answer.Text);

        // What is not there is said, by number; and what is wholly unlike is refused.
        var other = New(Lump(turned, false, from: 17), "to");
        answer = Edit(other, "move points faces:0 by=0,0.03,0", $"plane all like={with}");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("without their like there: faces:", answer.Text);
        Assert.Contains("has no planes", Edit(to, $"plane all like={New(Lump(turned, false), "bare")}").Text);
        Assert.Contains("none of these faces has its like", Edit(New(Sheet(3, 3)), $"plane all like={with}").Text);
    }

    [Fact]
    public void Every_patch_is_listed_when_all_are_wished()
    {
        var text = new StringBuilder(Sheet(10, 6));
        var name = New(string.Join('\n', Sheet(10, 6).Split('\n').Select((l, i) => l.StartsWith("    f ") ? $"{l} tone=0.{i % 7 + 1}" : l)));
        Assert.Contains("smaller (all=true)", Planes.Describe(Now(name)));
        var all = Planes.Describe(Now(name), all: true);
        Assert.DoesNotContain("smaller", all);
        Assert.Equal(60, all.Split("patch:").Length - 1);
    }

    [Fact]
    public void Several_meshes_are_changed_by_one_call_or_none()
    {
        foreach (var n in new[] { "one", "two", "red" }) game.Write($"assets/herd_{n}.mesh", TestGame.Box(front: n == "red" ? "red" : "green"));
        float Low(string n) => Now("herd_" + n).Vertices.Min(v => v.Y);
        var answer = Edit("herd_*", "move all by=0,1,0");
        Assert.False(answer.Failed, answer.Text);
        Assert.All(new[] { "one", "two", "red" }, n => { Assert.Contains($"herd_{n}:", answer.Text); Assert.Equal(1f, Low(n)); });
        // One of them has no red face: none is changed, and undo takes no good call of any.
        answer = Edit("herd_red,herd_one", "move gradient:red by=0,1,0");
        Assert.True(answer.Failed);
        Assert.StartsWith("herd_one", answer.Text);
        Assert.Contains("None of the meshes is changed", answer.Text);
        Assert.Equal(1f, Now("herd_red").Vertices.Where(v => v.Z > 0f).Min(v => v.Y));
        Assert.Contains("nothing taken back: the last call was refused", game.Call("edit", "herd_*", "undo=1", "picture=0").Text);
        Assert.Equal((1f, 1f), (Low("one"), Low("two")));
        Assert.Contains("1 call taken back", game.Call("edit", "herd_*", "undo=1", "picture=0").Text);
        Assert.Equal((0f, 0f), (Low("one"), Low("two")));
        Assert.Contains("no mesh is called", Edit("flock_*", "flip all").Text);
    }

    [Fact]
    public void What_is_held_is_shown_as_its_draft_has_it()
    {
        game.Write("assets/hat.mesh", TestGame.Box());
        game.Write("assets/wearer.mesh", "version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 1 }\n}\nprops {\n    prop hat \"hat.mesh\" bone=root\n}\n");
        Assert.Equal(6, game.Studio.Model("wearer", game.Root).Whole.Mesh.FaceCount);
        Done("hat", "delete facing:up");
        Assert.Equal(5, game.Studio.Model("wearer", game.Root).Whole.Mesh.FaceCount);
        Assert.Equal(6, game.Studio.Model("wearer@file", game.Root).Whole.Mesh.FaceCount);
        game.Call("edit", "hat", "undo=all", "picture=0");
        Assert.Equal(6, game.Studio.Model("wearer", game.Root).Whole.Mesh.FaceCount);
    }
}
