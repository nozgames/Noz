//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  edit, save, import: each step does what it says, a call that fails changes nothing, and saving
//  keeps what somebody else wrote.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class EditTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    // A box of its own for each test, edited by these steps.
    private string New(string? text = null)
    {
        var name = $"edited_{_next++}";
        game.Write($"assets/{name}.mesh", text ?? TestGame.Box());
        return name;
    }

    private Answer Edit(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);

    private MeshFile Done(string mesh, params string[] steps)
    {
        var answer = Edit(mesh, steps);
        Assert.False(answer.Failed, answer.Text);
        return Now(mesh);
    }

    private MeshFile Now(string mesh) => game.Studio.Model(mesh, game.Root).Source;
    private string File(string mesh) => System.IO.File.ReadAllText(Path.Combine(game.Root, "assets", mesh + ".mesh"));

    // Every maker reads the call's text at every start: a step is one short line there, and all it takes is in the guide.
    [Fact]
    public void Every_step_is_one_line_in_the_call_and_the_guide_has_all_its_words()
    {
        var lines = string.Concat(Guide.Parts.Where(p => p.Name is "steps" or "weights").Select(p => p.Text)).Replace("\n  ", " ").Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToArray();
        foreach (var (name, about, options) in Steps.All)
        {
            Assert.True(about.Length <= 110 && !about.Contains('\n'), $"{name}: a line of 110 letters at most, the rest belongs into the guide");
            Assert.Contains($"\n- {name} {about}\n", global::NoZ.Art.Edit.Call.About);
            var its = Assert.Single(lines, l => l.Contains($"`{name} ", StringComparison.Ordinal));
            foreach (var option in options) Assert.True(option == "both" || its.Contains(option + "=", StringComparison.Ordinal) || its.Contains($" {option} <", StringComparison.Ordinal), $"the guide's line of {name} has no {option}=");
        }
        Assert.InRange(global::NoZ.Art.Edit.Call.About.Length, 1000, 4500);
    }

    private static Vector3 Size(MeshFile mesh)
    {
        var box = Box.Empty;
        foreach (var f in mesh.Faces) foreach (var v in f.Vertices) box = box.With(mesh.Vertices[v]);
        return box.Size;
    }

    // Every edge has two faces that run along it in opposite ways.
    private static bool Closed(MeshFile mesh)
    {
        var edges = new HashSet<(int, int)>();
        foreach (var f in mesh.Faces) for (var i = 0; i < f.Vertices.Length; i++) if (!edges.Add((f.Vertices[i], f.Vertices[(i + 1) % f.Vertices.Length]))) return false;
        return edges.All(e => edges.Contains((e.Item2, e.Item1)));
    }

    // A piece named with replace=on takes away its own twin, not all of the other side.
    [Fact]
    public void Mirror_replaces_a_piece_by_its_copy_and_leaves_the_rest()
    {
        var name = New();
        var before = Done(name, "cut all across=x at=0");
        var after = Done(name, "colour facing:up x>0 tone=0.9", "mirror facing:up x>0 replace=on");
        Assert.Equal(before.FaceCount, after.FaceCount);
        Assert.Equal(2, after.Faces.Count(f => f.Tone > 0.85f));
        Assert.True(Closed(after));
        Assert.Contains("nothing is taken away", Edit(New(), "cut all across=x at=0", "move points x<-0.4 by=-0.3,0,0", "mirror facing:left x>0 replace=on").Text);
    }

    [Fact]
    public void Move_scale_and_rotate_change_what_is_named()
    {
        Assert.Equal(2.5f, Size(Done(New(), "move facing:up by=0,0.5,0")).Y, 3);
        Assert.Equal(2.5f, Size(Done(New(), "move facing:up by=0.5")).Y, 3);           // outward
        Assert.Equal(3f, Size(Done(New(), "move points y>1 by=0,1,0")).Y, 3);
        Assert.Equal(new Vector3(2f, 4f, 2f), Size(Done(New(), "scale all by=2")));
        var turned = Size(Done(New(), "rotate all by=0,0,90"));
        Assert.Equal((2f, 1f), (MathF.Round(turned.X, 3), MathF.Round(turned.Y, 3)));
    }

    [Fact]
    public void Both_moves_the_other_side_the_other_way()
    {
        var mesh = Done(New(), "move points x>0 y>1 by=0.2,0,0 both=on");
        Assert.Equal(1.4f, Size(mesh).X, 3);
        Assert.Equal(-0.7f, mesh.Vertices.Min(v => v.X), 3);
    }

    [Fact]
    public void A_patch_is_all_that_is_joined_in_one_colour()
    {
        // Two of the four green sides toned, over a corner of the box; the tone alone finds them too.
        var mesh = Done(New(), "cut all across=y at=1", "colour x>0.4 tone=0.3", "colour z<-0.4 tone=0.3");
        Assert.Equal(4, new Choice(mesh, "patch:0.5,0.5,0").Count);
        Assert.Equal(4, new Choice(mesh, "tone:0.3").Count);
        var told = Planes.Describe(mesh);
        Assert.Contains("red 0.5, 20000 cm2, faces front", told);
        foreach (var line in told.Split('\n').Where(l => l.Contains("patch:"))) Assert.True(new Choice(mesh, line.Trim().Split(' ')[0]).Count > 0);
        Assert.Equal(2, new Choice(mesh, "patch:0,0.5,0.5").Count);
        Assert.Equal(6, new Choice(mesh, "patch:0,0.5,0.5+0.5,0.5,0").Count);
    }

    [Fact]
    public void Both_goes_by_the_meshs_own_middle()
    {
        var mesh = Done(New(), "cut all across=x at=0", "move all by=0.0034,0,0", "move points x>0.1 y>1 by=0.2,0,0 both=on");
        Assert.Equal((-0.6966f, 0.7034f), (MathF.Round(mesh.Vertices.Min(v => v.X), 4), MathF.Round(mesh.Vertices.Max(v => v.X), 4)));
    }

    [Fact]
    public void A_planes_other_side_may_be_made_of_other_faces()
    {
        var mesh = Done(New(), "cut x<0 across=y at=1", "plane x>0.4 to=side both=on");
        Assert.Equal([0.5f, 1f, 1.5f], mesh.Faces.Where(f => f.Plane == "side").Select(f => f.Vertices.Average(v => mesh.Vertices[v].Y)).Order());
        // What takes faces away or moves them finds them there too.
        Assert.Equal(4, Done(New(), "cut x<0 across=y at=1", "delete x>0.4 both=on").FaceCount);
        mesh = Done(New(), "cut x<0 across=y at=1", "extrude x>0.4 by=0.1 both=on");
        Assert.Equal((-0.6f, 0.6f), (MathF.Round(mesh.Vertices.Min(v => v.X), 4), MathF.Round(mesh.Vertices.Max(v => v.X), 4)));
    }

    [Fact]
    public void Soft_takes_what_is_near_along_a_little()
    {
        var mesh = Done(New(), "cut all across=y at=1.5", "move points y>1.9 by=0,1,0 soft=1");
        var middle = mesh.Vertices.Select(v => v.Y).Distinct().Order().ToArray();
        Assert.Equal(3, middle.Length);
        Assert.InRange(middle[1], 1.6f, 2.4f);
    }

    [Fact]
    public void Extrude_and_cut_leave_the_surface_closed()
    {
        var mesh = Done(New(), "extrude facing:up by=0.5", "scale last by=0.5");
        Assert.Equal((10, 12), (mesh.FaceCount, mesh.Vertices.Count));
        Assert.Equal(2.5f, Size(mesh).Y, 3);
        Assert.True(Closed(mesh));
        mesh = Done(New(), "cut all across=y at=0.7");
        Assert.Equal((10, 12), (mesh.FaceCount, mesh.Vertices.Count));
        Assert.True(Closed(mesh));
        // A cut through one face only: its neighbours take the corners, nothing opens.
        mesh = Done(New(), "cut facing:front across=y at=0.7");
        Assert.Equal(7, mesh.FaceCount);
        Assert.True(Closed(mesh));
    }

    [Fact]
    public void A_plane_is_named_closed_and_has_one_colour()
    {
        var name = New();
        var answer = Edit(name, "plane facing:front to=face tone=0.8", "plane facing:up to=lid", "plane facing:left to=lid tone=mean");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("new planes face, lid", answer.Text);
        var mesh = Now(name);
        Assert.Equal([("face", 1), ("lid", 2)], MeshPlanes.List(mesh).Select(p => (p.Name, p.Faces.Length)));
        Assert.Equal(0.8f, mesh.Faces.Single(f => f.Plane == "face").Tone);
        Assert.Equal(8, mesh.SharpEdges.Count);         // four round the front, six round the two, two of them the same
        // Named by its plane from then on, and lost marks made again.
        mesh = Done(name, "soften plane:lid", "colour face tone=+0.1");
        Assert.Equal(0.9f, mesh.Faces.Single(f => f.Plane == "face").Tone);
        Assert.Equal(2, mesh.SharpEdges.Count);
        Assert.Equal(8, Done(name, "plane lid").SharpEdges.Count);
        Assert.Empty(MeshPlanes.List(Done(name, "plane all to=none")));
        Assert.Contains("in no plane", Edit(name, "plane all").Text);
    }

    [Fact]
    public void Fill_closes_what_delete_opened_and_flip_turns_round()
    {
        var name = New();
        Assert.Equal(5, Done(name, "delete facing:up").FaceCount);
        var mesh = Done(name, "fill all");
        Assert.Equal(6, mesh.FaceCount);
        Assert.True(Closed(mesh));
        Assert.StartsWith($"{name}: nothing broken", game.Call("check", name).Text);
        Assert.False(Closed(Done(name, "flip facing:front")));
        Assert.Contains("newly broken", Edit(New(), "flip facing:front").Text);
    }

    [Fact]
    public void Mirror_makes_the_other_half_from_this_one()
    {
        var name = New();
        // Half a box, 0.1 higher, and its other side from it.
        var mesh = Done(name, "cut all across=x at=0", "delete x<0", "move points x>0.4 y>1 by=0,0.1,0", "mirror all");
        Assert.Equal(10, mesh.FaceCount);
        Assert.True(Closed(mesh));
        Assert.Equal(1f, Size(mesh).X, 3);
        mesh = Done(New(), "cut all across=x at=0", "move points x>0.4 y>1 by=0,0.1,0", "mirror x>0 replace=on");
        Assert.True(Closed(mesh));
        Assert.Equal(4, mesh.Vertices.Count(v => v.Y > 2.05f));
    }

    [Fact]
    public void Mirror_swaps_the_bones_of_the_sides()
    {
        var name = New("version 1\npalette paint\nbones {\n    bone Hips { head 0 0 0; length 1 }\n    bone LeftArm parent=Hips { head 0.2 1 0; length 1 }\n    bone RightArm parent=Hips { head -0.2 1 0; length 1 }\n}\nvertices {\n    v 0.2 0 0 { w LeftArm 1 }\n    v 0.4 0 0 { w LeftArm 1 }\n    v 0.4 1 0 { w LeftArm 1 }\n}\nfaces {\n    f 0 1 2 gradient=red\n}\n");
        var mesh = Done(name, "mirror all");
        Assert.Equal(6, mesh.Vertices.Count);
        Assert.Equal("RightArm", Assert.Single(mesh.WeightsOf(5)!).Bone);
    }

    [Fact]
    public void Colour_shade_sharp_part_set_add_and_weld()
    {
        var name = New();
        var mesh = Done(name, "colour facing:back gradient=red tone=0.4", "colour facing:back tone=+0.1");
        Assert.Contains(mesh.Faces, f => f is { Gradient: "red", Tone: 0.5f } && f.Vertices[0] == 7);
        Assert.Equal(4, Done(name, "sharp facing:up").SharpEdges.Count);
        Assert.Empty(Done(name, "soften all").SharpEdges);
        mesh = Done(name, "part facing:up to=lid", "shade lid smooth=off", "set island_normals=1 smooth_angle=20 shading=own");
        Assert.Equal(["body", "lid"], mesh.Groups.Select(g => g.Part));
        Assert.Equal((1f, 20f, true), (mesh.IslandNormals, mesh.SmoothAngle, mesh.OwnShading));
        mesh = Done(name, "add 0.5,2,0.5 0.5,2,-0.5 0.9,2.4,0 gradient=red part=fin");
        Assert.Equal((7, 9), (mesh.FaceCount, mesh.Vertices.Count));                   // two corners were there
        Assert.Equal("fin", mesh.Groups[^1].Part);
        var welded = Done(New(), "move points vertices:0 by=0.9999,0,0", "weld all within=0.001");
        Assert.Equal(7, welded.Vertices.Count);
    }

    [Fact]
    public void A_call_that_fails_changes_nothing_and_says_which_step()
    {
        var name = New();
        var answer = Edit(name, "move all by=1,0,0", "colour all gradient=blue");
        Assert.True(answer.Failed);
        Assert.Contains("step 2", answer.Text);
        Assert.Contains("red", answer.Text);
        Assert.Equal(0.5f, Now(name).Vertices.Max(v => v.X));
        Assert.True(Edit(name, "delete all").Failed);
        Assert.True(Edit(name, "delete facing:up", "delete faces:3").Failed);           // the numbers have changed
        Assert.Equal(TestGame.Box(), File(name));
    }

    // A step that is right and finds nothing is told and passed over; one that is wrong stops all; where all find nothing, nothing is done.
    [Theory]
    [InlineData("quads all")]
    [InlineData("thin facing:up")]
    [InlineData("plane facing:up")]
    [InlineData("fill facing:up")]
    [InlineData("weld all")]
    public void A_step_with_nothing_to_do_leaves_the_others_done(string idle)
    {
        var name = New();
        var answer = Edit(name, "move all by=1,0,0", idle, "move last by=0,1,0", "colour all tone=0.7");
        Assert.True(answer.Failed == (idle == "weld all"), answer.Text);        // welded, nothing is `last`
        if (!answer.Failed)
        {
            Assert.Contains($"NOTHING TO DO for `{idle}`: ", answer.Text);
            Assert.Equal(1.5f, Now(name).Vertices.Max(v => v.X));
            Assert.All(Now(name).Faces, f => Assert.Equal(0.7f, f.Tone));
        }
        name = New();
        Assert.False(Edit(name, "move all by=1,0,0", idle).Failed);
        Assert.Equal(1.5f, Now(name).Vertices.Max(v => v.X));
        answer = Edit(name, "move all by=1,0,0", idle, "colour all gradient=blue");
        Assert.True(answer.Failed);
        Assert.Contains("step 3", answer.Text);
        Assert.True(Edit(name, idle).Failed);
        answer = Edit(name, idle, idle);
        Assert.True(answer.Failed);
        Assert.Contains("None of the steps is done", answer.Text);
        Assert.Equal(1.5f, Now(name).Vertices.Max(v => v.X));
    }

    [Fact]
    public void A_cut_that_is_there_is_nothing_to_do_and_one_beside_the_faces_is_wrong()
    {
        var name = New();
        Done(name, "cut all across=y at=1");
        Assert.Contains("an edge along y = 1 already", Edit(name, "cut all across=y at=1", "move all by=0,1,0").Text);
        Assert.Equal(1f, Now(name).Vertices.Min(v => v.Y));
        Assert.True(Edit(name, "cut all across=y at=9", "move all by=0,1,0").Failed);
        Assert.Equal(1f, Now(name).Vertices.Min(v => v.Y));
    }

    [Fact]
    public void Of_several_meshes_one_with_nothing_to_do_stops_none()
    {
        var (made, bare) = (New(), New());
        Done(made, "plane all to=sides");
        Assert.True(game.Call("edit", $"{made},{bare}", "picture=0", "do=plane all by=island").Text.Contains("in planes already"));
        Assert.All(Now(bare).Faces, f => Assert.NotEqual("", f.Plane));
        Assert.True(game.Call("edit", $"{made},{bare}", "picture=0", "do=plane all by=island").Failed);
    }

    [Fact]
    public void A_draft_is_seen_and_undone_and_only_save_writes_it()
    {
        var name = New();
        Done(name, "colour all gradient=red");
        Assert.Equal(TestGame.Box(), File(name));
        Assert.Contains("green -> red", game.Call("compare", name, "with=file", "words=1").Text);
        Done(name, "move all by=0,1,0");
        // Another program run sees the same draft.
        using (var other = new Studio(new Game(game.Root))) Assert.Equal(1f, other.Model(name, game.Root).Source.Vertices.Min(v => v.Y));
        Assert.False(game.Call("edit", name, "undo=1", "picture=0").Failed);
        Assert.Equal(0f, Now(name).Vertices.Min(v => v.Y));
        Assert.Contains("saved", game.Call("save", name).Text);
        Assert.DoesNotContain("gradient=green", File(name));
        Assert.Equal(File(name), MeshFile.Parse(File(name), "x.mesh").Write());
        Assert.Contains("a draft", game.Call("edit", name, "undo=1", "picture=0").Text);
        Assert.Contains("as its file has it", game.Call("edit", name, "undo=all", "picture=0").Text);
    }

    [Fact]
    public void Undo_names_what_it_takes_and_does_not_count_a_failed_call()
    {
        Answer Call(string name, params string[] args) => game.Call("edit", [name, "picture=0", .. args]);
        var name = New();
        Done(name, "colour all gradient=red");
        Done(name, "move all by=0,1,0", "move all by=0,1,0");
        // Steps that fail after an undo leave what it would have taken.
        var answer = Call(name, "undo=1", "do=move nothing_like_it by=1,0,0");
        Assert.True(answer.Failed);
        Assert.Contains("Nothing is taken back either", answer.Text);
        Assert.Equal(2f, Now(name).Vertices.Min(v => v.Y));
        // Its undo is still wanted: the next call's is that of the good one.
        answer = Call(name, "undo=1", "do=move all by=0,0.5,0");
        Assert.Contains("1 call taken back: `move all by=0,1,0`; `move all by=0,1,0`. The last is now `colour all gradient=red`", answer.Text);
        Assert.Equal(0.5f, Now(name).Vertices.Min(v => v.Y));
        // One refused without an undo has nothing to take back, and says so; undo=1 after it means it and takes no good one.
        answer = Call(name, "do=move nothing_like_it by=1,0,0");
        Assert.True(answer.Failed);
        Assert.Contains("Nothing is changed, so there is nothing to undo.", answer.Text);
        answer = Call(name, "undo=1");
        Assert.Contains("nothing taken back: the last call was refused and had changed nothing (`move nothing_like_it by=1,0,0`). The one before it stands, `move all by=0,0.5,0`: undo=1 once more takes that back", answer.Text);
        Assert.Equal(0.5f, Now(name).Vertices.Min(v => v.Y));
        Assert.Contains("1 call taken back: `move all by=0,0.5,0`", Call(name, "undo=1").Text);
        // Two are the refused one and the good one before it.
        Done(name, "move all by=0,2,0");
        Assert.True(Call(name, "do=colour all gradient=no_such_colour").Failed);
        Assert.Contains("1 call taken back: `move all by=0,2,0`, and the refused one after it had changed nothing", Call(name, "undo=2").Text);
        Assert.Equal(0f, Now(name).Vertices.Min(v => v.Y));
        // A good call after a failed one is the one that goes.
        Assert.True(Edit(name, "move nothing_like_it by=1,0,0").Failed);
        Done(name, "move all by=0,3,0");
        Assert.Contains("taken back: `move all by=0,3,0`", Call(name, "undo=1").Text);
        Assert.Contains("without `colour all gradient=red`", Call(name, "undo=all").Text);
        Assert.Contains("nothing to undo", Call(name, "undo=1").Text);
    }

    [Fact]
    public void Both_sides_go_where_they_are_cut_otherwise_and_what_reaches_past_is_named()
    {
        // On the ground: at the left one square and one beyond, at the right the first as two triangles, the second joined with a third.
        var name = $"uneven_{_next++}";
        game.Write($"assets/{name}.mesh", "version 1\npalette paint\nvertices {\n"
            + string.Concat(new[] { "0.1 0 0", "0.2 0 0", "0.2 0 -0.1", "0.1 0 -0.1", "0.3 0 0", "0.3 0 -0.1", "0.4 0 0", "0.4 0 -0.1", "-0.1 0 0", "-0.2 0 0", "-0.2 0 -0.1", "-0.1 0 -0.1", "-0.4 0 0", "-0.4 0 -0.1" }.Select(v => $"    v {v}\n"))
            + "}\nfaces part=body {\n" + string.Concat(new[] { "0 1 2 3", "1 4 5 2", "4 6 7 5", "10 9 8", "11 10 8", "13 12 9 10" }.Select(f => $"    f {f} gradient=green\n")) + "}\n");
        Assert.Contains("2 faces there lie wholly on yours", Edit(name, "flip faces:0 both=on").Text);
        Edit(name, "flip faces:0 both=on");
        var answer = Edit(name, "colour faces:0-1 gradient=red both=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("2 faces there lie wholly on yours", answer.Text);
        Assert.Contains("left because they reach past: faces:5", answer.Text);
        Assert.Equal([true, true, false, true, true, false], Now(name).Faces.Select(f => f.Gradient == "red"));
        // None wholly there: refused, and by itself it is done.
        answer = Edit(name, "delete faces:1 both=on");
        Assert.True(answer.Failed);
        Assert.Contains("only partly faces:5", answer.Text);
        Assert.Contains("nothing is done", answer.Text);
        Done(name, "delete faces:1");
        Assert.Equal(5, Now(name).FaceCount);
        Done(name, "delete faces:0 both=on");
        Assert.Equal(2, Now(name).FaceCount);
    }

    // Several names for one term, a way between two, and ways in numbers.
    [Fact]
    public void Faces_are_named_by_any_of_several_and_by_a_way_between()
    {
        var name = New();
        Done(name, "plane facing:front to=brow", "plane facing:up to=lid");
        bool[] Of(string words) => new Choice(game.Studio.Model(name, game.Root).Whole, words).Faces;
        // The box's faces: front, back, below, above, left, right.
        Assert.Equal([true, false, false, true, false, false], Of("plane:brow,lid"));
        foreach (var words in new[] { "plane:brow+plane:lid", "plane:brow+lid", "brow+lid", "facing:front+up", "facing:front+facing:up" }) Assert.Equal(Of("plane:brow,lid"), Of(words));
        Assert.Equal([true, false, false, false, false, false], Of("plane:brow+plane:lid not:facing:up"));
        Assert.Equal([false, true, true, false, true, true], Of("not:plane:brow+plane:lid"));
        Assert.Equal([true, false, false, true, false, false], Of("plane:brow+y>1.9"));
        // A face that looks aslant is in none of the six, and in what lies between two of them.
        var slope = New("version 1\npalette paint\nvertices {\n    v 0 0 1\n    v 1 0 0\n    v 1 1 0\n    v 0 1 1\n}\nfaces part=body {\n    f 0 1 2 3 gradient=red\n}\n");
        bool There(string words)
        {
            try { return new Choice(game.Studio.Model(slope, game.Root).Whole, words).Faces[0]; }
            catch (ArtException e) when (e.Message.StartsWith("no face fits", StringComparison.Ordinal)) { return false; }
        }
        Assert.True(There("facing:left,front") && There("facing:front,left") && There("facing:1,0,1") && There("facing:0.5,0.2,0.4") && There("facing:45/0"));
        Assert.False(There("facing:right,front") || There("facing:0,1,0") || There("facing:-45/0") || There("facing:up"));
        Assert.Contains("nothing lies between", Assert.Throws<ArtException>(() => There("facing:left,right")).Message);
        Assert.Contains("left,front", Assert.Throws<ArtException>(() => There("facing:side")).Message);
        // The corners of either.
        Done(name, "corners a=-0.5,3,0.5 b=0.5,3,0.5 c=0.5,3,-0.5 d=-0.5,3,-0.5", "planes top=a,b,c,d:red");
        Done(name, "move corner:a+corner:b by=0,0.5,0");
        var moved = Now(name);
        Assert.Equal([3.5f, 3.5f, 3f, 3f], new[] { "a", "b", "c", "d" }.Select(c => moved.Vertices[NoZ.Editor.Graphics3D.MeshCorners.Find(moved, c)].Y));
    }

    [Fact]
    public void Save_takes_names_with_a_star()
    {
        foreach (var name in new[] { "starred_a", "starred_b", "other_a" }) { game.Write($"assets/{name}.mesh", TestGame.Box()); Done(name, "move all by=0,1,0"); }
        Assert.Contains("other_a", game.Call("save", "nobody_*").Text);
        Assert.True(game.Call("save", "nobody_*").Failed);
        var answer = game.Call("save", "starred_*");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("starred_a", answer.Text);
        Assert.Contains("starred_b", answer.Text);
        Assert.Equal(["other_a"], game.Studio.Drafts.Unsaved().Select(d => Path.GetFileNameWithoutExtension(d.Path)).Where(n => n.StartsWith("starred_", StringComparison.Ordinal) || n == "other_a"));
        // One of several without a draft is passed over, one that isn't there is told and no reason to leave the others.
        answer = game.Call("save", "nobody_*,starred_a,other_a");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("passed over: no draft fits `nobody_*`", answer.Text);
        Assert.Contains("other_a saved to", answer.Text);
        Done("other_a", "move all by=0,1,0");
        answer = game.Call("save", "not_there,other_a");
        Assert.True(answer.Failed);
        Assert.Contains("other_a saved to", answer.Text);
    }

    [Fact]
    public void Of_many_steps_only_what_did_not_go_as_told_is_told()
    {
        var name = New();
        var said = game.Call("edit", [name, "picture=0", .. Enumerable.Range(0, 9).Select(i => $"do=move all by=0,{i + 1},0"), "do=weld all", "do=colour all gradient=red"]).Text;
        Assert.Contains("10 of 11 steps went as told (move 9, colour 1); to know of the others:\n  step 10, `weld all`: NOTHING TO DO for ", said);
        Assert.Contains("all 9 steps went as told (move 9)", game.Call("edit", [name, "picture=0", .. Enumerable.Range(0, 9).Select(i => $"do=move all by=0,{i + 1},0")]).Text);
        Assert.DoesNotContain("went as told", game.Call("edit", name, "picture=0", "do=move all by=0,1,0", "do=move all by=0,1,0").Text);
    }

    // What is a word of the call and no step is named as that.
    [Fact]
    public void Save_as_a_step_is_told_where_it_stands()
    {
        var answer = game.Call("edit", New(), "do=save");
        Assert.True(answer.Failed);
        Assert.Contains("`save=true`", answer.Text);
    }

    [Fact]
    public void Saving_keeps_what_somebody_else_wrote_since()
    {
        var name = New();
        Done(name, "colour facing:up gradient=red");
        // The user moves the bottom in the editor meanwhile.
        game.Write($"assets/{name}.mesh", TestGame.Box().Replace("v -0.5 0 0.5", "v -0.7 0 0.5"));
        var answer = game.Call("save", name);
        Assert.False(answer.Failed, answer.Text);
        var mesh = MeshFile.Parse(File(name), "x.mesh");
        Assert.Contains(mesh.Vertices, v => v.X == -0.7f);
        Assert.Equal(2, mesh.Faces.Count(f => f.Gradient == "red"));
        // What can't be put together is not written, and what is there stays.
        Done(name, "cut all across=y at=1");
        var theirs = File(name).Replace("    f 0 1 2 3 gradient=red\n", "    f 0 1 2 gradient=red\n    f 0 2 3 gradient=red\n");
        Assert.NotEqual(File(name), theirs);
        game.Write($"assets/{name}.mesh", theirs);
        Assert.True(game.Call("save", name).Failed);
        Assert.Equal(theirs, File(name));
        Assert.False(game.Call("edit", name, "undo=all", "picture=0").Failed);
        Assert.Equal(7, Now(name).FaceCount);
    }

    [Fact]
    public void Save_says_what_the_game_does_not_have_yet()
    {
        var name = New();
        Done(name, "move all by=0,1,0");
        Assert.Contains("not imported yet", game.Call("save", name).Text);
        Assert.Contains(name, game.Call("save").Text);
    }

    [Fact]
    public void Import_runs_the_games_own_importer_and_tells_what_went_wrong()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = New();
        Done(name, "move all by=0,1,0");
        game.Call("save", name);
        game.Write("import.cmd", $"@echo [warning] {name}.mesh is odd\r\n@echo Imported: 3 asset(s) exported in 0.1 s\r\n");
        var answer = game.Call("import");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("3 asset(s)", answer.Text);
        Assert.Contains("is odd", answer.Text);
        Assert.Empty(game.Studio.Drafts.NotImported);
        Done(name, "move all by=0,1,0");
        game.Call("save", name);
        game.Write("import.cmd", "@exit /b 3\r\n");
        Assert.True(game.Call("import").Failed);
        Assert.Contains(name, Path.GetFileNameWithoutExtension(Assert.Single(game.Studio.Drafts.NotImported)));
    }

    [PictureFact]
    public void An_edit_shows_itself_before_and_after()
    {
        using var picture = game.Picture("edit", New(), "do=colour facing:front gradient=green", "size=200");
        Assert.True(picture.Width > 200);
    }
}

