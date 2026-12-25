//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The light a mesh is seen in: a level's own, at a spot of it, with what stands there.
//

using NoZ;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class LightTests(TestGame game) : IClassFixture<TestGame>
{
    // The sun from +X, half high; a wall of boxes on that side of `behind`, a lamp by `lamp`.
    internal static string Yard(float sun = 1f, float ambient = 0.2f, float wall = 6f) => FormattableString.Invariant($$"""
        version 1
        environment {
            sun_direction -1 -1 0
            sun_color 1 1 1
            sun_intensity {{sun}}
            ambient_up {{ambient}} {{ambient}} {{ambient}}
            ambient_down {{ambient}} {{ambient}} {{ambient}}
            fog_density 0
            shadows 1
        }
        group things {
            mesh wall asset=box { position 23 0 0; scale 1 {{wall}} 12 }
            light glow { position 40 1 3; color 1 1 1; radius 8; intensity 3 }
        }
        group markers {
            marker spawn_open type=arrows { position 0 0 0; size 0.5 0.5 0.5 }
            marker behind type=arrows { position 20 0 0; size 0.5 0.5 0.5 }
            marker lamp type=arrows { position 40 0 0; size 0.5 0.5 0.5 }
        }
        """);

    // How bright what is drawn is: the box in the middle of the picture.
    private float Bright(params string[] words)
    {
        using var image = game.Picture("look", ["box", "size=200", .. words]);
        double sum = 0;
        var (n, x0, x1, y0, y1) = (0, image.Width * 2 / 5, image.Width * 3 / 5, image.Height * 2 / 5, image.Height * 3 / 5);
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++, n++) sum += image[x, y].R + image[x, y].G + image[x, y].B;
        return (float)(sum / n);
    }

    [PictureFact]
    public void A_mesh_stands_in_a_levels_light()
    {
        Assert.Contains("no tone can be judged", game.Call("look", "box").Text);
        game.Write("assets/yard.level", Yard());
        var said = game.Call("look", "box", "light=yard").Text;
        Assert.Contains("light: yard at spawn_open, as the game lights it", said);
        Assert.Contains("1 lamp,", said);

        // The sun is the level's and stays where it is: the front is turned to it, the back is not.
        var open = Bright("view=front", "light=yard");
        var back = Bright("view=back", "light=yard");
        var behind = Bright("view=front", "light=yard@behind");
        Assert.True(open > back * 1.5f, $"front {open}, back {back}");
        Assert.True(open > behind * 1.5f, $"in the open {open}, behind the wall {behind}");
        Assert.InRange(Bright("view=front", "light=yard@0.5,0,0.5"), open * 0.98f, open * 1.02f);
        // A lamp 3 m to the side of it.
        Assert.True(Enumerable.Max([Bright("view=front", "light=yard@lamp"), Bright("view=right", "light=yard@lamp"), Bright("view=left", "light=yard@lamp"), Bright("view=back", "light=yard@lamp")]) > open * 1.05f);
        // Over the camera's shoulder, whatever the view: both sides alike but for their colour.
        Assert.Contains("not the game's light", game.Call("look", "box", "light=plain").Text);
        Assert.Contains("no marker `nowhere`", game.Call("look", "box", "light=yard@nowhere").Text);
    }

    // The sun goes round it, the camera stays: from ahead the front is bright, from behind it is not.
    [PictureFact]
    public void The_sun_from_all_sides_on_one_sheet()
    {
        Assert.Contains("NO SHADOWS", game.Call("look", "box", "suns=2").Text);
        game.Write("assets/yard.level", Yard());
        Assert.Contains("named by the side of the mesh the sun is on", game.Call("look", "box", "suns=2", "light=yard").Text);
        using var image = game.Picture("look", ["box", "suns=2", "size=200", "light=yard"]);
        float At(int x) => image[x, image.Height * 3 / 5].R;
        Assert.True(At(image.Width / 4) > At(image.Width * 3 / 4) * 1.5f, $"{At(image.Width / 4)} and {At(image.Width * 3 / 4)}");

        Args Of(params string[] words) => new(new System.Text.Json.Nodes.JsonObject([.. words.Select(w => w.Split('=', 2)).Select(w => KeyValuePair.Create(w[0], (System.Text.Json.Nodes.JsonNode?)w[1]))]), game.Root);
        string[] Labels(string head, params string[] words) => [.. Suns.Of(Of(words), Ask.Of(Of(words)), head).Select(a => a.Label)];
        Assert.Equal(["front bone:Head sun front", "front bone:Head sun left", "front bone:Head sun back", "front bone:Head sun right", "front sun front", "front sun left", "front sun back", "front sun right"], Labels("bone:Head", "suns=4"));
        Assert.Equal(["left plane:a sun front", "left plane:a sun 120", "left plane:a sun 240"], Labels("bone:Head", "suns=3", "view=left", "close=plane:a"));
        Assert.Equal(["run 4 right sun front", "back sun front"], Labels("bone:Head", "suns=1", "shots=run:4 right; back"));
        Assert.Empty(Labels("bone:Head", "size=200"));
        foreach (var (words, why) in new[] { (new[] { "suns=0" }, "how many sides"), (["suns=4", "light=plain"], "light=plain has none"), (["suns=4", "leaks=1"], "does not go with"), (["suns=4", "clip=run"], "clip=run:4") })
            Assert.Contains(why, game.Call("look", ["box", .. words]).Text);
    }

    // A floor with posts, a rail and a slope over it, to lie half in the wall's shadow and throw its own.
    internal static string Posts()
    {
        var (vertices, faces, count) = (new System.Text.StringBuilder(), new System.Text.StringBuilder(), 0);
        void Block(float x0, float x1, float y0, float y1, float z0, float z1, float lift = 0f)
        {
            foreach (var z in new[] { z1, z0 })
                foreach (var (x, y) in new[] { (x0, y0), (x1, y0 + lift), (x1, y1 + lift), (x0, y1) }) vertices.Append(FormattableString.Invariant($"    v {x} {y} {z}\n"));
            foreach (var side in new int[][] { [0, 1, 2, 3], [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7], [1, 5, 6, 2], [4, 0, 3, 7] })
                faces.Append($"    f {string.Join(' ', side.Select(v => v + count))} gradient=green\n");
            count += 8;
        }
        Block(-6, 6, -0.2f, 0, -6, 6);
        for (var i = 0; i < 12; i++) Block(-5 + i * 0.9f, -4.98f + i * 0.92f, 0, 0.3f + i * 0.2f, -4 + i * 0.6f, -3.9f + i * 0.6f);
        Block(-5, 5, 1.2f, 1.23f, 2, 2.02f);
        Block(-3, 1, 0.1f, 0.2f, -5, -2, 1.5f);
        return $"version 1\npalette paint\nvertices {{\n{vertices}}}\nfaces part=body {{\n{faces}}}\n";
    }

    // Shadows3D.Blocks only leaves work out: with it and without, every pixel is the same, in the fixed map
    // with something that moves over it and in the cascades.
    [PictureTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_way_round_the_shadow_filter_changes_no_pixel(bool fixedMap)
    {
        game.Write("assets/posts.mesh", Posts());
        game.Write("assets/shade.level", Yard());
        try
        {
            Shadows3D.StaticEnabled = fixedMap;
            foreach (var spot in new[] { "spawn_open", "behind", "17,0,4" })
                foreach (var view in new[] { "top", "front", "front34" })
                {
                    Shadows3D.Blocks = true;
                    using var with = game.Picture("look", "posts", "size=700", $"view={view}", $"light=shade@{spot}");
                    Assert.True(Shadows3D.BlocksActive);
                    Assert.Equal(fixedMap, Shadows3D.StaticActive);
                    Shadows3D.Blocks = false;
                    using var without = game.Picture("look", "posts", "size=700", $"view={view}", $"light=shade@{spot}");
                    Assert.False(Shadows3D.BlocksActive);
                    var different = 0;
                    for (var y = 0; y < with.Height; y++)
                        for (var x = 0; x < with.Width; x++) if (with[x, y] != without[x, y]) different++;
                    Assert.True(different == 0, $"{spot}, {view}: {different} pixels differ");
                }
        }
        finally { Shadows3D.Blocks = Shadows3D.StaticEnabled = true; }
    }

    // The lower qualities look the shadow up with fewer reads: other edges, the same shadows.
    [PictureTheory]
    [InlineData(ShadowQuality.Medium, true)]
    [InlineData(ShadowQuality.Medium, false)]
    [InlineData(ShadowQuality.Low, true)]
    [InlineData(ShadowQuality.Low, false)]
    public void A_lower_shadow_quality_changes_the_edges_alone(ShadowQuality quality, bool fixedMap)
    {
        game.Write("assets/posts.mesh", Posts());
        game.Write("assets/shade.level", Yard());
        try
        {
            Shadows3D.StaticEnabled = fixedMap;
            using var high = game.Picture("look", "posts", "size=700", "view=front34", "light=shade@17,0,4");
            Shadows3D.Quality = quality;
            using var low = game.Picture("look", "posts", "size=700", "view=front34", "light=shade@17,0,4");
            int any = 0, far = 0;
            for (var y = 0; y < high.Height; y++)
                for (var x = 0; x < high.Width; x++)
                {
                    var (a, b) = (high[x, y], low[x, y]);
                    var by = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                    if (by > 0) any++;
                    if (by > 24) far++;
                }
            var all = high.Width * high.Height;
            Assert.True(any > 0, "the same picture: the quality changes nothing");
            Assert.True(far < all / 50, $"{far} of {all} pixels are far off");
        }
        finally { (Shadows3D.Quality, Shadows3D.StaticEnabled) = (ShadowQuality.High, true); }
    }

    [PictureFact]
    public void A_changed_level_and_what_the_game_says_of_it_are_seen_at_once()
    {
        var path = game.Write("assets/dusk.level", Yard());
        try
        {
            game.Write("art.cfg", "[look]\nlevel = dusk\nspot = behind\n");
            Assert.Contains("dusk at behind", game.Call("look", "box").Text);
            var before = Bright("view=front");
            game.Write("art.cfg", "[look]\nlevel = dusk\nspot = behind\nown_light = 0.4\n");
            var own = Bright("view=front");
            Assert.True(own > before * 1.2f, $"{before}, with its own light {own}");
            Assert.Contains("own light 0.4", game.Call("look", "box").Text);
            game.Write("assets/dusk.level", Yard(ambient: 0.6f));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
            var lighter = Bright("view=front");
            Assert.True(lighter > own * 1.2f, $"{own}, more ambient {lighter}");
        }
        finally { File.Delete(Path.Combine(game.Root, "art.cfg")); }
    }
}
