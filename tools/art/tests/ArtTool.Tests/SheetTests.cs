//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look sheet=: a doll of boxes against sheets painted from the boxes' own numbers, not by the tool: what is off is
//  named, in the right place and size; where the views lie, by art.cfg and guessed; what is the painter's doing.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Xunit;

namespace ArtTool.Tests;

public sealed class SheetTests(TestGame game) : IClassFixture<TestGame>
{
    // Turn: degrees about its upper middle, seen from the front, for a limb that hangs otherwise.
    private sealed record Block(string Bone, Vector3 Min, Vector3 Max, string Gradient, float Turn = 0f);

    private static List<Block> Doll()
    {
        var all = new List<Block>
        {
            new("Spine", new(-0.25f, 0.9f, -0.12f), new(0.25f, 1.5f, 0.12f), "red"), new("Head", new(-0.12f, 1.5f, -0.12f), new(0.12f, 1.8f, 0.14f), "green"),
            new("Head", new(-0.04f, 1.6f, 0.14f), new(0.04f, 1.64f, 0.18f), "green"),       // a nose: her front from the side
        };
        foreach (var (side, s) in new[] { ("Left", 1f), ("Right", -1f) })
        {
            void Add(string bone, float x0, float x1, float y0, float y1, float z0, float z1, string gradient) => all.Add(new(bone, new(MathF.Min(x0 * s, x1 * s), y0, z0), new(MathF.Max(x0 * s, x1 * s), y1, z1), gradient));
            Add(side + "UpLeg", 0.06f, 0.22f, 0f, 0.9f, -0.08f, 0.08f, "green");
            Add(side + "Arm", 0.30f, 0.40f, 0.9f, 1.45f, -0.05f, 0.05f, "green");
            Add("Head", 0.12f, 0.17f, 1.64f, 1.70f, -0.02f, 0.02f, "green");                 // an ear
            Add("Head", 0.03f, 0.09f, 1.72f, 1.735f, 0.14f, 0.142f, "red");                 // a brow
        }
        return all;
    }

    private const int Thigh = 3, Arm = 4, Ear = 5, Brow = 6;        // her left ones

    private static string Mesh(List<Block> blocks)
    {
        var text = new StringBuilder("version 1\npalette paint\nbones {\n    bone Spine { head 0 0.9 0; length 0.6 }\n    bone Head parent=Spine { head 0 1.5 0; length 0.3 }\n");
        foreach (var (side, x) in new[] { ("Left", 1), ("Right", -1) }) text.Append(FormattableString.Invariant($"    bone {side}UpLeg parent=Spine {{ head {x * 0.14} 0.9 0; length 0.9 }}\n    bone {side}Arm parent=Spine {{ head {x * 0.35} 1.45 0; length 0.5 }}\n"));
        text.Append("}\nvertices {\n");
        foreach (var b in blocks)
            foreach (var z in new[] { b.Max.Z, b.Min.Z })
                foreach (var (x, y) in new[] { (b.Min.X, b.Min.Y), (b.Max.X, b.Min.Y), (b.Max.X, b.Max.Y), (b.Min.X, b.Max.Y) })
                    text.Append(FormattableString.Invariant($"    v {x} {y} {z} {{ w {b.Bone} 1 }}\n"));
        text.Append("}\nfaces {\n");
        int[][] sides = [[0, 1, 2, 3], [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7], [1, 5, 6, 2], [4, 0, 3, 7]];
        for (var b = 0; b < blocks.Count; b++) foreach (var side in sides) text.Append($"    f {string.Join(' ', side.Select(v => v + b * 8))} gradient={blocks[b].Gradient}\n");
        return text.Append("}\n").ToString();
    }

    private const int Wide = 1000, High = 640, Px = 300, Floor = 600;
    private static readonly (string Name, float Middle)[] Views = [("front", 200f), ("left", 500f), ("back", 800f)];
    private const string Placed = "[sheet]\nsize = 1000x640\npixels = 300\nfloor = 600\nfront = 200\nleft = 500\nback = 800\n";