public sealed class BriefTests(TestGame game) : IClassFixture<TestGame>
{
    [PictureFact]
    public void Brief_has_the_rules_the_neighbours_and_itself()
    {
        game.Write("art.cfg", "[approved]\nboxes = box\n\n[brief]\nall = art.md#Rules\nboxes = art.md#Boxes, gone.md\n");
        game.Write("art.md", "# Art\n\nnot this\n\n## Rules\n\nPlain shapes.\n\n### More\n\nTwo colours.\n\n## Boxes\n\nStand upright.\n\n## Else\n\nnor this\n");
        game.Write("assets/new_box.mesh", TestGame.Box(height: 4f));
        using var studio = new Studio(new Game(game.Root));
        Answer Brief(params string[] words) => Calls.Run(studio, "brief", Args.FromWords(Calls.Find("brief"), words), game.Root);
        Assert.Contains("boxes: box", Brief().Text);
        var answer = Brief("new_box");
        Assert.False(answer.Failed, answer.Text);
        foreach (var said in new[] { "Plain shapes.", "Two colours.", "Stand upright.", "gone.md, which is not there", "box: 2.00 m high", "height 4.00 m, they 2.00 m" }) Assert.Contains(said, answer.Text);
        foreach (var other in new[] { "not this", "nor this" }) Assert.DoesNotContain(other, answer.Text);
        Assert.Single(answer.Pictures);
        Assert.Single(Brief("boxes").Pictures);
        Assert.Contains("boxes", Brief("no_such").Text);
    }

