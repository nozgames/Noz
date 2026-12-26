//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Several steps in one call: numbers go along with what the steps before did, and a step that fails takes nothing with it when asked.
//

using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class FollowTests(TestGame game) : IClassFixture<TestGame>
{
    private Answer Edit(string name, params string[] words) => game.Call("edit", [name, "picture=0", .. words.Select(w => w.StartsWith('+') ? w[1..] : "do=" + w)]);
    private MeshFile Now(string name) => game.Studio.Model(name, game.Root).Source;

    // Four quads in a row over x -0.2..0.2, each of a colour of its own only by its number; and two triangles that lie as one quad over them.
    private void Row(string name) => game.Write($"assets/{name}.mesh", "version 2\npalette paint\nvertices {\n"
        + string.Concat(Enumerable.Range(0, 5).Select(i => FormattableString.Invariant($"    v {-0.2f + i * 0.1f:0.###} 0 0\n    v {-0.2f + i * 0.1f:0.###} 0.1 0\n")))
        + "    v 0 0.1 0.2\n    v 0.1 0.1 0.2\n    v 0.1 0.2 0.2\n    v 0 0.2 0.2\n}\nfaces part=body {\n"
        + string.Concat(Enumerable.Range(0, 4).Select(i => $"    f {i * 2} {i * 2 + 2} {i * 2 + 3} {i * 2 + 1} gradient=red\n"))
        + "    f 10 11 12 gradient=green\n    f 10 12 13 gradient=green\n}\n");

    private static float[] Planes(MeshFile mesh, string plane) => [.. mesh.Faces.Where(f => f.Plane == plane).Select(f => MathF.Round(Choice.Middle(mesh, f).X, 3)).Order()];

    [Fact]
    public void A_face_that_was_cut_is_all_its_pieces()
    {
        Row("pieces");
        var said = Edit("pieces", "cut faces:0-1 across=x at=-0.15", "cut faces:0-1 across=x at=-0.05", "plane faces:0-1 to=two", "plane faces:3 to=last");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("faces:0-1 by the numbers from before the first step, now faces:", said.Text);
        Assert.Equal([-0.175f, -0.125f, -0.075f, -0.025f], Planes(Now("pieces"), "two"));
        Assert.Equal([0.15f], Planes(Now("pieces"), "last"));
    }

    [Fact]
    public void Numbers_go_along_with_what_went_and_what_was_joined()
    {
        Row("goes");
        var said = Edit("goes", "delete faces:1", "plane faces:1-2 to=third", "quads green", "plane faces:5 to=quad", "move vertices:8 by=0,-0.1,0");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("1 of faces:1-2 went with a step before it", said.Text);
        var mesh = Now("goes");
        Assert.Equal([0.05f], Planes(mesh, "third"));
        Assert.Equal(4, Assert.Single(mesh.Faces, f => f.Plane == "quad").Vertices.Length);
        Assert.Equal(0.2f, mesh.Vertices.MinBy(v => v.Y).X, 4);
        // What went wholly is no other face that has its number now, and what a step made has none.
        Assert.Contains("a step before it took this face away", Edit("goes", "delete faces:0", "plane faces:0 to=no").Text);
        Assert.Contains("faces 0 to 3", Edit("goes", "cut red across=y at=0.05", "plane faces:4 to=no").Text);
    }

    [Fact]
    public void A_vertex_welded_into_another_is_that_one()
    {
        game.Write("assets/seam.mesh", "version 2\npalette paint\nvertices {\n    v 0 0 0\n    v 0.1 0 0\n    v 0.1 0.1 0\n    v 0 0.1 0\n    v 0.102 0 0\n    v 0.2 0 0\n    v 0.2 0.1 0\n    v 0.102 0.1 0\n}\n"
            + "faces part=body {\n    f 0 1 2 3 gradient=red\n    f 4 5 6 7 gradient=green\n}\n");
        var said = Edit("seam", "weld vertices:1,2,4,7 within=0.003", "move vertices:4 by=0,-0.1,0", "plane faces:1 to=there");
        Assert.False(said.Failed, said.Text);
        var mesh = Now("seam");
        Assert.Equal(6, mesh.Vertices.Count);
        Assert.InRange(mesh.Vertices.MinBy(v => v.Y).X, 0.099f, 0.103f);
        Assert.Equal("green", Assert.Single(mesh.Faces, f => f.Plane == "there").Gradient);
    }

    [Fact]
    public void Keep_leaves_what_was_done_before_the_step_that_failed()
    {
        Row("kept");
        var refused = Edit("kept", "colour faces:0 tone=0.9", "colour blue tone=0.1", "colour faces:3 tone=0.8");
        Assert.True(refused.Failed);
        Assert.Contains("None of the steps is done (keep=on keeps the 1 before it)", refused.Text);
        var said = Edit("kept", "+keep=on", "+save=true", "colour faces:0 tone=0.9", "colour blue tone=0.1", "colour faces:3 tone=0.8");
        Assert.False(said.Failed, said.Text);
        Assert.StartsWith("! step 2 failed: `colour blue tone=0.1`", said.Text);
        Assert.Contains("! nor done, after it: `colour faces:3 tone=0.8`", said.Text);
        Assert.Contains("not saved", said.Text);
        float Tone(int f) => Now("kept").Faces.ElementAt(f).Tone;
        Assert.Equal(0.9f, Tone(0), 3);
        Assert.NotEqual(0.8f, Tone(3), 3);
        // It is one call: what was done goes with one undo.
        Edit("kept", "+undo=1");
        Assert.NotEqual(0.9f, Tone(0), 3);
        Assert.True(Edit("kept", "+keep=on", "colour blue tone=0.1", "colour faces:3 tone=0.8").Failed);
    }

    [Fact]
    public void Keep_does_the_other_meshes()
    {
        Row("keep_a");
        Row("keep_b");
        Edit("keep_a", "colour all gradient=green");
        Assert.True(Edit("keep_a,keep_b", "colour red tone=0.9").Failed);
        var said = Edit("keep_a,keep_b", "+keep=on", "colour red tone=0.9");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("keep_a: step 1: `colour red tone=0.9`", said.Text);
        Assert.Equal(0.9f, Now("keep_b").Faces.First().Tone, 3);
    }

    [Fact]
    public void Keep_carries_what_was_done_and_no_more()
    {
        Row("calm");
        Row("glad");
        var said = game.Call("edit", ["calm", "picture=0", "also=glad", "keep=on", "do=colour faces:0 tone=0.9", "do=colour blue tone=0.1", "do=colour faces:3 tone=0.8"]);
        Assert.False(said.Failed, said.Text);
        Assert.Equal((0.9f, Now("calm").Faces.ElementAt(3).Tone), (Now("glad").Faces.First().Tone, Now("glad").Faces.ElementAt(3).Tone));
    }
}
