//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Borders that aren't clean: each fault on a sheet that has it alone, its step tried, and what is meant to run so, which is no fault.
//

using System.Numerics;
using System.Text;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class RoughTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private const int Wide = 12, High = 10;

    // A sheet of squares of 0.1 looking to the front: which plane a square has, and where a point lies.
    private string Sheet(Func<int, int, string> plane, Func<int, int, Vector2>? at = null)
    {
        var name = $"rough_{_next++}";
        var text = new StringBuilder("version 1\npalette paint\n");
        text.Append("vertices {\n");
        for (var y = 0; y <= High; y++)
            for (var x = 0; x <= Wide; x++)
            {
                var p = at?.Invoke(x, y) ?? new Vector2(x, y) * 0.1f;
                text.Append(FormattableString.Invariant($"    v {p.X:0.####} {p.Y:0.####} 0\n"));
            }
        text.Append("}\nfaces part=body {\n");
        for (var y = 0; y < High; y++)
            for (var x = 0; x < Wide; x++)
            {
                var (v, its) = (y * (Wide + 1) + x, plane(x, y));
                text.Append($"    f {v} {v + 1} {v + Wide + 2} {v + Wide + 1} gradient={(its == "up" ? "red" : "green")} tone=0.5 plane={its}\n");
            }
        game.Write($"assets/{name}.mesh", text.Append("}\n").ToString());
        return name;
    }

    private MeshFile Mesh(string name) => game.Studio.Model(name, game.Root).Source;
    private List<Rough> Of(string name) => new RoughBorders(Mesh(name)).Find();
    private void Do(string name, string step) { var answer = game.Call("edit", name, "picture=0", "do=" + step); Assert.False(answer.Failed, answer.Text); }

    private static string By(int y, int row) => y < row ? "low" : "up";

    [Fact]
    public void Stairs_are_named_with_the_faces_that_make_one_column_run_through()
    {
        var name = Sheet((x, y) => By(y, x < 6 ? 5 : 6));
        var one = Assert.Single(Of(name));
        Assert.Equal(RoughKind.Stairs, one.Kind);
        Assert.Equal((0.1f, 1), (MathF.Round(one.Aside, 3), one.Count));
        var said = game.Call("check", name).Text;
        Assert.Contains("1 border is not clean", said.Split('\n')[0]);
        Assert.Contains($"to try: edit {name} do=\"{one.Step}\"", said);
        Assert.Contains("the border low/up goes in stairs", game.Call("ready", name).Text);
        Do(name, one.Step);
        Assert.Empty(Of(name));
        Assert.DoesNotContain("not clean", game.Call("check", name).Text);

        // Two steps, one after the other: not made into one twice as high.
        name = Sheet((x, y) => By(y, 3 + x / 4));
        one = Assert.Single(Of(name));
        Assert.Equal(2, one.Count);
        Do(name, one.Step);
        Assert.Empty(Of(name));
        Straight(name);

        // The two faces between them would make one step of 0.2, less than both together and more than either: the longer way is taken.
        name = Sheet((x, y) => By(y, x < 6 ? 3 : x < 8 ? 4 : 5), (x, y) => new Vector2(x, y + (y >= 5 ? Math.Clamp((x - 6) * 0.2f, 0f, 0.4f) : 0f)) * 0.1f);
        one = Assert.Single(Of(name));
        Assert.Equal((2, 0), (one.Count, one.Left));
        Do(name, one.Step);
        Straight(name);

        void Straight(string its)
        {
            var mesh = Mesh(its);
            Assert.Single(Enumerable.Range(0, Wide).Select(x => mesh.Faces.Count(f => f.Plane == "low" && f.Vertices.Average(v => mesh.Vertices[v].X) is var at && at > x * 0.1f && at < (x + 1) * 0.1f)).Distinct());
        }
    }

    [Fact]
    public void A_tooth_and_a_point_off_the_line_are_named_and_mended()
    {
        var name = Sheet((x, y) => By(y, x == 6 ? 6 : 5));
        var tooth = Assert.Single(Of(name));
        Assert.Equal((RoughKind.Tooth, 1), (tooth.Kind, tooth.Faces.Length));
        Do(name, tooth.Step);
        Assert.Empty(Of(name));

        name = Sheet((x, y) => By(y, 5), (x, y) => new Vector2(x, x == 6 && y == 5 ? 5.3f : y) * 0.1f);
        var off = Assert.Single(Of(name));
        Assert.Equal(RoughKind.Off, off.Kind);
        Assert.Equal(0.03f, off.Aside, 3);
        Do(name, off.Step);
        Assert.Empty(Of(name));
        Assert.All(Enumerable.Range(0, Wide + 1), x => Assert.Contains(Mesh(name).Vertices, p => MathF.Abs(p.X - x * 0.1f) < 0.01f && MathF.Abs(p.Y - 0.5f) < 0.002f));
    }

    [Fact]
    public void What_is_meant_to_run_so_is_no_fault()
    {
        Assert.Empty(Of(Sheet((x, y) => By(y, 5))));
        Assert.Empty(Of(Sheet((x, y) => By(y, 4 + x % 2))));                                                                 // a zigzag
        Assert.Empty(Of(Sheet((x, y) => x < 6 && y < 5 ? "low" : "up")));                                                    // a corner
        Assert.Empty(Of(Sheet((x, y) => x is >= 4 and < 8 && y is >= 3 and < 7 ? "low" : "up")));                            // a patch
        Assert.Empty(Of(Sheet((x, y) => By(y, 5), (x, y) => new Vector2(x, y + 1.2f * MathF.Sin(MathF.PI * x / Wide)) * 0.1f)));       // a hem that bends
        Assert.Empty(Of(Sheet((x, y) => By(y, 5), (x, y) => new Vector2(x, y + (x < 6 ? x : 12 - x) * 0.15f) * 0.1f)));        // a point in the middle, as a collar has
        // Two of one plane's name on either side of a seam in one colour and one light: nobody sees where they meet.
        var name = Sheet((x, y) => By(y, x < 6 ? 5 : 6).Replace("up", "above"));
        Assert.Empty(Of(name));
    }

    [Fact]
    public void Of_a_change_only_what_it_brought_is_told()
    {
        var name = Sheet((x, y) => By(y, x < 6 ? 5 : 6));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "stairs");
        Do(name, "colour all tone=0.6");
        Assert.DoesNotContain("clean", game.Call("check", name, "since=HEAD").Text);
        Do(name, "plane near:0.35,0.55,0,0.02 to=low");
        var said = game.Call("check", name, "since=HEAD").Text;
        Assert.StartsWith($"{name}: worse than before: ", said);
        Assert.Contains("1 border is less clean", said);
    }
}
