//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Look and compare with the real engine, all in one hidden window.
//

using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class PictureTests(TestGame game) : IClassFixture<TestGame>
{
    private static (int Red, int Green, int Magenta) Count(Image<Rgba32> image, int from = 0, int to = int.MaxValue)
    {
        int red = 0, green = 0, magenta = 0;
        for (var y = 24; y < image.Height; y++)
            for (var x = from; x < Math.Min(to, image.Width); x++)
            {
                var p = image[x, y];
                if (p.R > 60 && p.R > p.G * 2 && p.B > p.G * 2 && p.B > 60) magenta++;
                else if (p.R > 40 && p.R > p.G * 2) red++;
                else if (p.G > 40 && p.G > p.R * 2) green++;
            }
        return (red, green, magenta);
    }

    [PictureFact]
    public void A_mesh_is_drawn_from_its_file_as_it_is()
    {
        using (var front = game.Picture("look", "box", "view=front", "size=200"))
        {
            var (red, green, _) = Count(front);
            Assert.True(red > 4000 && red > green * 5, $"{red} red, {green} green");
        }
        using (var back = game.Picture("look", "box", "view=back", "size=200"))
        {
            var (red, green, _) = Count(back);
            Assert.True(green > 4000 && red == 0, $"{red} red, {green} green");
        }
        // Another file with the same name is seen at once: nothing is imported, nothing is kept too long.
        game.Write("assets/painted.mesh", TestGame.Box());
        game.Picture("look", "painted", "view=front").Dispose();
        var path = game.Write("assets/painted.mesh", TestGame.Box(front: "green"));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
        using var painted = game.Picture("look", "painted", "view=front", "size=200");
        Assert.Equal(0, Count(painted).Red);
    }

    [PictureFact]
    public void Planes_are_drawn_in_their_own_colours_with_their_names()
    {
        game.Write("assets/planed.mesh", TestGame.Box().Replace("version 1", "version 2").Replace("gradient=red", "gradient=red plane=face"));
        var answer = game.Call("look", "planed", "view=front", "size=200", "planes=true");
        Assert.Contains("planes face (1 faces, red 0.5); 5 faces in none", answer.Text);
        using (var plain = game.Picture("look", "planed", "view=front", "size=200"))
        using (var shown = game.Picture("look", "planed", "view=front", "size=200", "planes=true"))
        {
            // Its name on it: the dark ground of the letters in the middle, none without.
            static int Dark(Image<Rgba32> image) => Enumerable.Range(0, 40).Sum(x => Enumerable.Range(0, 20).Count(y => image[image.Width / 2 - 20 + x, image.Height / 2 - 10 + y] is { R: < 40, G: < 40, B: < 40 }));
            Assert.True(Dark(shown) > 60 && Dark(plain) == 0, $"{Dark(shown)}, {Dark(plain)}");
        }
        Assert.Contains("1 of its 1 planes lie there: face (1 faces, red 0.5)", game.Call("look", "planed", "view=front", "size=100", "planes=true", "close=facing:front").Text);
        Assert.Contains("none of its 1 planes lies there", game.Call("look", "planed", "view=front", "size=100", "planes=true", "close=facing:back").Text);
        Assert.Contains("no planes yet", game.Call("look", "box", "view=front", "size=100", "planes=true").Text);
    }

    [PictureFact]
    public void A_setting_is_tried_in_a_picture_and_written_nowhere()
    {
        var before = File.ReadAllText(Path.Combine(game.Root, "assets/box.mesh"));
        using (var plain = game.Picture("look", "box", "view=front34", "size=200"))
        using (var round = game.Picture("look", "box", "view=front34", "size=200", "set=smooth_angle=180"))
        using (var again = game.Picture("look", "box", "view=front34", "size=200"))
        {
            static Rgba32[] Of(Image<Rgba32> image)
            {
                var pixels = new Rgba32[image.Width * image.Height];
                image.CopyPixelDataTo(pixels);
                return pixels;
            }
            Assert.NotEqual(Of(plain), Of(round));
            Assert.Equal(Of(plain), Of(again));
        }
        Assert.Contains("smooth_angle", game.Call("compare", "box", "set=smooth_angle=180", "size=100").Text);
        Assert.Contains("no difference", game.Call("compare", "box").Text);
        Assert.Equal(before, File.ReadAllText(Path.Combine(game.Root, "assets/box.mesh")));
        var wrong = game.Call("look", "box", "set=glow=1");
        Assert.True(wrong.Failed);
        Assert.Contains("island_normals", wrong.Text);
    }

    [PictureFact]
    public void A_line_up_is_at_one_scale()
    {
        game.Write("assets/half.mesh", TestGame.Box(height: 1f));
        using var both = game.Picture("look", "box", "half", "view=front", "size=300");
        var middle = both.Width / 2;
        var (tall, small) = (Count(both, 0, middle).Red, Count(both, middle).Red);
        Assert.InRange(tall / (float)small, 1.8f, 2.2f);
    }

    [PictureFact]
    public void Compare_shows_what_is_not_committed_and_marks_it()
    {
        Assert.Contains("no difference", game.Call("compare", "box").Text);
        game.Write("assets/box.mesh", TestGame.Box(front: "green"));
        try
        {
            var answer = game.Call("compare", "box", "view=front", "size=200");
            Assert.False(answer.Failed, answer.Text);
            Assert.Contains("1 red -> green", answer.Text);
            using var picture = Image.Load<Rgba32>(answer.Pictures[0]);
            var (red, _, magenta) = Count(picture);
            Assert.True(red > 2000 && magenta > 2000, $"{red} red, {magenta} magenta");
            Assert.Empty(game.Call("compare", "box", "words=1").Pictures);
        }
        finally { game.Write("assets/box.mesh", TestGame.Box()); }
    }

    [PictureFact]
    public void A_rigged_mesh_is_drawn_and_a_call_that_can_not_be_done_says_why()
    {
        game.Write("assets/figure.mesh", TestGame.Rigged());
        using (var figure = game.Picture("look", "figure", "size=200")) Assert.True(Count(figure).Red > 0);
        var wrong = game.Call("look", "figure", "clip=jump");
        Assert.True(wrong.Failed);
        Assert.Contains("nod", wrong.Text);
        Assert.Contains("box", game.Call("look", "bo").Text);
        Assert.True(game.Call("look", "box@nowhere").Failed);
    }
}
