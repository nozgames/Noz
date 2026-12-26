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

    // Every second square kept its name when the others lost theirs.
    [Fact]
    public void A_plane_that_lies_in_scraps_is_named_with_the_faces_that_close_it()
    {
        var name = Sheet((x, y) => x is >= 2 and < 8 && y is >= 2 and < 8 && (x + y) % 2 == 0 ? "crown" : "skull");
        game.Write($"assets/{name}.mesh", File.ReadAllText(Path.Combine(game.Root, $"assets/{name}.mesh")).Replace("tone=0.5 plane=crown", "tone=0.6 plane=crown"));
        var one = Assert.Single(Of(name), r => r.Kind == RoughKind.Scraps);
        Assert.Equal(("crown", 18), (one.One, one.Count));
        Assert.Contains("the plane crown lies in 18 pieces", game.Call("check", name).Text);
        Do(name, one.Step);
        Assert.DoesNotContain(Of(name), r => r.Kind == RoughKind.Scraps);
        // Two temples and a chin are three planes of one name, and no scraps.
        Assert.Empty(Of(Sheet((x, y) => (x, y) is (2, 5) or (9, 5) or (6, 1) ? "low" : "up")));
    }

    // The end of one arm of two, three of its points drawn up: a notch beside the mesh it was, on the side that moved; by itself it may be cut so.
    [Fact]
    public void A_hem_that_got_a_notch_the_other_side_has_not_is_named()
    {
        game.Write("assets/hem_was.mesh", RigTests.Tubes(clips: ""));
        var mesh = MeshFile.Parse(RigTests.Tubes(clips: ""), "hem.mesh");
        // The arms hang beside the legs, which reach out to 0.14.
        var low = mesh.Vertices.Where(v => v.X > 0.145f && v.Y > 0.6f).Min(v => v.Y);
        mesh.Vertices = [.. mesh.Vertices.Select(v => v.X > 0.145f && MathF.Abs(v.Y - low) < 1e-3f && v.Z > 0.04f ? v with { Y = v.Y + 0.022f } : v)];
        game.Write("assets/hem_is.mesh", mesh.Write());
        var one = Assert.Single(RoughBorders.New(Mesh("hem_is"), Mesh("hem_was")), r => r.Kind == RoughKind.Notch);
        Assert.True(one.At.X > 0f);
        Assert.InRange(one.Aside, 0.012f, 0.023f);
        Assert.Contains("has a notch since that the other side has not", game.Call("check", "hem_is", "since=hem_was").Text);
        Assert.DoesNotContain("a notch", game.Call("check", "hem_is").Text);
        Assert.Empty(RoughBorders.New(Mesh("hem_was"), Mesh("hem_is")));
    }

    // Two planes of one colour that look one way: no border at rest, and one that shows once they are bent against each other.
    [Fact]
    public void A_border_that_only_a_bend_shows_is_followed_for_a_pose()
    {
        game.Write("assets/flat_two.mesh", LeakTests.Roof(0f, LeakTests.Ridge, " tone=0.5 plane=one", " tone=0.5 plane=two"));
        Assert.DoesNotContain(new RoughBorders(Mesh("flat_two")).Rims(), r => r is ("one", "two", _));
        Assert.Contains(new RoughBorders(Mesh("flat_two")).Rims(true), r => r is ("one", "two", _));
    }

    // Two corners on a line are there twice, so far apart.
    private string Gap(float wide)
    {
        var name = Sheet((x, y) => "up");
        var mesh = Mesh(name);
        var (points, faces) = (mesh.Vertices.ToList(), mesh.Faces.ToArray());
        foreach (var y in new[] { 4, 5 })
        {
            var (old, made) = (y * (Wide + 1) + 6, points.Count);
            points.Add(points[old] + new Vector3(wide, 0f, 0f));
            foreach (var f in faces.Where(f => f.Vertices.Contains(old) && f.Vertices.Contains(old + 1))) f.Vertices[Array.IndexOf(f.Vertices, old)] = made;
        }
        mesh.Vertices = points;
        game.Write($"assets/{name}.mesh", mesh.WithFaces([.. faces]).Write());
        return name;
    }

    [Fact]
    public void An_open_slit_is_named_and_closed()
    {
        var name = Gap(0.003f);
        var one = Assert.Single(Of(name));
        Assert.Equal((RoughKind.Slit, 0.3f), (one.Kind, MathF.Round(one.Aside, 2)));
        var said = game.Call("check", name).Text;
        Assert.Matches("an open slit, 2 by 300 mm, at up: what is behind it shines through", said);
        Do(name, one.Step);
        Assert.Empty(Of(name));
        // The sheet's own edge is none, nor is a hole as wide as a hand.
        Assert.Empty(Of(Gap(0.08f)));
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

    // What `ready mend=` does after a step whose faces end in the middle of a column: the rest of it goes along.
    [Fact]
    public void A_step_that_leaves_stairs_is_made_whole_by_columns()
    {
        var clean = Sheet((x, y) => By(y, 5));
        var name = Sheet((x, y) => By(y, x < 6 ? 5 : 6));
        var steps = NoZ.Art.Ready.Columns(Mesh(clean), Mesh(name))!;
        Assert.NotEmpty(steps);
        foreach (var step in steps) Do(name, step);
        Assert.Empty(Of(name));
        // What was there before the step is nobody's to mend, and a clean one needs nothing.
        var stairs = Sheet((x, y) => By(y, x < 6 ? 5 : 6));
        Assert.Empty(NoZ.Art.Ready.Columns(Mesh(stairs), Mesh(stairs))!);
        Assert.Empty(NoZ.Art.Ready.Columns(Mesh(clean), Mesh(Sheet((x, y) => By(y, 6))))!);
    }

    [Fact]
    public void Of_a_change_only_what_it_brought_is_told()
    {
        var name = Sheet((x, y) => By(y, x < 6 ? 5 : 6));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "stairs");
        Do(name, "colour all tone=0.6");
        // What was so before is counted below, and not in the verdict.
        Assert.DoesNotContain("clean", game.Call("check", name, "since=HEAD").Text.Split('\n')[0]);
        Do(name, "plane near:0.35,0.55,0,0.02 to=low");
        var said = game.Call("check", name, "since=HEAD").Text;
        Assert.StartsWith($"{name}: worse than before: ", said);
        Assert.Contains("1 border is less clean", said);
    }
}
