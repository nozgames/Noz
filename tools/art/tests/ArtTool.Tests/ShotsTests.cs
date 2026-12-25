//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Pictures asked for one by one: how the words are read, and that each is on the sheet.
//

using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class ShotsTests(TestGame game) : IClassFixture<TestGame>
{
    private static Ask[] Read(params string[] words) => Ask.Of(new Args(Args.FromWords(Look.Call, ["box", .. words]), ""));

    [Fact]
    public void Each_has_its_own_view_moment_and_place()
    {
        Assert.Equal(["front", "right near:0.2,1,0,0.1", "run 4 left LeftHand", "lion:run 7.5 front34", "run 3 40/10"],
            Read("shots=front; right close=near:0.2,1,0,0.1; run:4 left close=LeftHand; lion:run:7.5; run:3@40/10").Select(a => a.Label.Replace("40,10", "40/10")));
        Assert.Equal(["run 4 left", "D:/clips/throw.fbx 14 front34", "run@HEAD~3 2 back"], Read("clip=run:4@left,D:/clips/throw.fbx:14,run@HEAD~3:2@back").Select(a => a.Label));
        Assert.Equal(["front34 Head plain", "back"], Read("shots=front34 light=plain close=Head; back").Select(a => a.Label));
        // A place without its words is one all the same.
        Assert.Equal(["run 4 back near:0.2,1,0,0.1", "run 4 back near:0.2,1,0,0.1", "front near:0,1,0 x>0.1"], Read("shots=run:4 back near:0.2,1,0,0.1; run:4 back 0.2,1,0,0.1; 0,1,0 front x>0.1").Select(a => a.Label));
        Assert.Equal(["inside 6 back"], Read("shots=inside:6 back").Select(a => a.Label));
        // Several frames; a take out of a film's folder, whichever stands first; a version behind the frame.
        Assert.Equal(["run 4 left", "run 9 left", "run 14.5 left"], Read("shots=run:4,9,14.5 left").Select(a => a.Label));
        Assert.Equal(["moment:chase@films/a 30 front LeftHand", "moment:chase@films/a 30 front34", "moment:chase@films/a 30 left", "moment:chase 30 left", "run@HEAD~2 4 front34"],
            Read("shots=moment:chase@films/a:30 front close=LeftHand; moment:chase:30@films/a; moment:chase@films/a:30@left; moment:chase:30@left; run:4@HEAD~2").Select(a => a.Label));
        // A whole clip, also another mesh's, is no moment.
        Assert.Empty(Read("clip=run"));
        Assert.Empty(Read("clip=lion:run,walk@HEAD~3"));
        Assert.Contains("close=near:", Assert.Throws<ArtException>(() => Read("shots=run:4 back Head")).Message);
        Assert.Contains("no clip:frame", Assert.Throws<ArtException>(() => Read("shots=front; nowhere")).Message);
        Assert.Throws<ArtException>(() => Read("shots=front", "clip=run"));
    }

    // A game's own set by one word, what the call says itself first; and another team's colours, as small as from afar.
    [PictureFact]
    public void A_named_set_and_a_dress_are_the_games()
    {
        Assert.Equal(["12m front", "back"], Read("shots=front 12m; back").Select(a => a.Label));
        var cfg = Path.Combine(game.Root, "art.cfg");
        var before = File.Exists(cfg) ? File.ReadAllText(cfg) : "";
        game.Write("art.cfg", before + "\n[shots card]\nshots = front; front 12m\ndress = own, other\n[shots wrong]\nshots = front\nshoes = 3\n[dress other]\nre* = green\n");
        try
        {
            using var sheet = game.Picture("look", "box", "shots=card", "size=200");
            (int Red, int Green) In(int from, int to)
            {
                var (red, green) = (0, 0);
                for (var y = from; y < to; y++)
                    for (var x = 0; x < sheet.Width; x++)
                        if (sheet[x, y] is var p) { if (p.R > 60 && p.R > p.G * 2) red++; if (p.G > 60 && p.G > p.R * 2) green++; }
                return (red, green);
            }
            Assert.True(In(0, 200).Red > 2000, $"{In(0, 200)}");
            Assert.True(In(230, 420).Red == 0 && In(230, 420).Green > 2000, $"{In(230, 420)}");
            using (var one = game.Picture("look", "box", "shots=card", "dress=own", "size=200")) Assert.True(one.Height < sheet.Height * 0.7f);
            Assert.Contains("look has no `shoes`", game.Call("look", "box", "shots=wrong").Text);
            Assert.Contains("no [dress green]", game.Call("look", "box", "dress=green").Text);
        }
        finally { game.Write("art.cfg", before); }
    }

    [PictureFact]
    public void They_stand_on_one_sheet_and_a_version_before_above()
    {
        using (var sheet = game.Picture("look", "box", "shots=front; back; front close=near:0,1,0.5,0.3", "size=200"))
        {
            int[] red = [0, 0, 0];
            for (var y = Sheet.Band; y < sheet.Height; y++)
                for (var x = 0; x < sheet.Width; x++)
                    if (sheet[x, y] is var p && p.R > 60 && p.R > p.G * 2) red[Math.Min(x * 3 / sheet.Width, 2)]++;
            Assert.True(red[0] > 1000 && red[2] > 1000, string.Join(", ", red));
        }
        Assert.Contains("no difference", game.Call("compare", "box", "shots=front; back").Text);
        game.Write("assets/box.mesh", TestGame.Box(front: "green"));
        try
        {
            var answer = game.Call("compare", "box", "shots=front; front close=near:0,1,0.5,0.3", "size=200");
            Assert.False(answer.Failed, answer.Text);
            using var both = Image.Load<Rgba32>(Assert.Single(answer.Pictures));
            int Red(int from, int to) => Enumerable.Range(from, to - from).Sum(y => Enumerable.Range(0, both.Width).Count(x => both[x, y].R > 60 && both[x, y].R > both[x, y].G * 2));
            Assert.True(Red(0, both.Height / 2) > 2000 && Red(both.Height / 2 + Sheet.Band, both.Height) == 0);
        }
        finally { game.Write("assets/box.mesh", TestGame.Box()); }
    }
}
