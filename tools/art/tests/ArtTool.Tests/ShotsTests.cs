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
        // A whole clip, also another mesh's, is no moment.
        Assert.Empty(Read("clip=run"));
        Assert.Empty(Read("clip=lion:run,walk@HEAD~3"));
        Assert.Contains("no clip:frame", Assert.Throws<ArtException>(() => Read("shots=front; nowhere")).Message);
        Assert.Throws<ArtException>(() => Read("shots=front", "clip=run"));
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
