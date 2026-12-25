//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Triangles to quads as an agent asks for it: the step, what it answers, the hint of `check` and the edges on
//  the picture. What becomes a quad and what doesn't is MeshQuadsTests'.
//

using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class QuadTests(TestGame game) : IClassFixture<TestGame>
{
    // A sheet bent along x, six by six squares of two triangles each, the first `red` columns of them red.
    private string Sheet(string name, int red = 0)
    {
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        for (var y = 0; y <= 6; y++)
            for (var x = 0; x <= 6; x++) text.Append(FormattableString.Invariant($"    v {x * 0.1f} {y * 0.1f} {-x * x * 0.004f}\n"));
        text.Append("}\nfaces part=sheet {\n");
        for (var y = 0; y < 6; y++)
            for (var x = 0; x < 6; x++)
            {
                var (v, color) = (y * 7 + x, x < red ? "red" : "green");
                text.Append($"    f {v} {v + 1} {v + 8} gradient={color}\n    f {v} {v + 8} {v + 7} gradient={color}\n");
            }
        game.Write($"assets/{name}.mesh", text.Append("}\n").ToString());
        return name;
    }

    private MeshFile Source(string name) => game.Studio.Model(name, game.Root).Source;

    [Fact]
    public void The_step_makes_rows_and_says_what_it_left()
    {
        var name = Sheet("rows", red: 2);
        var answer = game.Call("edit", name, "picture=0", "do=quads all rows=keep");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("72 triangles are 36 quads", answer.Text);
        Assert.Contains("longest rows 0 -> 6/6/6", answer.Text);
        Assert.Equal(36, Source(name).Faces.Count(f => f.Vertices.Length == 4));
        // Again there is nothing to do, and that is said, not done.
        Assert.True(game.Call("edit", name, "picture=0", "do=quads all").Failed);
        // Edges nothing needs go only between quads made at once, unless all are meant.
        answer = game.Call("edit", name, "picture=0", "do=quads all rows=all");
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal(6, Source(name).FaceCount);
        game.Call("edit", name, "undo=all", "picture=0");
        answer = game.Call("edit", name, "picture=0", "do=quads red; colour last tone=0.9");
        Assert.False(answer.Failed, answer.Text);
        // Its edges end at points that the green triangles beside it need.
        Assert.Equal((12, 48), (Source(name).Faces.Count(f => f.Tone == 0.9f && f.Vertices.Length == 4), Source(name).Faces.Count(f => f.Vertices.Length == 3)));
        Assert.True(game.Call("edit", name, "picture=0", "do=quads all flat=1").Failed);
    }

    [Fact]
    public void Check_hints_at_triangles_that_could_be_quads_and_calls_it_no_fault()
    {
        var name = Sheet("hinted");
        game.Call("edit", name, "picture=0", "do=thicken all by=0.02");
        var before = game.Call("check", name);
        Assert.Contains("could be quads", before.Text);
        Assert.Contains($"edit {name} do=\"quads all\"", before.Text);
        Assert.Equal(0, before.Code);
        game.Call("edit", name, "picture=0", "do=quads all");
        Assert.DoesNotContain("could be quads", game.Call("check", name).Text);
        Assert.DoesNotContain("could be quads", game.Call("check", "box").Text);
    }

    [Fact]
    public void Thin_takes_rows_out_of_what_is_named_and_never_of_everything()
    {
        var name = Sheet("thinned", red: 2);
        game.Call("edit", name, "picture=0", "do=quads all rows=keep");
        Assert.Contains("thin all keep=joints", game.Call("edit", name, "picture=0", "do=thin all").Text);
        var answer = game.Call("edit", name, "do=thin part:sheet border=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("36 faces are 6", answer.Text);
        Assert.Contains("mm at rest", answer.Text);
        Assert.Equal(6, Source(name).FaceCount);
        Assert.All(Source(name).Faces, f => Assert.Equal(4, f.Vertices.Length));
        // Kept at its border, two columns wide, there is nothing to gather: refused, with what would do it.
        game.Call("edit", name, "undo=1", "picture=0");
        answer = game.Call("edit", name, "picture=0", "do=thin red");
        Assert.True(answer.Failed);
        Assert.Contains("border=on", answer.Text);
        Assert.DoesNotContain("thin", game.Call("check", name).Text.Replace(name, ""));
    }

    // A limb of three bones, eight round and twelve rows long, bent at two rows of its corners.
    [Fact]
    public void Thin_of_the_whole_body_leaves_the_rows_where_a_joint_bends()
    {
        const int Round = 8, Rows = 12;
        var text = new StringBuilder("version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 0.4 }\n    bone mid parent=root { head 0 0.4 0; length 0.4 }\n    bone tip parent=mid { head 0 0.8 0; length 0.4 }\n}\nvertices {\n");
        for (var y = 0; y <= Rows; y++)
            for (var i = 0; i < Round; i++)
                text.Append(FormattableString.Invariant($"    v {MathF.Cos(i * MathF.Tau / Round) * 0.1f} {y * 0.1f} {MathF.Sin(i * MathF.Tau / Round) * 0.1f} {(y == 4 ? "{ w root 0.5; w mid 0.5 }" : y == 8 ? "{ w mid 0.5; w tip 0.5 }" : $"{{ w {(y < 4 ? "root" : y < 8 ? "mid" : "tip")} 1 }}")}\n"));
        text.Append("}\nfaces part=limb {\n");
        for (var y = 0; y < Rows; y++)
            for (var i = 0; i < Round; i++) text.Append($"    f {y * Round + i} {(y + 1) * Round + i} {(y + 1) * Round + (i + 1) % Round} {y * Round + (i + 1) % Round} gradient=red\n");
        game.Write("assets/limb.mesh", text.Append("}\n").ToString());
        var answer = game.Call("edit", "limb", "picture=0", "do=thin all keep=joints");
        Assert.False(answer.Failed, answer.Text);
        // The joint's own rows and one on each side; the rings between them go, and the way along stays, for it makes it round.
        Assert.Equal([0f, 0.3f, 0.4f, 0.5f, 0.7f, 0.8f, 0.9f, 1.2f], Source("limb").Vertices.Select(v => MathF.Round(v.Y, 3)).Distinct().Order());
        Assert.Equal(Round * 7, Source("limb").FaceCount);
        Assert.Contains("keep=joints", game.Call("edit", "limb", "picture=0", "do=thin all keep=hands").Text);
    }

    // Left a flat part of 36 faces that one would do for, right one whose every row is its shape.
    [PictureFact]
    public void Density_colours_what_moves_nothing_and_lists_it()
    {
        var text = new StringBuilder("version 1\npalette paint\nvertices {\n");
        for (var part = 0; part < 2; part++)
            for (var y = 0; y <= 6; y++)
                for (var x = 0; x <= 6; x++) text.Append(FormattableString.Invariant($"    v {part + x * 0.1f} {y * 0.1f} {(part == 0 ? 0f : (x % 2 + y % 2) * 0.05f)}\n"));
        text.Append("}\n");
        for (var part = 0; part < 2; part++)
        {
            text.Append($"faces part=p{part} {{\n");
            for (var y = 0; y < 6; y++)
                for (var x = 0; x < 6; x++) { var v = part * 49 + y * 7 + x; text.Append($"    f {v} {v + 1} {v + 8} {v + 7} gradient=red plane={(part == 0 ? "flat" : "rough")}\n"); }
            text.Append("}\n");
        }
        game.Write("assets/idle.mesh", text.ToString());
        var answer = game.Call("look", "idle", "density=idle", "view=front", "size=400");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("density: 35 of 72 faces", answer.Text);
        Assert.Contains("flat, faces:0-35: 35 of 36, 97 %", answer.Text);
        Assert.DoesNotContain("rough, faces", answer.Text);
        using var image = Image.Load<Rgba32>(answer.Pictures[0]);
        var magenta = 0;
        for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++) if (image[x, y] is var p && p.R > p.G + 60 && p.B > p.G + 60) magenta++;
        Assert.True(magenta > 5000, $"{magenta} magenta");
        Assert.True(game.Call("look", "idle", "density=all").Failed);
        // Two colourings at once are refused, whichever is asked first.
        Assert.Contains("does not go with", game.Call("look", "idle", "density=idle", "weights=Hips").Text);
    }

    // What it holds is drawn with it, and has faces of its own behind the mesh's.
    [PictureFact]
    public void Thin_shows_the_place_of_one_that_holds_something()
    {
        var name = Sheet("holder", red: 2);
        var file = Path.Combine(game.Root, "assets", name + ".mesh");
        File.WriteAllText(file, File.ReadAllText(file).Replace("vertices {", "bones {\n    bone root { head 0 0 0; length 1 }\n}\nprops {\n    prop held \"heldbox.mesh\" bone=root\n}\nvertices {"));
        game.Write("assets/heldbox.mesh", File.ReadAllText(game.Studio.Game.Mesh("box", game.Root)));
        game.Call("edit", name, "picture=0", "do=quads all rows=keep");
        var answer = game.Call("edit", name, "do=thin part:sheet border=on");
        Assert.False(answer.Failed, answer.Text);
        Assert.Single(answer.Pictures);
    }

    [PictureFact]
    public void Edges_are_on_the_picture_and_triangles_tinted()
    {
        var name = Sheet("wired");
        var three = Seen(game.Call("look", name, "edges=true", "view=front", "size=600"), "0 quads, 72 triangles");
        game.Call("edit", name, "picture=0", "do=quads all rows=keep");
        var four = Seen(game.Call("look", name, "edges=true", "view=front", "size=600"), "36 quads, 0 triangles; longest rows of quads 6, 6, 6");
        var bare = Seen(game.Call("look", name, "view=front", "size=600"), "36 faces");
        Assert.True(three.Tinted > 20000 && four.Tinted == 0 && bare.Tinted == 0, $"{three.Tinted} {four.Tinted} {bare.Tinted} tinted");
        // The diagonals are gone, the squares' edges are there.
        Assert.True(three.Dark > four.Dark + 800 && four.Dark > bare.Dark + 3000, $"{three.Dark} {four.Dark} {bare.Dark} dark");
        // An edit of quads shows them by itself.
        Sheet("wired2");
        Assert.True(Seen(game.Call("edit", "wired2", "do=quads all"), "quads").Tinted > 5000);

        static (int Tinted, int Dark) Seen(Answer answer, string says)
        {
            Assert.False(answer.Failed, answer.Text);
            Assert.Contains(says, answer.Text);
            using var image = Image.Load<Rgba32>(answer.Pictures[0]);
            var (tinted, dark) = (0, 0);
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    var p = image[x, y];
                    if (p.G > 20 && p.R > p.B + 60 && p.R > 90) tinted++;
                    if (p.G < 70 && p.R < 60 && p.B < 60) dark++;
                }
            return (tinted, dark);
        }
    }
}
