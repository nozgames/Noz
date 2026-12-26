//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `take <faces> from=<mesh>`: a part of another body on this one's bones, with all it has there, and what is open after it.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class TakeTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    // Two legs, square, open above: the shin green, the shoe below the ankle red and larger, its rim the shin's too.
    // turn: the foot's bone about y, and the shoe with it.
    private string Legs(float ankle, float apart, float wide, string shoe = "red", float tone = 0.5f, float turn = 0f, string foot = "Foot", float length = 0.2f)
    {
        var (points, shins, shoes) = (new StringBuilder(), new StringBuilder(), new StringBuilder());
        string Bone(string side, float x) => FormattableString.Invariant($"    bone {side}Leg parent=Hips {{ head {x} {ankle + 0.4f} 0; rot 180 0 0; length 0.4 }}\n    bone {side}{foot} parent={side}Leg {{ head {x} {ankle} 0; rot 180 {turn} 0; length {length} }}\n");
        var n = 0;
        foreach (var (side, x) in new[] { ("Left", apart), ("Right", -apart) })
        {
            foreach (var (y, w, own) in new[] { (ankle + 0.4f, wide, 0f), (ankle, wide, 0.5f), (ankle - 0.1f, wide * 1.5f, 1f) })
                for (var k = 0; k < 4; k++)
                {
                    var at = Vector3.Transform(new Vector3(k is 1 or 2 ? w : -w, 0f, (k < 2 ? w : -w) + (own == 1f ? 0.05f : 0f)), Quaternion.CreateFromAxisAngle(Vector3.UnitY, side == "Left" ? turn * MathF.PI / 180f : -turn * MathF.PI / 180f));
                    points.Append(FormattableString.Invariant($"    v {x + at.X:0.####} {y:0.####} {at.Z:0.####} {{ {(own < 1f ? $"w {side}Leg {1f - own}" : "")}{(own == 0.5f ? "; " : "")}{(own > 0f ? $"w {side}{foot} {own}" : "")} }}\n"));
                }
            for (var k = 0; k < 4; k++)
            {
                var next = (k + 1) % 4;
                shins.Append($"    f {n + 4 + k} {n + 4 + next} {n + next} {n + k} gradient=green plane=shin\n");
                shoes.Append(FormattableString.Invariant($"    f {n + 8 + k} {n + 8 + next} {n + 4 + next} {n + 4 + k} gradient={shoe} tone={tone} plane=upper\n"));
            }
            shoes.Append($"    f {n + 11} {n + 10} {n + 9} {n + 8} gradient={shoe} plane=sole\n");
            n += 12;
        }
        var name = $"legs_{_next++}";
        game.Write($"assets/{name}.mesh", "version 2\npalette paint\nisland_normals 1\nbones {\n    bone Hips { head 0 1 0; length 0.2 }\n" + Bone("Left", apart) + Bone("Right", -apart)
            + $"}}\nvertices {{\n{points}}}\nfaces part=body {{\n{shins}}}\nfaces part=shoes {{\n{shoes}}}\nedges {{\n{string.Concat(new[] { 8, 20 }.SelectMany(s => Enumerable.Range(0, 4).Select(k => $"    sharp {s + k} {s + (k + 1) % 4}\n")))}}}\n");
        return name;
    }

    private Answer Edit(string name, params string[] steps) => game.Call("edit", [name, "picture=0", .. steps.Select(s => "do=" + s)]);
    private MeshFile Now(string name) => game.Studio.Model(name, game.Root).Source;
    private static Box Box(MeshFile mesh, IEnumerable<int> vertices) => vertices.Aggregate(NoZ.Art.Box.Empty, (box, v) => box.With(mesh.Vertices[v]));
    private static int[] Of(MeshFile mesh, string part, float side) => [.. mesh.Groups.Where(g => g.Part == part).SelectMany(g => g.Faces).SelectMany(f => f.Vertices).Distinct().Where(v => mesh.Vertices[v].X * side > 0f)];

    [Fact]
    public void A_shoe_stands_on_the_same_bones_with_all_it_has()
    {
        var (theirs, ours) = (Legs(0.1f, 0.1f, 0.05f, "red", 0.3f), Legs(0.2f, 0.16f, 0.04f, "green", 0.7f));
        var before = Now(theirs);
        var answer = Edit(ours, $"take part:shoes x>0 from={theirs} over=part:shoes+x>0 both=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("10 faces of", answer.Text);
        Assert.Contains("in the stead of 10", answer.Text);
        var mesh = Now(ours);
        Assert.Equal(18, mesh.FaceCount);
        foreach (var side in new[] { 1f, -1f })
        {
            // Its form as it was there, by as much moved as the ankle stands elsewhere.
            var (was, now) = (Box(before, Of(before, "shoes", side)), Box(mesh, Of(mesh, "shoes", side)));
            Assert.True(Vector3.Distance(was.Size, now.Size) < 1e-3f);
            Assert.True(Vector3.Distance(now.Middle - was.Middle, new Vector3(0.06f * side, 0.1f, 0f)) < 1e-3f);
            Assert.All(Of(mesh, "shoes", side), v => Assert.All(mesh.WeightsOf(v)!, w => Assert.StartsWith(side > 0f ? "Left" : "Right", w.Bone)));
        }
        var shoe = mesh.Groups.Where(g => g.Part == "shoes").SelectMany(g => g.Faces).ToArray();
        Assert.All(shoe, f => Assert.Equal("red", f.Gradient));
        Assert.Equal(8, shoe.Count(f => f.Plane == "upper" && MathF.Abs(f.Tone - 0.3f) < 1e-3f));
        Assert.Equal(8, mesh.SharpEdges.Count(e => shoe.Any(f => f.Vertices.Contains(e.A) && f.Vertices.Contains(e.B))));
        // Open on both sides now, and the step it names closes both.
        Assert.Contains("open now: on it 4 corners", answer.Text);
        var step = System.Text.RegularExpressions.Regex.Match(answer.Text, "closed by `([^`]+)`").Groups[1].Value;
        Assert.Contains("both=on", step);
        var closed = Edit(ours, step);
        Assert.False(closed.Failed, closed.Text);
        Assert.True(Rim.Of(Now(ours)).Count(r => r.Closed) == 2, answer.Text + closed.Text);
    }

    [Fact]
    public void It_is_turned_with_its_joint_and_as_large_as_told()
    {
        var (theirs, ours, longer) = (Legs(0.1f, 0.1f, 0.05f), Legs(0.1f, 0.1f, 0.05f, turn: 90f), Legs(0.1f, 0.1f, 0.05f, length: 0.3f));
        // Alone without over=: the old one stays, nothing else changes.
        var answer = Edit(longer, $"take plane:sole x>0 from={theirs} scale=fit");
        Assert.False(answer.Failed, answer.Text);
        var mesh = Now(longer);
        Assert.Equal(19, mesh.FaceCount);
        var (was, now) = (Box(Now(theirs), [8, 9, 10, 11]), Box(mesh, [.. mesh.Faces.Last().Vertices]));
        Assert.Equal(was.Size.X * 1.5f, now.Size.X, 3);
        Assert.Contains("over=<faces> takes the old one away", answer.Text);

        Assert.Contains("LeftFoot is 1.5 times as long", Edit(longer, "undo=1", $"take plane:sole x>0 from={theirs}").Text + Edit(longer, $"take plane:sole x>0 from={theirs}").Text);
        answer = Edit(ours, $"take plane:sole x>0 from={theirs}");
        Assert.Contains("turned with its bones, LeftFoot 90 degrees", answer.Text);
        mesh = Now(ours);
        var there = Box(mesh, mesh.Faces.Last().Vertices);
        // Its toe looked along z: about its ankle by a quarter that is along x.
        Assert.Equal(0.05f, MathF.Abs(there.Middle.X - 0.1f), 3);
        Assert.Equal(0f, there.Middle.Z, 3);
    }

    [Fact]
    public void On_shorter_bones_it_keeps_its_form()
    {
        // A sole over two joints, on a foot half as long: whole on its first joint, or with each on its own.
        string Sole(string name, float size, bool sole)
        {
            string At(float z) => FormattableString.Invariant($"{z * size:0.####}");
            game.Write($"assets/{name}.mesh", $"version 2\npalette paint\nbones {{\n    bone Foot {{ head 0 {At(0.1f)} 0; rot 90 0 0; length {At(0.2f)} }}\n    bone Toe parent=Foot {{ head 0 {At(0.1f)} {At(0.2f)}; rot 90 0 0; length {At(0.1f)} }}\n}}\nvertices {{\n"
                + string.Concat(new[] { (0f, "Foot"), (0.18f, "Foot"), (0.22f, "Toe"), (0.3f, "Toe") }.Select(r => $"    v {At(-0.05f)} 0 {At(r.Item1)} {{ w {r.Item2} 1 }}\n    v {At(0.05f)} 0 {At(r.Item1)} {{ w {r.Item2} 1 }}\n"))
                + $"}}\nfaces part={(sole ? "sole" : "other")} {{\n    f 0 1 3 2 gradient=red\n    f 2 3 5 4 gradient=red\n    f 4 5 7 6 gradient=red\n}}\n");
            return name;
        }
        var (theirs, ours) = (Sole("sole_there", 1f, true), Sole("sole_here", 0.5f, false));
        float[] Rows() => [.. Now(ours).Groups.Where(g => g.Part == "sole").SelectMany(g => g.Faces).SelectMany(f => f.Vertices).Distinct().Select(v => MathF.Round(Now(ours).Vertices[v].Z, 3)).Distinct().Order()];
        Assert.Contains("Foot, Toe are 0.5 times as long", Edit(ours, $"take all from={theirs}").Text);
        Assert.Equal([0f, 0.18f, 0.22f, 0.3f], Rows());
        Assert.Contains("5 cm lower than anything here did", game.Call("edit", ours, "picture=0", "undo=1", $"do=take all from={theirs}").Text);
        game.Call("edit", ours, "picture=0", "undo=1");
        Assert.False(Edit(ours, $"take all from={theirs} scale=fit").Failed);
        Assert.Equal([0f, 0.09f, 0.11f, 0.15f], Rows());
    }

    [Fact]
    public void Its_border_has_no_teeth()
    {
        // A tube of triangles standing on their heads and feet by turns, whose lower half hangs on another bone: by the
        // bone every other triangle of the row between would come along, on one corner.
        string Tube(string name)
        {
            var (points, faces) = (new StringBuilder(), new StringBuilder());
            for (var row = 0; row < 4; row++)
                for (var k = 0; k < 12; k++)
                    points.Append(FormattableString.Invariant($"    v {MathF.Cos((k + row * 0.5f) * MathF.PI / 6f) * 0.1f:0.####} {0.3f - row * 0.1f:0.####} {MathF.Sin((k + row * 0.5f) * MathF.PI / 6f) * 0.1f:0.####} {{ w {(row < 2 ? "Leg" : "Foot")} 1 }}\n"));
            for (var row = 0; row < 3; row++)
                for (var k = 0; k < 12; k++)
                {
                    int a = row * 12 + k, b = row * 12 + (k + 1) % 12, c = a + 12, d = b + 12;
                    faces.Append($"    f {a} {b} {c} gradient=red plane=sock\n    f {b} {d} {c} gradient=red plane=sock\n");
                }
            game.Write($"assets/{name}.mesh", $"version 2\npalette paint\nbones {{\n    bone Leg {{ head 0 0.3 0; rot 180 0 0; length 0.15 }}\n    bone Foot parent=Leg {{ head 0 0.15 0; rot 180 0 0; length 0.15 }}\n}}\nvertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n");
            return name;
        }
        var (theirs, ours) = (Tube("tube_there"), Tube("tube_here"));
        var answer = Edit(ours, $"take bone:Foot from={theirs} over=bone:Foot");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("24 faces that stood out of it like teeth", answer.Text);
        // The ends of the tube, and one border of twelve on each side of the cut: no triangle by itself.
        var rims = Rim.Of(Now(ours)).ToArray();
        Assert.Equal(4, rims.Length);
        Assert.All(rims, r => Assert.Equal(12, r.Vertices.Distinct().Count()));
        // The end that was open there already isn't told as something to close.
        Assert.Contains("on it 12 corners", answer.Text);
        Assert.DoesNotContain("on it 12 corners at near:0,0,0", answer.Text);
    }

    [Fact]
    public void What_cannot_come_is_said()
    {
        var (theirs, ours) = (Legs(0.1f, 0.1f, 0.05f, "red", 0.3f, foot: "Hoof"), Legs(0.1f, 0.1f, 0.05f));
        var answer = Edit(ours, $"take part:shoes from={theirs}");
        Assert.True(answer.Failed);
        Assert.Contains("no bone LeftHoof, RightHoof here", answer.Text);
        Assert.Equal(18, Now(ours).FaceCount);

        // A plane's name that is here in another tone, and one that isn't.
        theirs = Legs(0.1f, 0.1f, 0.05f, "red", 0.3f);
        answer = Edit(ours, $"take part:shoes x>0 from={theirs} over=part:shoes+x>0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("upper is upper_2 here", answer.Text);
        Assert.DoesNotContain("sole is", answer.Text);

        // A colour of another palette.
        game.Write("assets/dye.palette", "version 2\nsize 1024\ngradient_size 256 8\nfilter linear\n\ngradient 0 plum\n  stop 0 #400040\n  stop 1 #ff20ff\n\ngradient 1 green\n  stop 0 #004000\n  stop 1 #20ff20\n");
        theirs = Legs(0.1f, 0.1f, 0.05f, "plum");
        game.Write($"assets/{theirs}.mesh", File.ReadAllText(Path.Combine(game.Root, "assets", theirs + ".mesh")).Replace("palette paint", "palette dye"));
        answer = Edit(ours, $"take part:shoes from={theirs}");
        Assert.True(answer.Failed);
        Assert.Contains("palette paint has no gradient plum", answer.Text);
        answer = Edit(ours, $"take part:shoes from={theirs} gradient=red");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("plum is red", answer.Text);
        Assert.DoesNotContain(Now(ours).Faces, f => f.Gradient == "plum");
        // Colours this palette has go into the one that is named all the same.
        theirs = Legs(0.1f, 0.1f, 0.05f, "red");
        ours = Legs(0.1f, 0.1f, 0.05f);
        answer = Edit(ours, $"take part:shoes from={theirs} over=part:shoes gradient=green");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("all of it in green, each face as light as it was", answer.Text);
        Assert.DoesNotContain(Now(ours).Faces, f => f.Gradient == "red");
    }
}