    // Painted at four times the size, boxed down.
    private static void Paint(string path, List<Block> blocks, float leftSize = 1f, int views = 3)
    {
        const int Finer = 4;
        var big = new Rgba32[Wide * Finer * High * Finer];
        Array.Fill(big, new Rgba32(226, 226, 232));
        foreach (var (name, middle) in Views.Take(views))
        {
            var size = Px * Finer * (name == "left" ? leftSize : 1f);
            (float A0, float A1, float Near) Across(Block b) => name switch { "front" => (b.Min.X, b.Max.X, b.Max.Z), "back" => (-b.Max.X, -b.Min.X, -b.Min.Z), _ => (-b.Max.Z, -b.Min.Z, b.Max.X) };
            foreach (var b in blocks.OrderBy(b => Across(b).Near))
            {
                var (x0, x1, _) = Across(b);
                var about = new Vector2((x0 + x1) * 0.5f, b.Max.Y);
                var (sin, cos) = MathF.SinCos(name == "left" ? 0f : (name == "back" ? -b.Turn : b.Turn) * MathF.PI / 180f);
                var ink = b.Gradient == "red" ? new Rgba32(160, 16, 16) : new Rgba32(16, 160, 16);
                var reach = b.Turn == 0f ? 0f : 0.3f;
                for (var y = (int)(Floor * Finer - (b.Max.Y + reach) * size); y <= Floor * Finer - (b.Min.Y - reach) * size; y++)
                    for (var x = (int)(middle * Finer + (x0 - reach) * size); x <= middle * Finer + (x1 + reach) * size; x++)
                    {
                        var p = new Vector2((x + 0.5f - middle * Finer) / size, (Floor * Finer - y - 0.5f) / size) - about;
                        p = about + new Vector2(p.X * cos + p.Y * sin, p.Y * cos - p.X * sin);
                        if (p.X >= x0 && p.X <= x1 && p.Y >= b.Min.Y && p.Y <= b.Max.Y) big[y * Wide * Finer + x] = ink;
                    }
            }
        }
        using var image = new Image<Rgba32>(Wide, High);
        for (var y = 0; y < High; y++)
            for (var x = 0; x < Wide; x++)
            {
                int r = 0, g = 0, b = 0;
                for (var j = 0; j < Finer; j++) for (var i = 0; i < Finer; i++) { var p = big[(y * Finer + j) * Wide * Finer + x * Finer + i]; (r, g, b) = (r + p.R, g + p.G, b + p.B); }
                image[x, y] = new Rgba32((byte)(r / 16), (byte)(g / 16), (byte)(b / 16));
            }
        image.SaveAsPng(path);
    }

    private SheetLook.Judged Judge(string name, List<Block> mesh, List<Block> sheet, string art = Placed, float leftSize = 1f, int views = 3, params string[] more)
    {
        game.Write("art.cfg", art);
        game.Write($"assets/{name}.mesh", Mesh(mesh));
        Paint(Path.Combine(game.Root, name + ".png"), sheet, leftSize, views);
        var args = new Args(Args.FromWords(Look.Call, [name, $"sheet={name}.png", .. more]), game.Root);
        return SheetLook.Judge(game.Studio, game.Studio.Model(name, game.Root), args, name);
    }

    private static List<Block> With(int which, Func<Block, Block> change) { var doll = Doll(); doll[which] = change(doll[which]); return doll; }

    [Fact]
    public void On_a_sheet_of_itself_nothing_is_off()
    {
        var judged = Judge("alike", Doll(), Doll(), more: "least=2");
        Assert.True(judged.Unlike.All.Count == 0, judged.Text);
        Assert.Contains("nothing is off by 2 mm", judged.Text);
        Assert.All(judged.Fit.Views, v => Assert.InRange(v.Off, 0f, 0.0008f));
    }

    [Fact]
    public void What_is_off_is_named_with_its_place_and_size()
    {
        var thin = Judge("thin", With(Thigh, b => b with { Max = b.Max - new Vector3(0.02f, 0, 0) }), Doll());
        Assert.True(thin.Unlike.All.Count == 1, thin.Text);
        Assert.StartsWith("left thigh", thin.Unlike.All[0].Place);
        Assert.Contains("outer side", thin.Unlike.All[0].Place);
        Assert.Equal("2.0 cm too thin", thin.Unlike.All[0].What);
        Assert.Equal(2, thin.Unlike.All[0].Seen.Count);             // from ahead and from behind
        Assert.Contains("by=0.02,0,0", thin.Text);

        var brow = Judge("brow", With(Brow, b => b with { Min = b.Min + new Vector3(0, 0.004f, 0), Max = b.Max + new Vector3(0, 0.004f, 0) }), Doll(), more: "close=Head");
        Assert.StartsWith("red, on his left, 1.73 m up", brow.Unlike.All[0].Place);
        Assert.Equal("sits 4 mm too high", brow.Unlike.All[0].What);
        Assert.True(brow.Unlike.All.Count == 1, brow.Text);

        var ear = Judge("ear", With(Ear, b => b with { Min = b.Min - new Vector3(0, 0.02f, 0), Max = b.Max - new Vector3(0, 0.02f, 0) }), Doll());
        Assert.StartsWith("head", ear.Unlike.All[0].Place);
        Assert.Contains("sits 2.0 cm too low", ear.Unlike.All[0].What);
        Assert.True(ear.Unlike.All.Count == 1, ear.Text);
        Assert.True(ear.Unlike.All[0].At.X > 0.1f);
    }

