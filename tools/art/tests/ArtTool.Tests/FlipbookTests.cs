//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  film=true: a page that plays by itself, with every frame of both clips in it, and the sheet of dots.
//

using System.Text.Json;
using System.Text.RegularExpressions;
using NoZ.Art;
using SixLabors.ImageSharp;
using Xunit;

namespace ArtTool.Tests;

public sealed class FlipbookTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public FlipbookTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/juggler.mesh"))) return;
        game.Write("assets/juggler.mesh", MotionTests.Figure("    clip wave \"juggler/wave.anim\"\n    clip go \"juggler/go.anim\"\n    clip pose \"juggler/pose.anim\"\n"));
        game.Write("assets/juggler/wave.anim", MotionTests.Clip("fps=30 end=20 loop=#true", ("RightArm", "r 0 0 0 0; r 5 -150 0 0; r 20 0 0 0")));
        game.Write("assets/juggler/go.anim", MotionTests.Clip("fps=60 end=60", ("Hips", "t 0 0 0 0; t 60 0 0 3"), ("LeftArm", "r 0 0 0 0; r 60 -90 0 0")));
        game.Write("assets/juggler/pose.anim", MotionTests.Clip("fps=30 end=30", ("Hips", "t 0 0 0 0")));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a juggler");
    }

    private (string Path, JsonElement Data) Film(Answer answer)
    {
        Assert.False(answer.Failed, answer.Text);
        var path = Regex.Match(answer.Text, @"film: (.+?\.html)").Groups[1].Value;
        var page = File.ReadAllText(path);
        Assert.DoesNotContain("http", page);        // nothing is loaded
        var data = Regex.Match(page, @"^const film = (.+);\r?$", RegexOptions.Multiline).Groups[1].Value;
        return (path, JsonDocument.Parse(data).RootElement);
    }

    [Fact]
    public void Two_clips_are_one_page_with_every_frame_at_thirty_a_second_and_a_sheet_beside()
    {
        var answer = _game.Call("look", "juggler", "clip=wave,go", "film=true", "size=120");
        var (_, film) = Film(answer);
        var clips = film.GetProperty("clips").EnumerateArray().ToArray();
        Assert.Equal(["wave", "go"], clips.Select(c => c.GetProperty("name").GetString()));
        Assert.Equal([21, 31], clips.Select(c => c.GetProperty("frames").GetArrayLength()));
        Assert.Equal("60", clips[1].GetProperty("frames")[30].GetString());         // called as in its own file
        Assert.True(clips[0].GetProperty("loop").GetBoolean());
        // The camera goes along with the one that travels, three metres.
        Assert.Equal(3f, clips[1].GetProperty("shifts")[30][2].GetSingle(), 2);
        var cells = film.GetProperty("cells").EnumerateArray().ToArray();
        Assert.Equal(4, cells.Length);                                              // two views
        foreach (var cell in cells)
        {
            Assert.Equal(clips[cell.GetProperty("clip").GetInt32()].GetProperty("frames").GetArrayLength(), cell.GetProperty("frames").GetArrayLength());
            using var image = Image.Load(Convert.FromBase64String(cell.GetProperty("frames")[0].GetString()!));
            Assert.Equal((cell.GetProperty("wide").GetInt32(), 120), (image.Width, image.Height));
        }
        Assert.True(File.Exists(Assert.Single(answer.Pictures)));
        Assert.Contains("a dot every 1/30 s", answer.Text);
    }

    // In the program that stays a film is asked for on a thread that isn't the engine's: alone, and beside others.
    [Fact]
    public void The_program_that_stays_films_too()
    {
        string[][] calls = [["look", "juggler", "clip=wave,go", "film=true", "size=120"], ["compare", "juggler", "clip=wave", "with=go", "film=true", "size=120"], ["look", "juggler", "clip=go", "film=true", "size=120"]];
        try
        {
            var alone = _game.Art(calls[0]);
            Assert.True(alone.Code == 0, alone.Text);
            Assert.Matches(@"film: .+?\.html", alone.Text);
            var asked = calls.Select(c => Task.Factory.StartNew(() => _game.Art(c), TaskCreationOptions.LongRunning)).ToArray();
            Assert.True(Task.WaitAll(asked, TimeSpan.FromMinutes(2)), "a film has no answer");
            Assert.All(asked, a => { Assert.True(a.Result.Code == 0, a.Result.Text); Assert.Matches(@"film: .+?\.html", a.Result.Text); });
        }
        finally { _game.Art("stop"); }
    }

    [Fact]
    public void Compare_films_two_versions_and_a_stretch_of_them()
    {
        var (_, film) = Film(_game.Call("compare", "juggler", "clip=wave", "with=go", "film=true", "frame=3,12", "size=120", "view=right"));
        var clips = film.GetProperty("clips").EnumerateArray().ToArray();
        Assert.Equal(["go", "wave"], clips.Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(("3", "12", 10), (clips[1].GetProperty("frames")[0].GetString(), clips[1].GetProperty("frames")[9].GetString(), clips[1].GetProperty("frames").GetArrayLength()));
        Assert.Equal(2, film.GetProperty("cells").GetArrayLength());
    }

    [Fact]
    public void What_does_not_move_or_is_no_clip_makes_no_film()
    {
        Assert.Contains("nothing moves in it", _game.Call("look", "juggler", "clip=pose", "film=true").Text);
        Assert.Contains("needs a `clip`", _game.Call("look", "juggler", "film=true").Text);
        Assert.Contains("the first and the last of a stretch", _game.Call("look", "juggler", "clip=wave", "film=true", "frame=3").Text);
    }

    [Fact]
    public void Clips_meet_at_a_moment_and_have_captions()
    {
        _game.Write("assets/juggler/early.anim", MotionTests.Clip("fps=30 end=20", ("RightArm", "r 0 0 0 0; r 5 -150 0 0; r 20 0 0 0")).Replace("bone", "markers {\n    marker top 5\n}\nbone", StringComparison.Ordinal));
        _game.Write("assets/juggler/late.anim", MotionTests.Clip("fps=30 end=30", ("RightArm", "r 0 0 0 0; r 12 0 0 0; r 17 -150 0 0; r 30 0 0 0")).Replace("bone", "markers {\n    marker top 17\n}\nbone", StringComparison.Ordinal));
        string[] film = ["juggler", "clip=assets/juggler/early.anim,assets/juggler/late.anim", "film=true", "size=120", "view=front"];
        var clips = Film(_game.Call("look", [.. film, "meet=top", "captions=as it was;later"])).Data.GetProperty("clips").EnumerateArray().ToArray();
        Assert.Equal(["as it was", "later"], clips.Select(c => c.GetProperty("name").GetString()));
        Assert.Equal([12, 0], clips.Select(c => c.GetProperty("waits").GetInt32()));
        clips = [.. Film(_game.Call("look", [.. film, "meet=8,10"])).Data.GetProperty("clips").EnumerateArray()];
        Assert.Equal([2, 0], clips.Select(c => c.GetProperty("waits").GetInt32()));
        Assert.Contains("no marker `hit`; it has top", _game.Call("look", [.. film, "meet=hit"]).Text);
        Assert.Contains("captions: 1 for 2 clips", _game.Call("look", [.. film, "captions=one"]).Text);
    }
}
