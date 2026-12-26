//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What an edit does to two sides: both of them named, a copy of one in the other's place, a skeleton whose sides differ.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class SidesTests(TestGame game) : IClassFixture<TestGame>
{
    private Answer Edit(string name, params string[] steps) => game.Call("edit", [name, "picture=0", .. steps.Select(s => "do=" + s)]);
    private MeshFile Now(string name) => game.Studio.Model(name, game.Root).Source;
    private Box Of(string name, bool left) => Now(name).Vertices.Where(v => v.X > 0f == left).Aggregate(Box.Empty, (b, v) => b.With(v));

    private const string Arms = "bones {\n    bone Spine { head 0 0 0; length 0.5 }\n    bone LeftArm parent=Spine { head 0.2 0.5 0; length 0.3 }\n    bone RightArm parent=Spine { head -0.2 0.5 0; length 0.3 }\n}\n";
    private static readonly int[][] Six = [[0, 1, 2, 3], [5, 4, 7, 6], [1, 5, 6, 2], [4, 0, 3, 7], [3, 2, 6, 7], [4, 5, 1, 0]];

    // Two boots, 0.1 wide and deep and 0.2 high, 0.2 from the middle; the right one the left one's mirror image.
    private void Boots(string name, string bones = "", Func<bool, string>? weights = null)
    {
        var (points, faces) = (new StringBuilder(), new StringBuilder());
        foreach (var left in new[] { true, false })
        {
            foreach (var z in new[] { 0.05f, -0.05f })
                foreach (var (x, y) in new[] { (0.15f, 0f), (0.25f, 0f), (0.25f, 0.2f), (0.15f, 0.2f) })
                    points.Append(FormattableString.Invariant($"    v {(left ? x : -x)} {y} {z}{weights?.Invoke(left)}\n"));
            foreach (var f in Six) faces.Append($"    f {string.Join(' ', (left ? f : f.Reverse()).Select(v => v + (left ? 0 : 8)))} gradient=red\n");
        }
        game.Write($"assets/{name}.mesh", $"version 2\npalette paint\n{bones}vertices {{\n{points}}}\nfaces part=boot {{\n{faces}}}\n");
    }

    [Fact]
    public void Named_on_both_sides_the_other_goes_as_the_mirror_image()
    {
        Boots("boots");
        void Mirrored()
        {
            var (l, r) = (Of("boots", true), Of("boots", false));
            Assert.True(Vector3.Distance(l.Min, r.Min with { X = -r.Max.X }) < 1e-4f && Vector3.Distance(l.Max, r.Max with { X = -r.Min.X }) < 1e-4f, $"{l.Min} {l.Max}, {r.Min} {r.Max}");
        }
        var said = Edit("boots", "move part:boot by=0.05,0.01,0 both=on").Text;
        Assert.Contains("the left as told, the right as its mirror image", said);
        Assert.Equal((0.2f, 0.3f), (MathF.Round(Of("boots", true).Min.X, 4), MathF.Round(Of("boots", true).Max.X, 4)));
        Mirrored();
        // A place on the right means the right one.
        Assert.Contains("the right as told", Edit("boots", "move part:boot to=-0.4,0.1,0 both=on").Text);
        Assert.Equal(-0.4f, Of("boots", false).Middle.X, 3);
        Mirrored();
        // Each about its own middle, and turned the other way round.
        var wide = Of("boots", true);
        Edit("boots", "scale part:boot by=2,1,1 both=on");
        Assert.Equal(wide.Middle.X, Of("boots", true).Middle.X, 3);
        Mirrored();
        Edit("boots", "rotate part:boot by=0,0,10 both=on");
        Mirrored();
        Assert.True(Of("boots", true).Max.Y > wide.Max.Y + 0.01f);
        // One side with its twin, as ever.
        Assert.DoesNotContain("named on both", Edit("boots", "move x>0 by=0.05,0,0 both=on").Text);
        Mirrored();
    }

    [Fact]
    public void Bones_named_of_one_side_are_the_other_ones_there()
    {
        Boots("armed", Arms, left => " { w Spine 1 }");
        Assert.Contains("the other with the bones across", Edit("armed", "weights part:boot to=LeftArm:0.7,Spine:0.3 both=on").Text);
        var mesh = Now("armed");
        for (var v = 0; v < 16; v++) Assert.Equal(v < 8 ? "LeftArm" : "RightArm", mesh.WeightsOf(v)!.MaxBy(w => w.Weight).Bone);
        Edit("armed", "weights part:boot without=RightArm both=on");
        Assert.All(Enumerable.Range(0, 16), v => Assert.Equal("Spine", Assert.Single(Now("armed").WeightsOf(v)!).Bone));
    }

    // Two sheets on a wall, joined to its rest: the left one in quads, the right one cut otherwise and with a point more inside.
    [Fact]
    public void A_copy_takes_the_place_of_all_inside_its_outline()
    {
        var points = new List<string>();
        int At(float x, float y, float z = 0f) { points.Add(FormattableString.Invariant($"    v {x} {y} {z}\n")); return points.Count - 1; }
        var faces = new StringBuilder();
        void Face(string plane, params int[] v) => faces.Append($"    f {string.Join(' ', v)} gradient=red plane={plane}\n");
        foreach (var s in new[] { 1f, -1f })
        {
            int[] V(params int[] v) => s > 0f ? v : [.. v.Reverse()];
            var (a, b, c, d) = (At(s * 0.1f, 0f), At(s * 0.3f, 0f), At(s * 0.3f, 0.2f), At(s * 0.1f, 0.2f));
            var (o, p) = (At(s * 0.5f, 0f), At(s * 0.5f, 0.2f));
            Face("wall", V(b, o, p, c));
            var m = At(s * 0.2f, 0.1f, s > 0f ? 0.02f : 0.06f);
            if (s > 0f) foreach (var (i, j) in new[] { (a, b), (b, c), (c, d), (d, a) }) Face("sheet", V(i, j, m));
            else
            {
                var n = At(s * 0.15f, 0.1f, 0.09f);
                foreach (var (i, j) in new[] { (a, b), (b, c), (c, d) }) Face("sheet", V(i, j, m));
                Face("sheet", V(d, a, n)); Face("sheet", V(a, m, n)); Face("sheet", V(m, d, n));
            }
        }
        game.Write("assets/sheets.mesh", $"version 2\npalette paint\nvertices {{\n{string.Concat(points)}}}\nfaces part=body {{\n{faces}}}\n");
        var said = Edit("sheets", "mirror plane:sheet x>0 replace=on");
        Assert.False(said.Failed, said.Text);
        var mesh = Now("sheets");
        Assert.Contains("4 faces mirrored, 6 replaced", said.Text);
        Assert.Equal((4, 4), (mesh.Faces.Count(f => f.Plane == "sheet" && Choice.Middle(mesh, f).X > 0f), mesh.Faces.Count(f => f.Plane == "sheet" && Choice.Middle(mesh, f).X < 0f)));
        Assert.Equal(0.02f, mesh.Vertices.Where(v => v.X < 0f).Max(v => v.Z), 4);
    }

    [Fact]
    public void A_copy_is_laid_on_the_other_sides_bones_where_they_differ()
    {
        var bones = Arms.Replace("-0.2 0.5 0", "-0.2 0.48 0.01");
        Boots("mittens", bones, left => left ? " { w LeftArm 1 }" : " { w RightArm 1 }");
        Edit("mittens", "move x<0 by=0,-0.05,0", "delete x<0");
        var said = Edit("mittens", "mirror x>0").Text;
        Assert.Contains("RightArm lies 2.2 cm off: the copy is laid on them", said);
        var (l, r) = (Of("mittens", true), Of("mittens", false));
        Assert.True(Vector3.Distance(r.Middle, l.Middle with { X = -l.Middle.X } + new Vector3(0f, -0.02f, 0.01f)) < 1e-3f, $"{l.Middle} {r.Middle}");
        Edit("mittens", "delete x<0");
        Assert.DoesNotContain("laid on them", Edit("mittens", "mirror x>0 bones=off").Text);
        Assert.Equal(l.Middle.Y, Of("mittens", false).Middle.Y, 4);
        // The surface was alike on both sides: that is only told.
        Assert.Contains("the surface was alike on both sides", Edit("mittens", "mirror x>0 replace=on").Text);
        Assert.Equal(l.Middle.Y, Of("mittens", false).Middle.Y, 4);
    }

    [Fact]
    public void A_plane_taken_from_another_mesh_leaves_its_faces_elsewhere_and_plus_means_or()
    {
        // Three squares in a row; in the other mesh the first alone, brighter.
        static string Squares(string planes, string tones, int count)
        {
            var (points, faces) = (new StringBuilder(), new StringBuilder());
            for (var i = 0; i < count; i++)
            {
                foreach (var (x, y) in new[] { (0f, 0f), (0.1f, 0f), (0.1f, 0.1f), (0f, 0.1f) }) points.Append(FormattableString.Invariant($"    v {x + i * 0.3f} {y + i * i * 0.05f} 0 {{ w {(i == 1 ? "LeftArm" : "Spine")} 1 }}\n"));
                faces.Append($"    f {i * 4} {i * 4 + 1} {i * 4 + 2} {i * 4 + 3} gradient=red tone={tones.Split(' ')[i]} plane={planes.Split(' ')[i]}\n");
            }
            return $"version 2\npalette paint\n{Arms}vertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n";
        }
        game.Write("assets/shoe.mesh", Squares("sole", "0.8", 1));
        game.Write("assets/walker.mesh", Squares("heel lace sole", "0.3 0.4 0.5", 3));
        var said = Edit("walker", "plane faces:0 like=shoe");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("sole has faces elsewhere here, which keep their colour", said.Text);
        Assert.Equal([("sole", 0.8f), ("lace", 0.4f), ("sole", 0.5f)], Now("walker").Faces.Select(f => (f.Plane, MathF.Round(f.CornerTone(0), 2))));
        // As the nearest of either plane.
        said = Edit("walker", "weights faces:0 like=plane:lace+faces:2 limb=off");
        Assert.True(said.Failed);
        said = Edit("walker", "plane faces:0 to=toe", "weights faces:0 like=plane:lace+plane:sole limb=off");
        Assert.False(said.Failed, said.Text);
        Assert.Equal("LeftArm", Now("walker").WeightsOf(0)![0].Bone);
    }
}
