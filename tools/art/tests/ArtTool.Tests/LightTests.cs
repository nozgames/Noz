//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The light a mesh is seen in: a level's own, at a spot of it, with what stands there.
//

using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class LightTests(TestGame game) : IClassFixture<TestGame>
{
    // The sun from +X, half high; a wall of boxes on that side of `behind`, a lamp by `lamp`.
    private static string Yard(float sun = 1f, float ambient = 0.2f) => FormattableString.Invariant($$"""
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
            mesh wall asset=box { position 23 0 0; scale 1 6 12 }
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
