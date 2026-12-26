//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What one is told and shown of a place: its name in words, the face there, numbers and open edges.
//

using System.Numerics;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class SeeTests(TestGame game) : IClassFixture<TestGame>
{
    private static MeshFile Parsed(string text) => MeshFile.Parse(text, "x.mesh");
    private static int[] At(MeshFile mesh, Func<Vector3, bool> of) => [.. Enumerable.Range(0, mesh.Vertices.Count).Where(v => of(mesh.Vertices[v]))];

    [Fact]
    public void A_place_is_named_as_one_would_say_it()
    {
        var box = Parsed(TestGame.Box());
        Assert.Equal("body, upper front left", Where.Of(box, At(box, p => p == new Vector3(0.5f, 2f, 0.5f))));
        Assert.Equal("body, lower", Where.Of(box, At(box, p => p.Y == 0f)));
        Assert.Equal("nearly all of it", Where.Of(box, At(box, _ => true)));
        var figure = Parsed(TestGame.Rigged());
        Assert.Equal("head, upper back", Where.Of(figure, At(figure, p => p is { Y: 1.5f, Z: < 0f })));
        Assert.Equal(["left ear", "right forearm", "left index finger", "chest", "left thigh", "right hand", "axle"],
            new[] { "LeftEar1", "mixamorig:RightForeArm", "LeftHandIndex2", "Spine2", "LeftUpLeg", "hand_r", "axle" }.Select(Where.Said));
    }

    [Fact]
    public void Open_edges_go_round_in_the_order_of_their_faces()
    {
        Assert.Empty(Rim.Of(Parsed(TestGame.Box())));
        // Two pieces that touch at one corner of their openings are two rims.
        var mesh = Parsed("version 1\npalette paint\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n    v 2 1 0\n    v 2 2 0\n}\nfaces {\n    f 0 1 2 3 gradient=red\n    f 2 4 5 gradient=red\n}\n");
        var rims = Rim.Of(mesh);
        Assert.Equal(["2 4 5", "3 0 1 2"], rims.Select(r => Turned(r.Vertices, r.Vertices.Contains(4) ? 2 : 3)).Order());
        Assert.All(rims, r => Assert.True(r.Closed && r.Faces.Length == r.Vertices.Length));

        static string Turned(int[] line, int first) => string.Join(' ', Enumerable.Range(0, line.Length).Select(i => line[(Array.IndexOf(line, first) + i) % line.Length]));
    }

    [Fact]
    public void The_face_at_a_spot_is_the_one_it_lies_on_and_not_the_nearest_middle()
    {
        // Beside a face of 1 x 2 m, its middle far off, a small one near the spot.
        var name = "spotted";
        game.Write($"assets/{name}.mesh", TestGame.Box());
        game.Call("edit", name, "picture=0", "do=cut facing:left across=y at=1.9");
        var mesh = game.Studio.Model(name, game.Root).Source;
        var faces = mesh.Faces.ToArray();
        var (face, far) = Choice.Nearest(mesh, faces, new Vector3(0.4f, 1.8f, 0.51f));
        Assert.Equal(0, face);
        Assert.Equal(0.01f, far, 4);
        Assert.True(new Choice(mesh, "near:0.4,1.8,0.5").Faces[0]);
        Assert.Equal(new Choice(mesh, "near:0.4,1.8,0.5,0.05").Faces, new Choice(mesh, "0.4,1.8,0.5,0.05").Faces);
        Assert.Equal(1, new Choice(mesh, "near:0.3,1.8,0.5,0.03").Count);               // no middle is within 3 cm
        Assert.Throws<NoneException>(() => new Choice(mesh, "near:0.3,1.8,0.6,0.03"));
        Assert.Equal(1, new Choice(mesh, "patch:0.4,1.9,0.5 red").Count);
    }

    [Fact]
    public void An_edit_says_where_the_vertices_are_that_it_took()
    {
        game.Write("assets/told.mesh", TestGame.Box());
        var text = game.Call("edit", "told", "picture=0", "do=move points vertices:2 by=0.1,0,0").Text;
        Assert.Contains("body, upper front left, round 0.5,2,0.5", text);
        Assert.Contains("last is faces:", game.Call("edit", "told", "picture=0", "do=extrude facing:up by=0.1").Text);
    }

    [PictureFact]
    public void Numbers_are_on_the_picture_and_in_words()
    {
        game.Write("assets/numbered.mesh", TestGame.Box());
        Assert.Contains("of which?", game.Call("look", "numbered", "numbers=true").Text);
        var answer = game.Call("look", "numbered", "close=facing:front", "numbers=true", "view=front", "size=600");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("no open edge there", answer.Text);
        Assert.Contains("2 0.5,2,0.5", answer.Text);
        Assert.Contains("0 (0 1 2 3, red 0.5)", answer.Text);
        using (var image = Image.Load<Rgba32>(answer.Pictures[0]))
        {
            static bool Yellow(Rgba32 p) => p is { R: 255, G: 222, B: 90 };
            var count = 0;
            for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++) if (Yellow(image[x, y])) count++;
            Assert.InRange(count, 100, 600);                // one face's label
        }
        game.Call("edit", "numbered", "picture=0", "do=delete facing:up");
        answer = game.Call("look", "numbered", "what=0.2,1,0.5", "numbers=vertices");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("0.2,1,0.5: body, ", answer.Text);
        Assert.Contains("face 0, 0 mm off", answer.Text);
        Assert.Contains("open edge, goes round, 4 vertices in order:", answer.Text);
        Assert.DoesNotContain("faces: ", answer.Text);
    }
}
