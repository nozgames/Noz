//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A form out of named corners: made, moved by its names, and told all at once when it is half wrong.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class FormTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    // A small face far below, so that the form touches nothing.
    private string New()
    {
        var name = $"form_{_next++}";
        game.Write($"assets/{name}.mesh", "version 1\npalette paint\nvertices {\n    v -0.1 -2 0\n    v 0.1 -2 0\n    v 0 -2 -0.1\n}\nfaces part=body {\n    f 0 1 2 gradient=green\n}\n");
        return name;
    }

    private Answer Edit(string mesh, params string[] steps) => game.Call("edit", [mesh, "picture=0", .. steps.Select(s => "do=" + s)]);
    private (MeshFile Mesh, string Said) Done(string mesh, params string[] steps)
    {
        var answer = Edit(mesh, steps);
        Assert.False(answer.Failed, answer.Text);
        return (game.Studio.Model(mesh, game.Root).Source, answer.Text);
    }

    // A block, 0.2 wide: its left half and the middle; the planes written round as it comes.
    private const string Corners = "corners both=on top=0,1.2,0.1 back=0,1.2,-0.1 chin=0,1,0.1 nape=0,1,-0.1 brow=0.1,1.2,0.1 ear=0.1,1.2,-0.1 jaw=0.1,1,0.1 neck=0.1,1,-0.1";
    private const string Planes = "planes both=on part=head face=top,brow,jaw,chin:red/0.8 side=brow,ear,neck,jaw:red/0.6 rear=back,ear,neck,nape:red/0.4 crown=top,brow,ear,back:red/0.9 under=chin,jaw,neck,nape:red/0.2";

    [Fact]
    public void Corners_and_planes_make_a_closed_form_that_faces_outward()
    {
        var (mesh, said) = Done(New(), Corners, Planes);
        Assert.Equal(1 + 10, mesh.FaceCount);
        Assert.Equal(3 + 12, mesh.Vertices.Count);
        Assert.Contains("corners: 12 new", said);
        Assert.Contains("10 planes made", said);
        Assert.Contains("closed all round", said);
        Assert.DoesNotContain("not flat", said);
        Assert.Equal(new Vector3(-0.1f, 1.2f, 0.1f), mesh.Vertices[MeshCorners.Find(mesh, "brow.R")]);
        var head = mesh.Groups.Single(g => g.Part == "head").Faces;
        Assert.All(head, f => Assert.True(Vector3.Dot(Choice.Normal(mesh, f), Choice.Middle(mesh, f) - new Vector3(0, 1.1f, 0)) > 0f, f.Plane));
        Assert.Equal(2, head.Count(f => f.Plane == "side" && f.Gradient == "red" && f.Tone == 0.6f));
        // The border of a plane is sharp, the seam of its halves on the middle not.
        var (top, chin, brow, jaw) = (MeshCorners.Find(mesh, "top"), MeshCorners.Find(mesh, "chin"), MeshCorners.Find(mesh, "brow"), MeshCorners.Find(mesh, "jaw"));
        bool Sharp(int a, int b) => mesh.SharpEdges.Exists(e => e.A == a && e.B == b || e.A == b && e.B == a);
        Assert.True(Sharp(brow, jaw));
        Assert.False(Sharp(top, chin));
        Assert.StartsWith("version 3", mesh.Write());
    }

    [Fact]
    public void A_plane_takes_vertices_that_have_no_name()
    {
        var name = New();
        var (mesh, _) = Done(name, "corners tip=0,-1.9,0.2", "planes flap=v0,v1,tip:red/0.7");
        var flap = mesh.Faces.Single(f => f.Plane == "flap");
        Assert.Equal([0, 1, MeshCorners.Find(mesh, "tip")], flap.Vertices.Order());
        // On both sides the vertex opposite takes its place.
        (mesh, _) = Done(name, "corners both=on out=0.3,-1.9,0.1", "planes both=on wing=v1,out,tip:red/0.5");
        Assert.Equal([0, 1], mesh.Faces.Where(f => f.Plane == "wing").Select(f => f.Vertices.Min()).Order());
        Assert.Contains("no corner `v99`", Edit(name, "planes flap=v0,v99,tip:red").Text);
    }

    [Fact]
    public void The_same_names_move_corners_and_replace_planes()
    {
        var name = New();
        var before = Done(name, Corners, Planes).Mesh;
        var (mesh, said) = Done(name, "corners both=on brow=0.12,1.25,?", "planes both=on side=brow,ear,neck,jaw:red/0.3");
        // Bent now, so each side is two triangles.
        Assert.Equal(before.FaceCount + 2, mesh.FaceCount);
        Assert.Contains("2 bent faces split along the outward diagonal", said);
        Assert.Equal(before.Vertices.Count, mesh.Vertices.Count);
        Assert.Contains("0 new, 2 moved: brow.L 5.4 cm, brow.R 5.4 cm", said);
        Assert.Contains("2 planes made in the place of 2 faces", said);
        Assert.Contains("not flat", said);
        Assert.Contains("at ", said);
        // What was left open of a corner that is there stays as it is.
        Assert.Equal(new Vector3(-0.12f, 1.25f, 0.1f), mesh.Vertices[MeshCorners.Find(mesh, "brow.R")]);
        Assert.All(mesh.Faces.Where(f => f.Plane == "side"), f => Assert.Equal(0.3f, f.Tone));
    }

    [Fact]
    public void A_name_twice_in_one_step_is_one_plane_of_two_polygons()
    {
        var name = New();
        var twice = Planes.Replace("side=brow,ear,neck,jaw:red/0.6", "side=brow,ear,neck:red/0.6 side=brow,neck,jaw");
        var (mesh, said) = Done(name, Corners, twice);
        Assert.Contains("12 planes made", said);
        Assert.Contains("closed all round", said);
        Assert.Equal(4, mesh.Faces.Count(f => f.Plane == "side" && f.Gradient == "red" && f.Tone == 0.6f));
        var (brow, neck) = (MeshCorners.Find(mesh, "brow"), MeshCorners.Find(mesh, "neck"));
        Assert.DoesNotContain(mesh.SharpEdges, e => e.A == brow && e.B == neck || e.A == neck && e.B == brow);
        // Named again later, all of them go.
        Assert.Contains("2 planes made in the place of 4 faces", Done(name, "planes both=on side=brow,ear,neck,jaw:red/0.3").Said);
        Assert.Contains("there before and replaced: side", Done(name, "planes both=on side=brow,ear,neck,jaw:red/0.4").Said);
        Assert.DoesNotContain("! ", Edit(name, "planes both=on side=brow,ear,neck,jaw:red/0.3").Text);
        // Of the same name and somewhere else: perhaps another one was meant.
        Assert.Contains("there was a plane side elsewhere", Edit(name, "corners new both=on p=0.5,2,0 q=0.6,2,0 r=0.5,2.1,0", "planes both=on side=p,q,r:red/0.3").Text);
        game.Call("edit", name, "undo=1", "picture=0");
        var two = Edit(name, "planes both=on side=brow,ear,neck:red/0.6 side=brow,neck,jaw:red/0.5");
        Assert.Contains("plane side is given two colours, red/0.6 and red/0.5", two.Text);
    }

    [Fact]
    public void A_corner_given_as_new_that_is_there_is_refused_and_one_that_moves_is_told()
    {
        var name = New();
        var before = Done(name, Corners.Replace("corners ", "corners new "), Planes).Mesh;
        var refused = Edit(name, "corners new both=on tooth=0.02,1.05,0.12 jaw=0.03,1.04,0.12", "planes both=on part=head tooth=chin,tooth,jaw:red/1");
        Assert.True(refused.Failed);
        Assert.Contains("corner jaw.L is there already, at 0.1,1,0.1", refused.Text);
        Assert.Contains("1 thing wrong", refused.Text);
        Assert.Equal(before.Write(), game.Studio.Model(name, game.Root).Source.Write());
        // Without `new` it moves, and is told.
        var said = Done(name, "corners both=on tooth=0.02,1.05,0.12 jaw=0.03,1.04,0.12 ear=?,?,-0.101").Said;
        Assert.Contains("2 new, 4 moved: jaw.L 8.3 cm, jaw.R 8.3 cm, ear.L 1 mm, ear.R 1 mm", said);
        Assert.Contains("! jaw.L was there already and moved with a call that makes new ones", said);
        Assert.Contains("only one of the three can be left open in a new corner", Edit(name, "corners both=on tusk=0.1,?,?").Text);
    }

    [Fact]
    public void A_corner_whose_last_face_goes_is_there_for_the_planes_that_follow()
    {
        var name = New();
        var before = Done(name, Corners, Planes).Mesh;
        // Every plane at the jaw, then others there.
        var (mesh, said) = Done(name, "delete plane:face", "delete plane:side", "delete plane:under", "colour plane:crown tone=0.5",
            "planes both=on part=head face=top,brow,jaw:red/0.8 face=top,jaw,chin side=brow,ear,neck,jaw:red/0.6 under=chin,jaw,neck,nape:red/0.2");
        Assert.DoesNotContain("corners that are gone", said);
        Assert.Equal(before.Vertices.Count, mesh.Vertices.Count);
        // One that nothing takes up again goes at the end, and is told.
        (mesh, said) = Done(name, "delete plane:face", "delete plane:side", "delete plane:under", "planes both=on part=head face=top,brow,chin:red/0.8");
        Assert.Contains("corners that are gone: jaw.L, jaw.R", said);
        Assert.Equal(-1, MeshCorners.Find(mesh, "jaw"));
        Assert.Contains("no face would be left", Edit(name, "delete y>-9").Text);
        // All of a mesh may go when something comes in its place.
        Assert.Equal(2, Done(name, "delete y>-9", "planes both=on face=top,brow,chin:red/0.8").Mesh.FaceCount);
    }

    [Fact]
    public void A_form_out_of_a_file_is_the_one_of_the_command_line()
    {
        var (name, other) = (New(), New());
        var before = Done(name, Corners, Planes).Mesh;
        game.Write("block.form", "# a block\n" + Corners.Replace(" both=on", " new both=on").Replace(" chin=0,1,0.1", "   # its top\n  chin=0, 1, 0.1\n") + "\n\n" + Planes.Replace(" side", "\nside") + "\n");
        Assert.Equal(before.Write(), Done(other, "corners block.form", "planes block.form").Mesh.Write());
        Assert.Contains("corner top is there already", Edit(other, "corners block.form").Text);
        // Beside words of the line; without headings all of it.
        game.Write("bare.form", "one=0,0,0");
        Assert.Contains("2 new", Done(New(), "corners bare.form more=0,0,1").Said);
        game.Write("only.form", "corners\none=0,0,0");
        Assert.Contains("no line `planes`", Edit(other, "planes only.form").Text);
        Assert.Contains("there is no nowhere.form", Edit(other, "corners nowhere.form").Text);
    }

    [Fact]
    public void A_corner_is_moved_by_its_name_alone_or_with_its_twin()
    {
        var name = New();
        Done(name, Corners, Planes);
        var (one, said) = Done(name, "move corner:brow by=0.01,0,0");
        Assert.Contains("brow.R stays as it is", said);
        Assert.Equal(0.11f, one.Vertices[MeshCorners.Find(one, "brow.L")].X, 4);
        // As different as they are now, both go as far.
        var (both, _) = Done(name, "move corner:brow by=0.01,0.02,0 both=on");
        Assert.Equal(0.12f, both.Vertices[MeshCorners.Find(both, "brow.L")].X, 4);
        Assert.Equal(new Vector3(-0.11f, 1.22f, 0.1f), both.Vertices[MeshCorners.Find(both, "brow.R")]);
        Assert.Contains("near it brow.L, brow.R", Edit(name, "move corner:brew by=0,0.1,0").Text);
        Assert.Contains("4 vertices moved", Done(name, "move corner:ja*,ne* by=0,0.01,0").Said);
        Assert.Contains("4 vertices moved", Done(name, "move corner:ja*,corner:ne* by=0,0.01,0").Said);
        var gone = Done(name, "delete plane:side", "delete plane:face", "delete plane:under");
        Assert.Contains("corners that are gone: ", gone.Said);
    }

    [Fact]
    public void A_depth_left_open_is_laid_on_its_plane()
    {
        var (mesh, said) = Done(New(), "corners both=on a=0,1,0.2 b=0,1.2,0.2 c=0.1,1.2,0.1 d=0.1,1,? e=0.05,0.9,?", "planes both=on front=a,b,c,d,e:red/0.5");
        Assert.Equal(new Vector3(0.1f, 1f, 0.1f), mesh.Vertices[MeshCorners.Find(mesh, "d")]);
        Assert.Equal(new Vector3(-0.05f, 0.9f, 0.15f), mesh.Vertices[MeshCorners.Find(mesh, "e.R")]);
        Assert.DoesNotContain("not flat", said);
        Assert.Contains("open 1 edge: round", said);
    }

    [Fact]
    public void All_that_is_wrong_is_said_at_once()
    {
        var name = New();
        var answer = Edit(name, "corners both=on top=0,1.2,0.1 chin=0,1 brow=0.1,1.2,0.1 jaw=0.1,1,0.1 jaw=0,0,0 2x=1,1,1 lid=0.1,1.1,? ear.R=0.2,1,0",
            "planes both=on face=top,brwo,jaw,chin:red/0.8 side=brow,jaw:red/0.6 rear=top,brow,jaw:rde/0.4 low=top,brow,jaw:red/7 bare=top,brow,jaw");
        Assert.True(answer.Failed);
        foreach (var said in (string[])["corner chin=0,1: x,y,z", "corner jaw is given twice", "`2x` is no name", "corner ear.R at x=0.2 lies on the other side", "plane face: no corner `brwo`; near it brow.L",
            "plane side has 2 corners", "plane rear: palette", "plane low: `red/7` is no colour", "plane bare has no colour"])
            Assert.Contains(said, answer.Text);
        // What is told as a corner is not told again as a plane's.
        Assert.DoesNotContain("no corner `chin`", answer.Text);
        Assert.Equal(1, game.Studio.Model(name, game.Root).Source.FaceCount);
    }

    [Fact]
    public void Loops_that_are_no_surface_are_told_by_their_names()
    {
        var name = New();
        Assert.Contains("two of its edges cross; in order round it they are", Edit(name, Corners, "planes both=on face=top,jaw,brow,chin:red/0.8").Text);
        Assert.Contains("the edge brow.L-jaw.L is in 3 planes", Edit(name, Corners, Planes + " fin=brow,jaw,nape:red/0.1").Text);
        Assert.Contains("no plane after it has it", Edit(name, "corners both=on a=0.1,1,?").Text);
        Assert.Contains("in no plane yet: ", Done(name, Corners).Said);
        // In a later call they are there.
        Assert.Contains("closed all round", Done(name, Planes).Said);
    }

    [Fact]
    public void A_corner_can_be_seen_and_named_in_other_steps()
    {
        var name = New();
        Done(name, Corners, Planes);
        var (mesh, _) = Done(name, "delete plane:crown", "add top brow ear back both=on", "corners nose=0,1.1,0.2");
        Assert.Equal(1 + 10, mesh.FaceCount);
        Assert.Contains("brow.L 0.1,1.2,0.1", game.Call("look", name, "close=corner:brow", "numbers=true").Text);
    }
}
