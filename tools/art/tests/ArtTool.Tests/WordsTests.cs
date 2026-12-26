//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What needs no engine: naming faces, reading a call, saying what changed, laying out a sheet.
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class WordsTests
{
    private static MeshFile Mesh(string text) => MeshFile.Parse(text, "test.mesh");

    [Theory]
    [InlineData("all", 6)]
    [InlineData("body", 6)]
    [InlineData("part:body", 6)]
    [InlineData("red", 1)]
    [InlineData("gradient:gr*", 5)]
    [InlineData("facing:up", 1)]
    [InlineData("green x>0.1", 1)]
    [InlineData("near:0,1,0.5", 1)]
    [InlineData("near:0,1,0,0.6", 4)]
    [InlineData("box:-1,1.5,-1,1,3,1", 1)]
    [InlineData("faces:0,2-3", 3)]
    public void Faces_are_chosen_by_words(string words, int count) => Assert.Equal(count, new Choice(Mesh(TestGame.Box()), words).Count);

    [Fact]
    public void A_bone_is_the_faces_that_go_with_it_and_a_wrong_name_says_what_there_is()
    {
        var mesh = Mesh(TestGame.Rigged());
        Assert.Equal(6, new Choice(mesh, "Head").Count);
        Assert.Equal(12, new Choice(mesh, "bone:Hips").Count);
        Assert.Contains("Head", Assert.Throws<ArtException>(() => new Choice(mesh, "Tail")).Message);
        Assert.Throws<NoneException>(() => new Choice(mesh, "Head y<0.5"));
    }

    [Fact]
    public void Words_of_the_command_line_become_a_calls_entries()
    {
        var call = Calls.Find("look");
        var args = Args.FromWords(call, ["a", "b,c", "view=front,back", "--clay", "close=x>0.1"]);
        Assert.Equal(["a", "b", "c"], new Args(args, "").List("mesh"));
        Assert.Equal(["front", "back"], new Args(args, "").List("view"));
        Assert.True(new Args(args, "").Flag("clay"));
        Assert.Equal("x>0.1", new Args(args, "").Text("close"));
        Assert.Throws<ArtException>(() => Args.FromWords(call, ["a", "colour=1"]));
        Assert.Throws<ArtException>(() => Args.Check(call, new JsonObject { ["mesh"] = "a", ["colour"] = 1 }));
        Assert.Throws<ArtException>(() => Args.Check(Calls.Find("compare"), []));
    }

    [Fact]
    public void Nothing_changed_is_no_difference() => Assert.False(new Difference(Mesh(TestGame.Box()), Mesh(TestGame.Box())).Any);

    [Fact]
    public void What_changed_is_said_and_its_faces_are_known()
    {
        var before = Mesh(TestGame.Box());
        var taller = new Difference(before, Mesh(TestGame.Box(height: 2.5f)));
        Assert.Contains(taller.Lines, l => l.StartsWith("4 of 8 vertices moved, the furthest 50 cm", StringComparison.Ordinal));
        Assert.Contains(taller.Lines, l => l.StartsWith("size", StringComparison.Ordinal));
        Assert.Equal(5, taller.Changed.Count(c => c));      // all but the bottom

        var painted = new Difference(before, Mesh(TestGame.Box(front: "green")));
        Assert.Equal("1 faces recoloured: 1 red -> green", Assert.Single(painted.Lines));
        Assert.True(painted.Changed[0]);
        Assert.False(painted.Shape);

        Assert.Contains("1 faces turned round", new Difference(before, Mesh(TestGame.Box(turned: 3))).Lines);

        var round = new Difference(before, Mesh(TestGame.Box(more: "smooth_angle 180\n")));
        Assert.Contains("6 faces that kept their shape and colour take the light otherwise", round.Lines);
        Assert.Contains("smooth_angle 30 -> 180", round.Lines);
        Assert.Contains("islands of shading 6 -> 1", round.Lines);
        Assert.False(round.Shape);
    }

    // Another program writes a file in an order of its own.
    [Fact]
    public void A_mesh_in_another_order_is_the_same()
    {
        static MeshFile Turned(MeshFile mesh)
        {
            int[] to = [5, 2, 7, 0, 3, 6, 1, 4];                // where each vertex goes
            Vector3[] were = [.. mesh.Vertices];
            for (var v = 0; v < to.Length; v++) mesh.Vertices[to[v]] = were[v];
            foreach (var face in mesh.Faces) for (var k = 0; k < face.Vertices.Length; k++) face.Vertices[k] = to[face.Vertices[k]];
            mesh.Groups[0].Faces.Reverse();
            return mesh;
        }
        var before = Mesh(TestGame.Box());
        var same = new Difference(before, Turned(Mesh(TestGame.Box())));
        Assert.Contains("another order", Assert.Single(same.Lines));
        Assert.DoesNotContain(true, same.Changed);
        Assert.False(same.Shape);

        // What did change is still found.
        var painted = new Difference(before, Turned(Mesh(TestGame.Box(front: "green"))));
        Assert.Contains("1 faces recoloured: 1 red -> green", painted.Lines);
        var moved = new Difference(before, Turned(Mesh(TestGame.Box().Replace("v 0.5 2 0.5", "v 0.5 2.1 0.5"))));
        Assert.Contains(moved.Lines, l => l.StartsWith("1 of 8 vertices moved, the furthest 10 cm", StringComparison.Ordinal));
        Assert.DoesNotContain(moved.Lines, l => l.Contains(" gone"));
        Assert.Equal(3, moved.Changed.Count(c => c));
    }

    // A generator run twice: every vertex a little elsewhere, all in another order, the faces from other corners.
    [Fact]
    public void A_mesh_made_anew_is_told_by_its_faces()
    {
        const int Boxes = 40;
        static MeshFile Made(int seed, Action<List<(Vector3[] Corners, string Gradient, string Bone)>>? change = null)
        {
            var box = Mesh(TestGame.Box());
            var random = new Random(seed);
            var faces = new List<(Vector3[], string, string)>();
            for (var b = 0; b < Boxes; b++)
                foreach (var face in box.Faces) faces.Add(([.. face.Vertices.Select(v => box.Vertices[v] * 0.02f + new Vector3(b * 0.03f, 0f, 0f))], face.Gradient, b < Boxes / 2 ? "left" : "right"));
            change?.Invoke(faces);
            if (seed != 0) faces = [.. faces.OrderBy(_ => random.Next())];
            var (vertices, drawn) = (new System.Text.StringBuilder(), new System.Text.StringBuilder());
            var at = 0;
            foreach (var (corners, gradient, bone) in faces)
            {
                float Off() => seed == 0 ? 0f : random.Next(-4, 5) * 0.0001f;
                foreach (var p in corners) vertices.Append(FormattableString.Invariant($"    v {p.X + Off()} {p.Y + Off()} {p.Z + Off()} {{ w {bone} 1 }}\n"));
                var start = random.Next(corners.Length);
                drawn.Append($"    f {string.Join(' ', Enumerable.Range(0, corners.Length).Select(k => at + (start + k) % corners.Length))} gradient={gradient} tone=0.4\n");
                at += corners.Length;
            }
            return Mesh($"version 1\npalette paint\nbones {{\n    bone left {{ head 0 0 0; length 1 }}\n    bone right {{ head 1 0 0; length 1 }}\n}}\nvertices {{\n{vertices}}}\nfaces part=body {{\n{drawn}}}\n");
        }
        var before = Made(0);
        var same = new Difference(before, Made(1));
        Assert.StartsWith("made anew: 240 of 240 faces are the same within 1 mm, the furthest corner 0.", same.Lines[0]);
        Assert.Empty(same.Left);
        Assert.False(same.Shape);
        Assert.DoesNotContain(same.Lines, l => l.Contains("moved") || l.Contains("faces 2") || l.Contains("weighted") || l.Contains("recoloured"));

        var other = new Difference(before, Made(2, faces =>
        {
            faces[13] = (faces[13].Corners, "red", faces[13].Bone);                                                     // another colour
            faces[200] = ([.. faces[200].Corners.Select(p => p + new Vector3(0f, 0f, 0.005f))], faces[200].Gradient, faces[200].Bone);     // 5 mm further
            faces.RemoveAt(0);
        }));
        Assert.StartsWith("made anew: 238 of 239 faces", other.Lines[0]);
        Assert.Contains("faces 240 -> 239: 1 new, 2 gone", other.Lines);
        Assert.Contains("1 faces recoloured: 1 green -> red", other.Lines);
        Assert.Equal(2, other.Changed.Count(c => c));
        Assert.Equal(3, other.Left.Count);
        Assert.Contains(other.Left, l => l.StartsWith("only before: left, red 0.4, 4 corners round 0,0.02,0.01, 8 cm2", StringComparison.Ordinal));
        Assert.Contains(other.Left, l => l.StartsWith("only before: right, green 0.4, 4 corners round ", StringComparison.Ordinal));
        Assert.Contains(other.Left, l => l.StartsWith("only now: right, green 0.4, 4 corners round ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_camera_has_everything_in_its_picture()
    {
        Vector3[] points = [new(-1, 0, 2), new(3, 0.2f, -1), new(0, 5, 0), new(0.5f, 1, 0.3f)];
        foreach (var view in View.Named)
        {
            var aspect = 0f;
            var camera = Viewpoint.Fit(points, view, 30f, ref aspect);
            camera.Axes(out var right, out var up);
            var tan = MathF.Tan(Viewpoint.FieldOfView * 0.5f);
            foreach (var p in points)
            {
                var at = p - camera.Target;
                var depth = camera.Distance - Vector3.Dot(at, camera.ToEye);
                Assert.True(depth > 0, view.Name);
                Assert.True(MathF.Abs(Vector3.Dot(at, up)) <= depth * tan * 1.001f, view.Name);
                Assert.True(MathF.Abs(Vector3.Dot(at, right)) <= depth * tan * aspect * 1.001f, view.Name);
            }
        }
        Assert.Equal((40f, -10f), (View.Parse("40,-10").Yaw, View.Parse("40,-10").Pitch));
        Assert.Throws<ArtException>(() => View.Parse("sideways"));
    }

    [Fact]
    public void A_sheet_stays_small_enough_to_be_seen_whole()
    {
        var many = Enumerable.Repeat(0.5f, 17).ToArray();
        var rows = Sheet.Flow(many, 620);
        Assert.Equal(17, rows.Sum(r => r.Count));
        var height = Sheet.CellHeight([.. rows.Select(r => (IReadOnlyList<float>)[.. r.Select(i => many[i])])], 620);
        Assert.InRange(rows.Count * height, 1, Sheet.Side);
        Assert.All(rows, r => Assert.InRange(r.Count * height * 0.5f, 1, Sheet.Side));
        Assert.True(height > 200);
    }

    [Fact]
    public void Steps_keep_their_commas_however_they_are_given()
    {
        string[] steps = ["move lid by=0,0.1,0", "flip lid"];
        Assert.Equal(steps, new Args(new JsonObject { ["do"] = new JsonArray(steps[0], steps[1]) }, "").Lines("do"));
        Assert.Equal(steps, new Args(new JsonObject { ["do"] = $"{steps[0]}; {steps[1]}" }, "").Lines("do"));
        Assert.Equal(steps, new Args(Args.FromWords(Calls.Find("edit"), ["box", $"do={steps[0]}", $"do={steps[1]}"]), "").Lines("do"));
    }

    [Fact]
    public void An_mcp_client_gets_every_call_with_its_entries()
    {
        var output = new StringWriter { NewLine = "\n" };
        Mcp.Serve(new StringReader("""
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}
            {"jsonrpc":"2.0","method":"notifications/initialized"}
            {"jsonrpc":"2.0","id":"b","method":"tools/list"}
            {"jsonrpc":"2.0","id":3,"method":"no/such"}
            """), output, "", "");
        var answers = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToArray();
        Assert.Equal(3, answers.Length);
        Assert.Equal("2025-06-18", (string?)answers[0]["result"]!["protocolVersion"]);
        var tools = answers[1]["result"]!["tools"]!.AsArray();
        Assert.Equal(Calls.All.Select(c => c.Name), tools.Select(t => (string)t!["name"]!));
        Assert.Equal("array", (string?)tools.First(t => (string?)t!["name"] == "edit")!["inputSchema"]!["properties"]!["do"]!["type"]);
        Assert.NotNull(answers[2]["error"]);
    }

    // While the tool builds itself, whoever reads on gets the next line whole.
    [Fact]
    public void An_mcp_client_is_greeted_with_one_line_taken()
    {
        var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2024-11-05\"}}\r\nnext\n"));
        var output = new MemoryStream();
        Mcp.Greet(input, output);
        var answer = JsonNode.Parse(output.ToArray())!;
        Assert.Equal(("2024-11-05", 0), ((string?)answer["result"]!["protocolVersion"], (int?)answer["id"]));
        Assert.Equal("next", new StreamReader(input).ReadLine());
    }

    [Fact]
    public void Every_call_is_in_the_guide()
    {
        var guide = string.Join('\n', Guide.Parts.Select(p => p.Text));
        foreach (var call in Calls.All.Where(c => c.Name != "guide")) Assert.True(guide.Contains($"`{call.Name} ") || guide.Contains($"`{call.Name}`"), call.Name);
    }
}
