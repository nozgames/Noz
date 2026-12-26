//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What makers wished of `edit`: a step that does what can be done and names the rest, corners laid on a surface, an outline, rows
//  between rows, a file of steps from the beginning.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class WishTests(TestGame game) : IClassFixture<TestGame>
{
    private Answer Edit(string name, params string[] steps) => game.Call("edit", [name, "picture=0", .. steps.Select(s => "do=" + s)]);
    private MeshFile Now(string name) => game.Studio.Model(name, game.Root).Source;

    // A tube of `sides` round y, a row at each height, so wide.
    private void Tube(string name, (float Y, float Wide)[] rows, int sides = 8, string more = "", Func<float, string>? weights = null, string bones = "")
    {
        var (points, faces) = (new StringBuilder(), new StringBuilder());
        foreach (var (y, wide) in rows)
            for (var k = 0; k < sides; k++)
                points.Append(FormattableString.Invariant($"    v {MathF.Sin((k + 0.5f) * MathF.Tau / sides) * wide:0.#####} {y:0.####} {MathF.Cos((k + 0.5f) * MathF.Tau / sides) * wide:0.#####}{weights?.Invoke(y)}\n"));
        for (var r = 0; r + 1 < rows.Length; r++)
            for (var k = 0; k < sides; k++)
                faces.Append($"    f {r * sides + k} {r * sides + (k + 1) % sides} {(r + 1) * sides + (k + 1) % sides} {(r + 1) * sides + k} gradient=red plane=side_{k / 4}\n");
        game.Write($"assets/{name}.mesh", $"version 2\npalette paint\n{bones}vertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n{more}");
    }

    private const string Arms = "bones {\n    bone Spine { head 0 0 0; length 0.5 }\n    bone LeftArm parent=Spine { head 0.2 0.5 0; length 0.3 }\n    bone RightArm parent=Spine { head -0.2 0.5 0; length 0.3 }\n}\n";

    [Fact]
    public void Weights_are_mirrored_where_there_is_a_twin()
    {
        // The last point of the right half has none on the left.
        game.Write("assets/oneoff.mesh", $"version 2\npalette paint\n{Arms}vertices {{\n    v 0.1 0 0 {{ w LeftArm 1 }}\n    v 0.3 0 0 {{ w LeftArm 1 }}\n    v 0.3 0.2 0 {{ w LeftArm 1 }}\n    v -0.1 0 0 {{ w Spine 1 }}\n    v -0.3 0.2 0 {{ w Spine 1 }}\n    v -0.3 0 0 {{ w Spine 1 }}\n    v -0.4 0.1 0 {{ w Spine 1 }}\n}}\n"
            + "faces part=body {\n    f 0 1 2 gradient=red\n    f 3 4 5 gradient=red\n    f 5 4 6 gradient=red\n}\n");
        var said = Edit("oneoff", "weights x<0 mirror=on").Text;
        Assert.Contains("1 without a twin there stays as it is: vertices:6", said);
        Assert.Equal(["RightArm", "RightArm", "RightArm", "Spine"], new[] { 3, 4, 5, 6 }.Select(v => Assert.Single(Now("oneoff").WeightsOf(v)!).Bone));
    }

    [Fact]
    public void A_weld_is_done_on_both_sides()
    {
        string Half(float s) => FormattableString.Invariant($"    v {s * 0.1f} 0 0\n    v {s * 0.2f} 0 0\n    v {s * 0.2f} 0.1 0\n    v {s * 0.2f} 0 0\n    v {s * 0.3f} 0 0\n    v {s * 0.2f} 0.1 0\n");
        game.Write("assets/seams.mesh", $"version 2\npalette paint\nvertices {{\n{Half(1f)}{Half(-1f)}}}\nfaces part=body {{\n    f 0 1 2 gradient=red\n    f 3 4 5 gradient=red\n    f 6 8 7 gradient=red\n    f 9 11 10 gradient=red\n}}\n");
        Assert.Contains("4 vertices welded", Edit("seams", "weld x>0 both=on").Text);
        Assert.Equal(8, Now("seams").Vertices.Count);
    }

    [Fact]
    public void A_bone_is_taken_off_on_both_sides()
    {
        game.Write("assets/pair.mesh", $"version 2\npalette paint\n{Arms}vertices {{\n    v 0.1 0 0 {{ w LeftArm 0.5; w Spine 0.5 }}\n    v 0.3 0 0 {{ w LeftArm 0.5; w Spine 0.5 }}\n    v 0.3 0.2 0 {{ w LeftArm 0.5; w Spine 0.5 }}\n    v -0.1 0 0 {{ w RightArm 0.5; w Spine 0.5 }}\n    v -0.3 0.2 0 {{ w RightArm 0.5; w Spine 0.5 }}\n    v -0.3 0 0 {{ w RightArm 0.5; w Spine 0.5 }}\n}}\n"
            + "faces part=body {\n    f 0 1 2 gradient=red\n    f 3 4 5 gradient=red\n}\n");
        var said = Edit("pair", "weights x>0 without=LeftArm both=on");
        Assert.False(said.Failed, said.Text);
        Assert.All(Enumerable.Range(0, 6), v => Assert.Equal("Spine", Assert.Single(Now("pair").WeightsOf(v)!).Bone));
    }

    [Fact]
    public void Weights_of_another_leave_out_a_bone_nothing_here_hung_on()
    {
        const string Bones = "bones {\n    bone Low { head 0 0 0; length 0.5 }\n    bone High parent=Low { head 0 0.5 0; length 0.5 }\n    bone Coat parent=High { head 0 1 0; length 0.2 }\n}\n";
        (float, float)[] rows = [.. Enumerable.Range(0, 21).Select(i => (i * 0.05f, 0.1f))];
        Tube("coated", rows, weights: y => y < 0.5f ? " { w Low 1 }" : y > 0.98f ? " { w Coat 1 }" : " { w High 1 }", bones: Bones);
        Tube("plain", rows, weights: y => y < 0.3f ? " { w Low 1 }" : " { w High 1 }", bones: Bones);
        var said = Edit("plain", "weights all from=coated");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("nothing given to Coat, on which nothing here hung", said.Text);
        var mesh = Now("plain");
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count), v => Assert.DoesNotContain(mesh.WeightsOf(v)!, w => w.Bone == "Coat"));
        Assert.Contains(mesh.WeightsOf(8 * 8)!, w => w.Bone == "Low" && w.Weight > 0.9f);
        // One that hangs there already is given its share as ever.
        Tube("worn", rows, weights: y => y < 0.3f ? " { w Low 1 }" : y > 0.98f ? " { w Coat 0.1; w High 0.9 }" : " { w High 1 }", bones: Bones);
        Assert.DoesNotContain("nothing given", Edit("worn", "weights all from=coated").Text);
        Assert.Contains(Now("worn").WeightsOf(20 * 8)!, w => w.Bone == "Coat" && w.Weight > 0.4f);
    }

    [Fact]
    public void All_wrong_words_are_said_at_once()
    {
        game.Write("assets/words.mesh", TestGame.Box());
        var said = Edit("words", "colour all tone=0.3", "sharp all near=3", "wled all", "quads all bnd=20 falt=1").Text;
        Assert.Contains("step 2: `sharp all near=3`: sharp has no `near`", said);
        Assert.Contains("step 3: no step `wled`", said);
        Assert.Contains("quads has no `bnd`, `falt`", said);
        Assert.Contains("None of the steps is done", said);
    }

    [Fact]
    public void A_corner_takes_the_depth_of_the_surface_under_it()
    {
        // A sheet that leans back: z = y / 2. And one behind it, that no corner may fall to.
        game.Write("assets/lean.mesh", "version 2\npalette paint\nvertices {\n    v -1 0 0\n    v 1 0 0\n    v 1 1 0.5\n    v -1 1 0.5\n    v -1 0 -1\n    v 1 0 -1\n    v 1 1 -1\n    v -1 1 -1\n}\nfaces part=body {\n    f 0 1 2 3 gradient=red\n    f 4 5 6 7 gradient=red\n}\n");
        Assert.False(Edit("lean", "corners new both=on on=surface lift=0.01 brow_in=0.1,0.8 brow_out=0.4,0.8 brow_low=0.3,0.6 chin=0,0.2,0.4", "planes both=on brow=brow_in,brow_out,brow_low:green/0.5 lip=chin,brow_low.L,brow_low.R:green/0.4").Failed);
        var mesh = Now("lean");
        Vector3 At(string name) => mesh.Vertices[MeshCorners.Find(mesh, name)];
        Assert.Equal(0.41f, At("brow_in").Z, 3);
        Assert.Equal(0.31f, At("brow_low.R").Z, 3);
        Assert.Equal(0.4f, At("chin").Z, 3);
        // Moved, it lies on the sheet again and not on its own plane.
        Edit("lean", "corners both=on on=surface lift=0.01 brow_low=0.3,0.7");
        mesh = Now("lean");
        Assert.Equal(0.36f, At("brow_low").Z, 3);
        Assert.Contains("no surface is there", Edit("lean", "corners new on=surface far=3,0.5").Text);
        Assert.Contains("lift= goes with on=surface", Edit("lean", "corners new lift=0.1 a=0,0,0").Text);
    }

    [Fact]
    public void Planes_come_beside_what_a_plane_has()
    {
        game.Write("assets/neck.mesh", TestGame.Box());
        Edit("neck", "corners new a=2,0,0 b=3,0,0 c=3,1,0 d=2,1,0", "planes neck=a,b,c:red/0.3");
        var before = Now("neck").FaceCount;
        Assert.False(Edit("neck", "planes add=on neck=a,c,d").Failed);
        var its = Now("neck").Faces.Where(f => f.Plane == "neck").ToArray();
        Assert.Equal((before + 1, 2), (Now("neck").FaceCount, its.Length));
        Assert.All(its, f => Assert.Equal(("red", 0.3f), (f.Gradient, MathF.Round(f.Tone, 2))));
        Assert.Contains("is there in red/0.3", Edit("neck", "planes add=on neck=a,c,d:green/0.5").Text);
    }

    [Fact]
    public void A_file_of_steps_is_tried_from_the_beginning()
    {
        game.Write("assets/steps.mesh", TestGame.Box());
        Edit("steps", "move all by=1,0,0");
        game.Call("save", "steps");
        Edit("steps", "move all by=1,0,0");
        var said = game.Call("edit", "steps", "picture=0", "from=start", "do=move all by=0,3,0").Text;
        Assert.Contains("begun again from what it was", said);
        var box = Now("steps").Vertices.Aggregate(Box.Empty, (b, v) => b.With(v));
        Assert.True(Vector3.Distance(new Vector3(0f, 3f, 0f), box.Middle with { Y = box.Min.Y }) < 1e-4f, $"{box.Min} {box.Max}");
        // One call back is where it was.
        game.Call("edit", "steps", "picture=0", "undo=1");
        Assert.Equal(2f, Now("steps").Vertices.Aggregate(Box.Empty, (b, v) => b.With(v)).Middle.X, 3);
        // Somebody else's file is another beginning.
        game.Call("edit", "steps", "picture=0", "undo=all");
        game.Write("assets/steps.mesh", TestGame.Box());
        Edit("steps", "move all by=0,0,5");
        game.Call("edit", "steps", "picture=0", "from=start", "do=move all by=0,3,0");
        Assert.Equal(0f, Now("steps").Vertices.Aggregate(Box.Empty, (b, v) => b.With(v)).Middle.Z, 3);
    }

    [Fact]
    public void An_empty_mesh_has_the_middle_of_the_one_it_is_made_from()
    {
        var text = new StringBuilder("version 2\npalette paint\nvertices {\n");
        for (var y = 0; y < 5; y++) foreach (var x in new[] { -0.1966f, 0.0034f, 0.2034f }) text.Append(FormattableString.Invariant($"    v {x} {y * 0.1f} 0\n"));
        text.Append("}\nfaces part=face {\n");
        for (var y = 0; y < 4; y++) for (var x = 0; x < 2; x++) text.Append($"    f {y * 3 + x} {y * 3 + x + 1} {y * 3 + x + 4} {y * 3 + x + 3} gradient=red\n");
        game.Write("assets/calm.mesh", text.Append("}\n").ToString());
        Assert.Contains("empty", game.Call("new", "glad", "from=calm", "without=all", "picture=0").Text);
        Assert.False(Edit("glad", "corners new both=on top=0,1,0 eye=0.1,0.9,0 low=0,0.8,0", "planes both=on brow=top,eye,low:red/0.5").Failed);
        var mesh = Now("glad");
        Assert.Equal(0.0034f, mesh.Vertices[MeshCorners.Find(mesh, "top")].X, 4);
        Assert.Equal(-0.0932f, mesh.Vertices[MeshCorners.Find(mesh, "eye.R")].X, 4);
    }

    [Fact]
    public void A_trunk_is_brought_onto_an_outline()
    {
        Tube("trunk", [.. Enumerable.Range(0, 11).Select(i => (i * 0.1f, 0.2f))]);
        var before = Now("trunk").Vertices.ToArray();
        var wide = before.Max(v => v.X);
        Assert.False(Edit("trunk", "profile all x=0.2:0.2,0.5:0.1,0.8:0.25").Failed);
        var now = Now("trunk").Vertices;
        float Wide(float y) => now.Where(v => MathF.Abs(v.Y - y) < 1e-3f).Max(v => v.X);
        Assert.Equal([0.2f, 0.1f, 0.25f], new[] { 0.2f, 0.5f, 0.8f }.Select(y => MathF.Round(Wide(y), 3)));
        // On its way in one curve, the depth as it was, both sides alike, and beyond it what was there.
        Assert.True(Wide(0.2f) > Wide(0.3f) && Wide(0.3f) > Wide(0.4f) && Wide(0.6f) < Wide(0.7f));
        Assert.All(Enumerable.Range(0, now.Count), v => Assert.Equal(before[v].Z, now[v].Z, 4));
        Assert.Equal(-now.Min(v => v.X), now.Max(v => v.X), 3);
        Assert.Equal(wide, Wide(0f), 3);
        Assert.Contains("height:half width", Edit("trunk", "profile all x=0.2,0.5").Text);
    }

    // The names end in one face more: its two upper corners are as wide as the row is there, not as they two are.
    [Fact]
    public void A_ragged_end_of_an_outline_is_as_wide_as_what_is_beside_it()
    {
        Tube("ragged", [.. Enumerable.Range(0, 51).Select(i => (i * 0.02f, 0.2f))], sides: 16);
        var before = Now("ragged").Vertices.ToArray();
        var said = Edit("ragged", "profile faces:0-319,320 x=0.05:0.24,0.6:0.24");
        Assert.False(said.Failed, said.Text);
        var now = Now("ragged").Vertices;
        var wide = before.Max(v => v.X);
        Assert.All(new[] { 21 * 16, 21 * 16 + 1 }, v => Assert.Equal(before[v].X * 0.24f / wide, now[v].X, 3));
    }

    // A sheet of two squares, 1 m wide, thickened; its form played again with a corner elsewhere.
    [Fact]
    public void A_form_played_again_takes_the_place_of_its_thickness_too()
    {
        game.Write("assets/slab.mesh", TestGame.Box());
        string[] form = ["corners new a=2,0,0 b=3,0,0 c=3,1,0 d=2,1,0 e=4,0,0 f=4,1,0", "planes part=cape near=a,b,c,d:red/0.3 far=b,e,f,c:red/0.4", "thicken part:cape by=0.01 gradient=green"];
        Edit("slab", form);
        Assert.Equal(6 + 2 + 2 + 6, Now("slab").FaceCount);
        form[0] = "corners a=2,0,0 b=3,0,0 c=3,1,0 d=2,1,0 e=4.5,0,0 f=4.5,1,0";
        var said = Edit("slab", form);
        Assert.False(said.Failed, said.Text);
        Assert.Contains("and of the 8 faces of their thickness", said.Text);
        Assert.Equal(16, Now("slab").FaceCount);
        Assert.Equal(4.5f, Now("slab").Vertices.Max(v => v.X), 3);
        // Walls and back by name: planes with sharp borders, and replaced by the same step.
        form[2] = "thicken part:cape plane:near,far by=0.01 wall=rim back=lining gradient=green";
        Edit("slab", form);
        for (var again = 0; again < 2; again++)
        {
            var mesh = Now("slab");
            Assert.Equal((16, 6, 2), (mesh.FaceCount, mesh.Faces.Count(f => f.Plane == "rim"), mesh.Faces.Count(f => f.Plane == "lining")));
            Assert.All(mesh.Faces.Where(f => f.Plane == "lining"), f => Assert.Equal("green", f.Gradient));
            said = Edit("slab", form);
            Assert.False(said.Failed, said.Text);
            Assert.Contains("in the place of 8 faces of before", said.Text);
        }
        // A thin body beside it is none of its thickness.
        Assert.Equal(6, Now("slab").Faces.Count(f => f.Vertices.All(v => Now("slab").Vertices[v].X < 1f)));
    }

    // A thigh of one bone under a cloth of another: turned, its front comes through; what does is laid back as that frame has it.
    [Fact]
    public void What_comes_through_in_a_clip_is_laid_behind()
    {
        const string Bones = "bones {\n    bone Hips { head 0 0 0; length 1 }\n    bone Leg parent=Hips { head 0 1 0; length 1 }\n}\nclips {\n    clip kick \"kick.anim\"\n}\n";
        game.Write("assets/kick.anim", "version 1\nanim fps=30 end=10\nbone Leg {\n    r 0 0 0 0; r 10 2 0 0\n}\n");
        var (points, faces) = (new StringBuilder(), new StringBuilder());
        // The leg's front at z=0, 1.1 to 2 m high, the cloth 1 cm before it and wider.
        foreach (var (bone, z, wide) in new[] { ("Leg", 0f, 0.1f), ("Hips", 0.01f, 0.2f) })
            for (var y = 0; y <= 9; y++) foreach (var x in new[] { -wide, wide }) points.Append(FormattableString.Invariant($"    v {x} {1.1f + y * 0.1f} {z} {{ w {bone} 1 }}\n"));
        for (var its = 0; its < 2; its++) for (var y = 0; y < 9; y++) { var v = its * 20 + y * 2; faces.Append($"    f {v} {v + 1} {v + 3} {v + 2} gradient=red plane={(its == 0 ? "thigh" : "cloth")}\n"); }
        game.Write("assets/kicker.mesh", $"version 2\npalette paint\n{Bones}vertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n");
        var before = Now("kicker").Vertices.ToArray();
        float[] Ahead()
        {
            var its = game.Studio.Model("kicker", game.Root).Pose("kick", 10f)[0].Vertices;
            return [.. its.Where(v => MathF.Abs(MathF.Abs(v.Position.X) - 0.1f) < 1e-3f).Select(v => v.Position.Z)];
        }
        Assert.True(Ahead().Max() > 0.02f, $"{Ahead().Max()}");
        var said = Edit("kicker", "tuck plane:thigh behind plane:cloth clip=kick:10 by=0.002");
        Assert.False(said.Failed, said.Text);
        Assert.True(Ahead().Max() < 0.0085f, $"{Ahead().Max()}");
        var now = Now("kicker").Vertices;
        Assert.Equal(before[0], now[0]);                                    // what does not come through stays
        Assert.True(now[18].Z < before[18].Z - 0.01f);
        Assert.Contains("comes through there", Edit("kicker", "tuck plane:thigh behind plane:cloth clip=kick:10 by=0.002").Text);
        Assert.Contains("is a clip and its frame", Edit("kicker", "tuck plane:thigh behind plane:cloth clip=kick").Text);
    }

    [Fact]
    public void Weights_go_on_beside_what_is_named_less_and_less()
    {
        Tube("leg", [.. Enumerable.Range(0, 11).Select(i => (i * 0.05f, 0.1f))], weights: _ => " { w Spine 1 }", bones: Arms);
        var said = Edit("leg", "weights points y<0.01 to=LeftArm fade=0.2");
        Assert.False(said.Failed, said.Text);
        var mesh = Now("leg");
        float[] arm = [.. Enumerable.Range(0, 11).Select(r => mesh.WeightsOf(r * 8)!.Where(w => w.Bone == "LeftArm").Sum(w => w.Weight))];
        Assert.Equal(1f, arm[0], 3);
        Assert.Equal(0.5f, arm[2], 2);
        Assert.True(arm[1] > arm[2] && arm[2] > arm[3] && arm[3] > 0f && arm[4] == 0f, string.Join(' ', arm));
        Assert.Contains("fade= in metres goes with", Edit("leg", "weights all smooth=2 fade=0.1").Text);
    }

    [Fact]
    public void A_line_goes_by_vertices_too()
    {
        // A row of three squares over three; the middle row's upper edge hangs in its midst.
        var (points, faces) = (new StringBuilder(), new StringBuilder());
        for (var y = 0; y < 3; y++) for (var x = 0; x < 4; x++) points.Append(FormattableString.Invariant($"    v {x * 0.1f} {y * 0.1f - (y == 1 && x is 1 or 2 && y == 1 ? 0.02f : 0f)} 0\n"));
        for (var y = 0; y < 2; y++) for (var x = 0; x < 3; x++) faces.Append($"    f {y * 4 + x} {y * 4 + x + 1} {y * 4 + x + 5} {y * 4 + x + 4} gradient=red plane={(y == 0 ? "low" : "high")}\n");
        game.Write("assets/hung.mesh", $"version 2\npalette paint\nvertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n");
        var said = Edit("hung", "straight border=low/high corners=v4:v7");
        Assert.False(said.Failed, said.Text);
        Assert.All(new[] { 4, 5, 6, 7 }, v => Assert.Equal(0.1f, Now("hung").Vertices[v].Y, 4));
        Assert.Contains("`v99` is no vertex", Edit("hung", "straight border=low/high corners=v4:v99").Text);
    }

    [Fact]
    public void Rows_come_between_rows_on_a_curve()
    {
        // A barrel of three rows, its middle one with a weight of its own, a lid on top.
        const string Bones = "bones {\n    bone Low { head 0 0 0; length 0.5 }\n    bone High parent=Low { head 0 0.5 0; length 0.5 }\n}\n";
        Tube("barrel", [(0f, 0.1f), (0.5f, 0.2f), (1f, 0.1f)], weights: y => y < 0.4f ? " { w Low 1 }" : y > 0.6f ? " { w High 1 }" : " { w Low 0.5; w High 0.5 }", bones: Bones, more: "faces part=lid {\n    f 16 17 18 19 20 21 22 23 gradient=green\n}\nedges {\n    sharp 3 11\n    sharp 11 19\n}\n");
        var said = Edit("barrel", "rows part:body by=2 round=on");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("16 quads made 32, 2 rows out of each", said.Text);
        var mesh = Now("barrel");
        Assert.Equal((40, 33), (mesh.Vertices.Count, mesh.FaceCount));
        var ring = Enumerable.Range(0, 40).Where(v => MathF.Abs(mesh.Vertices[v].Y - 0.25f) < 0.05f).ToArray();
        Assert.Equal(8, ring.Length);
        // Farther out than half way between the two, and between their weights.
        Assert.All(ring, v => Assert.InRange(new Vector2(mesh.Vertices[v].X, mesh.Vertices[v].Z).Length(), 0.155f, 0.2f));
        Assert.All(ring, v => Assert.Equal(0.75f, mesh.WeightsOf(v)!.First(w => w.Bone == "Low").Weight, 2));
        Assert.Equal(4, mesh.SharpEdges.Count);
        Assert.Equal(Rim.Of(mesh).Count, 1);
        // Straight between them without the word.
        game.Call("edit", "barrel", "picture=0", "undo=1");
        Edit("barrel", "rows part:body by=2");
        mesh = Now("barrel");
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count).Where(v => MathF.Abs(mesh.Vertices[v].Y - 0.25f) < 1e-3f), v => Assert.Equal(0.15f, new Vector2(mesh.Vertices[v].X, mesh.Vertices[v].Z).Length(), 3));
    }

    [Fact]
    public void Rows_of_a_part_of_a_tube_lie_as_those_of_the_whole()
    {
        // Two of its eight sides, over three rows: more of them along it than round it, and the tube goes round all the same.
        Tube("strip", [(0f, 0.1f), (0.2f, 0.1f), (0.4f, 0.1f), (0.6f, 0.1f)]);
        var said = Edit("strip", "rows faces:0-1,8-9,16-17 by=2");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("6 quads made 12, 2 rows out of each", said.Text);
        Assert.Equal([0.1f, 0.3f, 0.5f], Now("strip").Vertices.Skip(32).Select(v => MathF.Round(v.Y, 3)).Distinct().Order());
    }

    private static float On(MeshFile mesh, int v, string bone) => mesh.WeightsOf(v)!.Where(w => w.Bone == bone).Sum(w => w.Weight);

    [Fact]
    public void So_much_of_a_bone_is_taken_off_as_share_says()
    {
        Tube("some", [(0f, 0.1f), (0.1f, 0.1f)], weights: _ => " { w LeftArm 0.5; w Spine 0.5 }", bones: Arms);
        Assert.Contains("30 % of their share taken off LeftArm", Edit("some", "weights all without=LeftArm share=0.3").Text);
        Assert.All(Enumerable.Range(0, 16), v => Assert.Equal(0.35f, On(Now("some"), v, "LeftArm"), 2));
    }

    [Fact]
    public void A_share_rises_evenly_between_two_places()
    {
        // Cloth and its lining, weighted otherwise: alike afterwards. The last row hangs on that bone alone, and has nothing to go back to but its parent.
        Tube("skirt", [.. Enumerable.Range(0, 6).Select(i => (i * 0.1f, 0.2f)), .. Enumerable.Range(0, 6).Select(i => (i * 0.1f, 0.19f))],
            weights: y => y is > 0.15f and < 0.35f ? " { w LeftArm 0.8; w Spine 0.2 }" : y > 0.45f ? " { w LeftArm 1 }" : " { w Spine 1 }", bones: Arms);
        var said = Edit("skirt", "weights all to=LeftArm between=0,0.5,0:0,0,0");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("rising evenly: 0, 0.2, 0.4, 0.6, 0.8, 1", said.Text);
        var mesh = Now("skirt");
        for (var v = 0; v < mesh.Vertices.Count; v++)
        {
            Assert.Equal(1f - mesh.Vertices[v].Y * 2f, On(mesh, v, "LeftArm"), 2);
            Assert.Equal(mesh.Vertices[v].Y * 2f, On(mesh, v, "Spine"), 2);
        }
        Assert.Contains("between= goes with to=", Edit("skirt", "weights all smooth=2 between=0,0,0:0,1,0").Text);
        Assert.Contains("two places", Edit("skirt", "weights all to=LeftArm between=0,0,0").Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_feet_are_tucked(bool one)
    {
        // Two ankles, open above, each in a boot of its own a little wider; one: a sheet from the one to the other makes them one piece.
        var (points, faces, n) = (new StringBuilder(), new StringBuilder(), 0);
        void Ring(float x, float wide, float low, float high, string ink)
        {
            foreach (var y in new[] { low, high })
                for (var k = 0; k < 8; k++) points.Append(FormattableString.Invariant($"    v {x + MathF.Sin(k * MathF.Tau / 8) * wide:0.#####} {y} {MathF.Cos(k * MathF.Tau / 8) * wide:0.#####}\n"));
            for (var k = 0; k < 8; k++) faces.Append($"    f {n + k} {n + (k + 1) % 8} {n + 8 + (k + 1) % 8} {n + 8 + k} gradient={ink}\n");
            n += 16;
        }
        foreach (var x in new[] { 0.2f, -0.2f }) Ring(x, 0.1f, 0.1f, 0.4f, "red");
        foreach (var x in new[] { 0.2f, -0.2f }) Ring(x, 0.095f, 0f, 0.15f, "green");
        if (one) faces.Append("    f 14 26 10 gradient=red\n");
        game.Write("assets/feet.mesh", $"version 2\npalette paint\nvertices {{\n{points}}}\nfaces part=body {{\n{faces}}}\n");
        var said = Edit("feet", "tuck red behind green by=0.002");
        Assert.False(said.Failed, said.Text);
        var mesh = Now("feet");
        foreach (var (first, x) in new[] { (0, 0.2f), (16, -0.2f) })
            Assert.All(Enumerable.Range(first, 8), v => Assert.InRange(new Vector2(mesh.Vertices[v].X - x, mesh.Vertices[v].Z).Length(), 0.08f, 0.0945f));
        Assert.Contains("2 open edges", said.Text);
    }

    [Fact]
    public void Who_colours_all_of_a_plane_by_a_few_faces_is_told()
    {
        Tube("inks", [(0f, 0.1f), (0.1f, 0.1f)]);
        Assert.Contains("! `plane faces:0 to=side_1 gradient=green`: a plane is one colour, so the 4 faces side_1 had before changed theirs too: faces:4-7", Edit("inks", "plane faces:0 to=side_1 gradient=green").Text);
        Assert.DoesNotContain("one colour, so", Edit("inks", "plane faces:1 to=side_9 gradient=green", "plane faces:2 to=side_1").Text);
    }

    [Fact]
    public void Nothing_loose_stops_no_other_step()
    {
        game.Write("assets/tidy.mesh", TestGame.Box());
        var said = Edit("tidy", "delete loose", "colour all tone=0.3");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("NOTHING TO DO for `delete loose`", said.Text);
        Assert.All(Now("tidy").Faces, f => Assert.Equal(0.3f, f.Tone, 2));
    }

    [Fact]
    public void Where_no_face_lies_is_nothing_to_do_and_what_names_nothing_is_wrong()
    {
        game.Write("assets/bare.mesh", TestGame.Box());
        var said = Edit("bare", "plane x>9 to=far", "colour last tone=0.9", "move points y>9 by=0,1,0", "colour all tone=0.3");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("NOTHING TO DO for `plane x>9 to=far`: no face fits", said.Text);
        Assert.Contains("NOTHING TO DO for `colour last tone=0.9`", said.Text);
        Assert.Contains("NOTHING TO DO for `move points y>9 by=0,1,0`", said.Text);
        Assert.All(Now("bare").Faces, f => Assert.Equal(0.3f, f.Tone, 2));
        Assert.True(Edit("bare", "plane x>9 to=far").Failed);
        Assert.True(Edit("bare", "plane sleeve to=far", "colour all tone=0.4").Failed);
        Assert.True(Edit("bare", "plane faces:999 to=far", "colour all tone=0.4").Failed);
        Assert.False(Edit("bare", "colour not:x>9 tone=0.6").Failed);             // all but none
        Assert.All(Now("bare").Faces, f => Assert.Equal(0.6f, f.Tone, 2));
    }

    [Fact]
    public void What_lies_on_the_middle_hangs_on_both_sides()
    {
        game.Write("assets/flap.mesh", $"version 2\npalette paint\n{Arms}vertices {{\n    v 0 0 0 {{ w Spine 1 }}\n    v 0.3 0 0 {{ w Spine 1 }}\n    v 0 0.2 0 {{ w Spine 1 }}\n    v -0.3 0 0 {{ w Spine 1 }}\n}}\nfaces part=body {{\n    f 0 1 2 gradient=red\n    f 0 2 3 gradient=red\n}}\n");
        Assert.False(Edit("flap", "weights all to=LeftArm between=0,0.2,0:0,0,0 both=on").Failed);
        var mesh = Now("flap");
        Assert.Equal((0.5f, 0.5f), (On(mesh, 0, "LeftArm"), On(mesh, 0, "RightArm")));
        Assert.Equal((1f, 1f), (On(mesh, 1, "LeftArm"), On(mesh, 3, "RightArm")));
        Assert.Equal(1f, On(mesh, 2, "Spine"));
    }

    [Theory]
    [InlineData(1, "wall=side top=top", 3)]             // a ring that cancels out
    [InlineData(1, "", 0)]                              // one with what it stands on and what it bears
    [InlineData(0, "wall=side top=top", 0)]             // not lit by islands at all
    public void Walls_that_cancel_out_are_parted(int lit, string named, int parted)
    {
        var name = $"peg{lit}{named.Length}";
        game.Write($"assets/{name}.mesh", $"version 2\npalette paint\nsmooth_angle 180\nisland_normals {lit}\nvertices {{\n    v 0 0 0\n    v 0 0 0.1\n    v 0.1 0 0\n}}\nfaces part=body {{\n    f 0 1 2 gradient=red\n}}\n");
        var said = Edit(name, $"extrude all by=0.05 {named}".TrimEnd());
        Assert.False(said.Failed, said.Text);
        var mesh = Now(name);
        Assert.Equal(4, mesh.FaceCount);
        Assert.Equal(parted, mesh.SharpEdges.Count(e => MathF.Abs(mesh.Vertices[e.A].Y - mesh.Vertices[e.B].Y) > 0.01f));
        Assert.Equal(parted > 0, said.Text.Contains("3 edges between the walls made sharp", StringComparison.Ordinal));
        if (parted == 0) return;
        var leaks = new Leaks(mesh);
        Assert.Equal(4, leaks.Count);
        Assert.Equal(mesh.Faces.ToList().FindIndex(f => f.Plane == "top"), int.Parse(System.Text.RegularExpressions.Regex.Match(said.Text, @"last is faces:(\d+)\n").Groups[1].Value));
    }

    [Fact]
    public void Of_the_middle_the_bones_of_both_sides_are_taken_off()
    {
        game.Write("assets/navel.mesh", $"version 2\npalette paint\n{Arms}vertices {{\n    v 0 0 0 {{ w LeftArm 0.4; w RightArm 0.4; w Spine 0.2 }}\n    v 0.3 0 0 {{ w LeftArm 0.5; w Spine 0.5 }}\n    v 0 0.2 0 {{ w Spine 1 }}\n    v -0.3 0 0 {{ w RightArm 0.5; w Spine 0.5 }}\n}}\nfaces part=body {{\n    f 0 1 2 gradient=red\n    f 0 2 3 gradient=red\n}}\n");
        Assert.False(Edit("navel", "weights all without=LeftArm both=on").Failed);
        Assert.All(Enumerable.Range(0, 4), v => Assert.Equal(1f, On(Now("navel"), v, "Spine"), 3));
    }
}