    [PictureFact]
    public void A_heading_with_commas_is_found_and_what_was_cut_off_is_said_first()
    {
        game.Write("art.cfg", "[approved]\nboxes = box\n\n[brief]\nall = words.md#Size, colour, light, words.md#Else\nboxes = long.md\nvfx = long.md\n");
        game.Write("words.md", "# Words\n\n## Size\n\nnot this\n\n## Size, colour, light\n\nAll three.\n\n## Else\n\nand this\n");
        using var studio = new Studio(new Game(game.Root));
        Answer Brief(string what) => Calls.Run(studio, "brief", Args.FromWords(Calls.Find("brief"), [what]), game.Root);
        game.Write("long.md", "short\n");
        var whole = Brief("boxes").Text;
        foreach (var said in new[] { "All three.", "and this" }) Assert.Contains(said, whole);
        foreach (var other in new[] { "not this", "no heading", "CUT OFF" }) Assert.DoesNotContain(other, whole);
        // It ends with a paragraph, a point of a list or a sentence, not in the middle of one, and no heading stands there alone.
        string Ends(IEnumerable<string> lines)
        {
            game.Write("long.md", string.Join('\n', lines));
            return System.Text.RegularExpressions.Regex.Match(Brief("boxes").Text, @"([^\n]*)\n\.\.\. the rest: ").Groups[1].Value;
        }
        Assert.StartsWith("ends ", Ends(Enumerable.Range(1, 300).Select(i => i % 8 == 1 ? $"- begins {i}" : i % 8 == 0 ? $"  ends {i}" : $"  goes on {i}")).TrimStart());
        Assert.StartsWith("Closed ", Ends(Enumerable.Range(1, 300).Select(i => i % 10 == 0 ? $"Closed {i}." : $"open {i}")));
        Assert.DoesNotContain("#", Ends(Enumerable.Range(1, 300).Select(i => i % 5 == 0 ? $"## Heading {i}" : i % 5 == 1 ? "" : $"word {i}")));
        game.Write("long.md", string.Join('\n', Enumerable.Range(1, 400).Select(i => i == 300 ? "## The far end" : $"line {i}")));
        foreach (var what in new[] { "boxes", "effects" })
        {
            var cut = Brief(what).Text;
            Assert.StartsWith("CUT OFF", cut);
            Assert.Contains("..400` (The far end)", cut);
            // Who has only these calls reads on by the call that stands there.
            var calls = 0;
            for (; System.Text.RegularExpressions.Regex.Match(cut, "brief read=(long.md:[0-9]+[.][.]400)") is { Success: true } rest; calls++)
                cut = Calls.Run(studio, "brief", Args.FromWords(Calls.Find("brief"), [$"read={rest.Groups[1].Value}"]), game.Root).Text;
            Assert.InRange(calls, 1, 3);
            Assert.EndsWith("line 400", cut);
        }
    }
}