    [Fact]
    public void What_only_one_of_them_has_is_told()
    {
        var bald = Doll();
        bald.RemoveAt(Ear);
        var judged = Judge("bald", bald, Doll());
        Assert.StartsWith("head", judged.Unlike.All[0].Place);
        Assert.True(judged.Unlike.All[0].Size is > 0.04f and < 0.055f, judged.Text);
        Assert.True(judged.Unlike.All[0].At.X > 0f, judged.Text);
        judged = Judge("eared", Doll(), bald);
        Assert.StartsWith("head", judged.Unlike.All[0].Place);
        Assert.InRange(judged.Unlike.All[0].Size, 0.035f, 0.055f);
    }

    // A sheet of the head alone, larger, cut off below: laid where that head is on the whole figure.
    [Fact]
    public void A_head_is_laid_on_the_whole_figure()
    {
        game.Write("art.cfg", "[sheet figure]\nsize = 1000x640\npixels = 300\nfloor = 600\nfront = 200\nleft = 500\nback = 800\n");
        Paint(Path.Combine(game.Root, "figure.png"), Doll());
        // The shoulders of a bust, and 2.5 times the size.
        using (var figure = Image.Load<Rgba32>(Path.Combine(game.Root, "figure.png")))
        using (var bust = new Image<Rgba32>(2080, 400, new Rgba32(226, 226, 232)))
        {
            foreach (var (from, to) in new[] { (65, 10), (365, 700), (665, 1390) })
                bust.Mutate(b => b.DrawImage(figure.Clone(f => f.Crop(new Rectangle(from, 50, 270, 130)).Resize(675, 325)), new Point(to, 30), 1f));
            bust.SaveAsPng(Path.Combine(game.Root, "bust.png"));
        }
        var text = SheetTrace.Run(game.Studio, new Args(Args.FromWords(global::NoZ.Art.Look.Call, ["sheet=bust.png", "whole=figure.png"]), game.Root)).Text;
        float Of(string name) => float.Parse(text.Split('\n').First(l => l.StartsWith($"  {name} = ")).Split('=')[1].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("[sheet bust]", text);
        Assert.InRange(Of("pixels"), 745f, 755f);
        Assert.InRange(Of("floor"), 1398f, 1412f);          // 30 + (600 - 50) * 2.5
        Assert.InRange(Of("front"), 345f, 350f);
        Assert.InRange(Of("left"), 1035f, 1040f);
        Assert.InRange(Of("back"), 1725f, 1730f);

        // With the lines it gave the whole doll is held against it, as far down as it goes.
        game.Write("art.cfg", "[sheet bust]\nsize = 2080x400\npixels = 750\nfloor = 1405\nfront = 347.5\nleft = 1037.5\nback = 1727.5\n");
        SheetLook.Judged Held(string name, List<Block> doll)
        {
            game.Write($"assets/{name}.mesh", Mesh(doll));
            return SheetLook.Judge(game.Studio, game.Studio.Model(name, game.Root), new Args(Args.FromWords(global::NoZ.Art.Look.Call, [name, "sheet=bust.png"]), game.Root), name);
        }
        var held = Held("held", Doll());
        Assert.Contains("the sheet ends 1.4", held.Text);
        Assert.True(held.Unlike.All.All(u => u.Size < 0.004f), held.Text);
        held = Held("heldear", With(Ear, b => b with { Min = b.Min - new Vector3(0, 0.02f, 0), Max = b.Max - new Vector3(0, 0.02f, 0) }));
        Assert.Contains("sits 2.0 cm too low", held.Unlike.All[0].What);

        // A first draft: a head alone, no bones, too narrow, no ears. It is the draft's doing, not the sheet's.
        var draft = Mesh([.. Doll().Where(b => b.Bone == "Head" && b.Max.X - b.Min.X > 0.2f).Select(b => b with { Min = b.Min + new Vector3(0.015f, 0, 0), Max = b.Max - new Vector3(0.015f, 0, 0) })]);
        game.Write("assets/draft.mesh", Unboned(draft));
        held = SheetLook.Judge(game.Studio, game.Studio.Model("draft", game.Root), new Args(Args.FromWords(global::NoZ.Art.Look.Call, ["draft", "sheet=bust.png"]), game.Root), "draft");
        Assert.DoesNotContain("the sheet's doing", held.Text);
        Assert.DoesNotContain("for the sheet (", held.Text);
        Assert.Contains(held.Unlike.All, u => u.What == "1.5 cm too thin");
        Assert.All(held.Unlike.All, u => Assert.False(u.Place.StartsWith(','), u.Place));
    }

    // The block's corners a, b, c, d of its front face by name, as Mesh writes them.
    private static string Named(List<Block> blocks, params (int Block, string Name)[] names)
    {
        var lines = Mesh(blocks).Replace("version 1", "version 3").Split('\n');
        var first = Array.IndexOf(lines, "vertices {") + 1;
        foreach (var (block, name) in names)
            for (var k = 0; k < 4; k++) lines[first + block * 8 + k] = lines[first + block * 8 + k].Replace(" {", $" name={name}_{"abcd"[k]}{(blocks[block].Min.X > 0f ? ".L" : blocks[block].Max.X < 0f ? ".R" : "")} {{");
        return string.Join('\n', lines);
    }

    [Fact]
    public void Each_named_corner_is_told_where_it_has_to_go()
    {
        SheetLook.Judged Held(string name, string mesh, params string[] more)
        {
            game.Write("art.cfg", Placed);
            game.Write($"assets/{name}.mesh", mesh);
            Paint(Path.Combine(game.Root, "corners.png"), Doll());
            return SheetLook.Judge(game.Studio, game.Studio.Model(name, game.Root), new Args(Args.FromWords(Look.Call, [name, "sheet=corners.png", .. more]), game.Root), name);
        }
        (int, string)[] names = [(1, "face"), (Ear, "ear"), (Ear + 4, "ear")];
        var judged = Held("named", Named(Doll(), names));
        Assert.True(judged.Text.Contains("named corners: 8 of 8 places lie within 2 mm"), judged.Text);

        // Both ears 1 cm further out than the sheet's; the face's front 1 cm too far back.
        var off = Doll();
        foreach (var ear in new[] { Ear, Ear + 4 }) off[ear] = off[ear] with { Min = off[ear].Min + new Vector3(MathF.Sign(off[ear].Min.X) * 0.01f, 0, 0), Max = off[ear].Max + new Vector3(MathF.Sign(off[ear].Min.X) * 0.01f, 0, 0) };
        judged = Held("named", Named(off, names));
        var step = judged.Text.Split('\n').FirstOrDefault(l => l.Contains("edit named do=\"corners both=on ")) ?? "";
        Assert.True(step.Contains("ear_b="), judged.Text);
        var to = step[(step.IndexOf("ear_b=", StringComparison.Ordinal) + 6)..].Split(' ', '"')[0].Split(',').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.InRange(to[0], 0.168f, 0.172f);
        Assert.InRange(to[1], 1.638f, 1.642f);
        // The step is taken as it stands, and then nothing is left.
        var words = step[(step.IndexOf("do=\"", StringComparison.Ordinal) + 4)..].TrimEnd('"');
        Assert.False(game.Call("edit", "named", "picture=0", "do=" + words).Failed);
        judged = Held("named2", game.Studio.Model("named", game.Root).Source.Write());
        Assert.True(judged.Text.Contains("8 of 8 places lie within"), judged.Text);

        // A head that is a mesh of its own, held by the body: the step is the head's, in its own metres.
        var up = new Vector3(0, 1.5f, 0);
        game.Write("assets/ownhead.mesh", Unboned(Named([.. off.Where(b => b.Bone == "Head").Select(b => b with { Min = b.Min - up, Max = b.Max - up })], (2, "ear"), (4, "ear"))));
        var body = Mesh([.. Doll().Where(b => b.Bone != "Head")]);
        judged = Held("holder", body.Replace("vertices {\n", "props {\n    prop face \"ownhead.mesh\" bone=Head\n}\nvertices {\n"));
        step = judged.Text.Split('\n').FirstOrDefault(l => l.Contains("edit ownhead do=\"corners both=on ")) ?? "";
        Assert.True(step.Contains("ear_b=0.17,0.14,0.02"), judged.Text);
    }

    private static string Unboned(string mesh) => System.Text.RegularExpressions.Regex.Replace(mesh[..mesh.IndexOf("bones {")] + mesh[mesh.IndexOf("vertices {")..], @" \{ w .* \}", "");

    // Before there is a mesh: the sheet by itself, its corners in the mesh's own metres.
    [Fact]
    public void Without_a_mesh_the_sheet_is_read_off()
    {
        game.Write("art.cfg", Placed);
        Paint(Path.Combine(game.Root, "bare.png"), Doll());
        string Look(params string[] more) => SheetTrace.Run(game.Studio, new Args(Args.FromWords(global::NoZ.Art.Look.Call, ["sheet=bare.png", .. more]), game.Root)).Text;
        var text = Look("close=1.5..1.8");
        Assert.Contains("art.cfg [sheet]", text);
        foreach (var corner in new[] { (0.12f, 1.8f), (0.12f, 1.7f), (0.17f, 1.7f), (0.17f, 1.64f), (0.12f, 1.64f) }) Near(text, "front, the outline", corner);
        foreach (var corner in new[] { (0.14f, 1.8f), (0.18f, 1.64f), (0.18f, 1.6f), (-0.12f, 1.8f) }) Near(text, "left, the outline", corner);
        foreach (var corner in new[] { (0.03f, 1.72f), (0.09f, 1.735f) }) Near(text, "front patch, red", corner);
        Assert.Contains("no parts yet", Assert.Throws<ArtException>(() => Look("close=Head")).Message);

        game.Write("art.cfg", "");
        Assert.Contains("tall=", Assert.Throws<ArtException>(() => Look()).Message);
        text = Look("tall=1.8");
        Assert.Contains("A GUESS", text);
        Assert.Contains("pixels = 300", text);
        Assert.Contains("floor = 600", text);
        Assert.Contains("front = 200", text);

        // Two pixels: one is 3 mm.
        static void Near(string text, string line, (float X, float Y) at)
        {
            var its = text.Split('\n').First(l => l.Contains(line));
            var points = its[(its.IndexOf(": ", StringComparison.Ordinal) + 2)..].Split("  ").Select(p => p.Split(',').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
            Assert.True(points.Any(p => Vector2.Distance(new(p[0], p[1]), new(at.X, at.Y)) < 0.007f), $"{at} is not in {its}");
        }
    }

    [Fact]
    public void Without_art_cfg_the_views_are_found_and_the_numbers_given()
    {
        var judged = Judge("guessed", With(Thigh, b => b with { Max = b.Max - new Vector3(0.02f, 0, 0) }), Doll(), art: "");
        Assert.Contains("A GUESS", judged.Text);
        Assert.Equal(["front", "left", "back"], judged.Fit.Views.Select(v => v.Name));
        foreach (var (view, at) in judged.Fit.Views.Zip(Views))
        {
            Assert.InRange(view.Px, 299f, 301f);
            Assert.InRange(view.Middle, at.Middle - 0.5f, at.Middle + 0.5f);
            Assert.InRange(view.Floor, Floor - 0.5f, Floor + 0.5f);
        }
        Assert.True(judged.Unlike.All[0].What == "2.0 cm too thin", judged.Text);
        // Two views only.
        judged = Judge("two", Doll(), Doll(), art: "", views: 2);
        Assert.Equal(["front", "left"], judged.Fit.Views.Select(v => v.Name));
        Assert.True(judged.Unlike.All.Count == 0, judged.Text);
    }

    [Theory]
    [InlineData(Placed)]
    [InlineData("")]
    public void A_view_drawn_larger_is_the_sheets_doing(string art)
    {
        var judged = Judge("uneven", Doll(), Doll(), art, leftSize: 1.02f);
        Assert.Contains("the left view is drawn 2.0 % larger than the others", judged.Text);
        Assert.True(judged.Unlike.All.Count == 0, judged.Text);
    }

    [Fact]
    public void A_mesh_too_small_all_over_is_not_the_sheets_doing()
    {
        var judged = Judge("small", [.. Doll().Select(b => b with { Min = b.Min * 0.97f, Max = b.Max * 0.97f })], Doll());
        Assert.Contains("too small for the sheet", judged.Text);
        Assert.NotEmpty(judged.Unlike.All);
    }

    [Fact]
    public void An_arm_that_hangs_otherwise_is_a_pose()
    {
        var judged = Judge("posed", Doll(), With(Arm, b => b with { Turn = 10f }));
        Assert.Contains("left arm is turned by 10.0 degrees", judged.Text);
        Assert.DoesNotContain(judged.Unlike.All, u => u.Place.StartsWith("left upper arm", StringComparison.Ordinal) && u.Size > 0.006f);
    }

    [Fact]
    public void A_mesh_that_looks_another_way_is_said_to_stand_turned()
    {
        // Its front at the file's +x.
        var turned = Doll().Select(b => b with { Min = new Vector3(b.Min.Z, b.Min.Y, -b.Max.X), Max = new Vector3(b.Max.Z, b.Max.Y, -b.Min.X) }).ToList();
        var judged = Judge("turned", turned, Doll());
        Assert.Contains("THE MESH STANDS TURNED", judged.Text);
        Assert.Contains("--front +x", judged.Text);
    }

    [Fact]
    public void A_wrong_entry_in_art_cfg_is_named()
    {
        Assert.Contains("[sheet]", Assert.Throws<ArtException>(() => Judge("wrong", Doll(), Doll(), "[sheet]\nfront = 200\n")).Message);
        Assert.Contains("outside", Assert.Throws<ArtException>(() => Judge("wide", Doll(), Doll(), "[sheet]\npixels = 300\nfloor = 600\nfront = 4000\n")).Message);
        Assert.Contains("no picture", game.Call("look", "wide", "sheet=nowhere.png").Text);
    }

    [Fact]
    public void The_sheets_colours_are_proposed()
    {
        // The sheet's body is red; the mesh has it green.
        var judged = Judge("tinted", With(0, b => b with { Gradient = "green" }), Doll(), more: "colours=true");
        Assert.True(judged.Text.Contains("the sheet has about red"), judged.Text);
        Assert.Contains("gradient=red", judged.Text);
        Assert.DoesNotContain("about green", judged.Text);
    }

    [PictureFact]
    public void The_picture_has_both_outlines()
    {
        Judge("drawn", With(Thigh, b => b with { Max = b.Max - new Vector3(0.02f, 0, 0) }), Doll());
        foreach (var more in new[] { "", "close=Head" })
        {
            using var picture = game.Picture("look", [.. new[] { "drawn", "sheet=drawn.png", more }.Where(w => w.Length > 0)]);
            var (blue, magenta) = (0, 0);
            for (var y = 0; y < picture.Height; y++)
                for (var x = 0; x < picture.Width; x++)
                {
                    if (picture[x, y] == new Rgba32(0, 225, 255)) blue++;
                    if (picture[x, y] == new Rgba32(255, 0, 200)) magenta++;
                }
            Assert.True(blue > 1000 && magenta > 100, $"{blue}, {magenta}");
        }
    }

    [Fact]
    public void A_bone_is_bent_the_way_it_is_told()
    {
        game.Write("assets/bent.mesh", Mesh(Doll()));
        var model = game.Studio.Model("bent", game.Root);
        Vector3 Hand(string bend) => model.Pose(Bend.Pose(model, Bend.Of(bend)), true)[0].Vertices.Select(v => v.Position).Where(p => p.X > 0.27f || p.Z is > 0.2f or < -0.2f).MinBy(p => p.Y);
        Assert.True(Hand("LeftArm:30:ahead").Z > 0.2f);
        Assert.True(Hand("LeftArm:30:back").Z < -0.2f);
        Assert.True(model.Pose(Bend.Pose(model, Bend.Of("LeftArm:30:left")), true)[0].Vertices.Max(v => v.Position.X) > 0.6f);
        Assert.Equal(5, Bend.Poses("LeftArm:30").Length);
        Assert.Equal(2, Bend.Poses("LeftArm:30:up,Head:10").Length);
        Assert.Contains("no bone", Assert.Throws<ArtException>(() => Bend.Pose(model, Bend.Of("Tail:30:up"))).Message);
        Assert.Throws<ArtException>(() => Bend.Of("LeftArm"));
    }
}
