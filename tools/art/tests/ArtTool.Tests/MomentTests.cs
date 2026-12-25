//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Moments of a running game, whose game is a script: it copies a film made here to where it is told to, and
//  notes that it ran.
//

using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class MomentTests : IDisposable
{
    private const int Width = 320, Height = 180;
    private readonly TestGame _game = new();

    public MomentTests()
    {
        _game.Write("art.cfg", """
            [vfx]
            guide = guide.md
            owner = box

            [vfx moment:pop]
            group = pops

            [moments]
            run = game.cmd --background
            build = build.cmd
            """);
        _game.Write("guide.md", """
            | Colour | | Family | Kept for |
            |---|---|---|---|
            | `gold` | `#FFC040` | gold | pops |

            | Group | Seen from | Size, least - most | Stands, least - most | Gone after | Hides at most | Approved | Judged |
            |---|---|---|---|---|---|---|---|
            | pops | 10 m, 30 m | 1 - 3 bodies | open | 2 s | open | none | open |
            """);
        _game.Write("src/pop.cs", "// draws it");
        _game.Write("game.cmd", "@echo off\r\necho %* >> \"%~dp0runs.txt\"\r\nif exist \"%~dp0broken\" (echo [ERROR] moments: no moment 'pop': jump, land& exit /b 1)\r\nxcopy /q /y \"%~dp0film\" \"%~3\" >nul\r\n");
        _game.Write("build.cmd", "@echo off\r\necho x >> \"%~dp0builds.txt\"\r\ntype nul >> \"%~dp0game.cmd\"\r\nif exist \"%~dp0wrong\" (echo pop.cs: error CS1002& exit /b 1)\r\n");
        Film(40);
    }

    public void Dispose() => _game.Dispose();

    // A square of gold beside an owner of 40 x 40 pixels, from 10 m, for two of three pictures.
    private void Film(int size, string plays = "")
    {
        var folder = Path.Combine(_game.Root, "film");
        Directory.CreateDirectory(folder);
        void Draw(string name, Rgba32 owner, int gold)
        {
            using var picture = new Image<Rgba32>(Width, Height, new Rgba32(40, 90, 40));
            for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                    if (x is >= 100 and < 140 && y is >= 80 and < 120) picture[x, y] = owner;
                    else if (x >= 160 && x < 160 + gold && y >= 80 && y < 80 + gold) picture[x, y] = new Rgba32(255, 192, 64);
            picture.SaveAsPng(Path.Combine(folder, name + ".png"));
        }
        (float At, int Size)[] steps = [(0.05f, size), (0.1f, size), (0.4f, 0)];
        foreach (var (at, now) in steps)
        {
            var name = FormattableString.Invariant($"pop-10m-{at * 1000f:0000}");
            Draw(name, new Rgba32(200, 40, 40), now);
            Draw(name + "-bare", new Rgba32(200, 40, 40), 0);
            Draw(name + "-owner", new Rgba32(255, 0, 255), 0);
        }
        float all = Width * Height, seen = size * size / all, owner = 1600 / all;
        _game.Write("film/facts.json", FormattableString.Invariant($$"""
            { "place": "field", "notes": [], "effects": {}, "moments": { "pop": { "came": true, "peak": 0, "peak_at": 0, "trails": 0, "gone": 0, "loops": false, "dropped": 0, "effects": { {{plays}} },
              "views": { "10m": { "largest": {{seen}}, "largest_at": 0.05, "stands": 0.3, "sum": {{seen * 0.35f}}, "seen_until": 0.35, "owner": {{owner}}, "times_owner": {{seen / owner}}, "hides": 0, "white": 0, "middle": 0, "before": 0,
                "course": [[0.0167, 0, 0], [0.05, {{seen}}, 0], [0.1, {{seen}}, 0], [0.35, {{seen}}, 0], [0.4, 0, 0]],
                "pictures": [{{string.Join(", ", steps.Select(s => FormattableString.Invariant($$"""{ "at": {{s.At}}, "file": "", "seen": {{s.Size * s.Size / all}}, "owner": {{owner}}, "covers": 0, "white": 0, "middle": 0, "box": [0, 0, 1, 1] }""")))}}] } } } } }
            """));
    }

    private int Runs(string of = "runs.txt") => File.Exists(Path.Combine(_game.Root, of)) ? File.ReadAllLines(Path.Combine(_game.Root, of)).Length : 0;

    // The game is another one: a source is newer than its build.
    private void Change(int size)
    {
        Film(size);
        File.SetLastWriteTimeUtc(_game.Write("src/pop.cs", $"// draws it, {size}"), DateTime.UtcNow.AddSeconds(5));
    }

    [WindowsFact]
    public void A_moment_is_filmed_once_and_laid_out_like_an_effect()
    {
        var answer = _game.Call("look", "moment:pop");
        Assert.False(answer.Failed, answer.Text);
        Assert.StartsWith("10 m: largest 1.0 x its owner (2.778 % of the picture) at 50 ms, stands 300 ms", answer.Text);
        Assert.Contains("gone after 367 ms", answer.Text);
        Assert.Contains("drawn by the game's code", answer.Text);
        Assert.Contains("from the build of 20", answer.Text);
        Assert.DoesNotContain("NOT the game", answer.Text);
        using var sheet = Image.Load<Rgba32>(Assert.Single(answer.Pictures));
        var gold = 0;
        for (var y = 0; y < sheet.Height; y++)
            for (var x = 0; x < sheet.Width; x++)
                if (sheet[x, y] is { R: > 230, G: > 170 and < 210, B: < 90 }) gold++;
        Assert.InRange(gold, 3000, 200000);

        // The same game, the same film.
        Assert.False(_game.Call("look", "moment:pop", "frame=50").Failed);
        Assert.Equal(1, Runs());
        Assert.Contains("--moments-of pop", File.ReadAllText(Path.Combine(_game.Root, "runs.txt")));
    }

    [WindowsFact]
    public void A_change_is_built_filmed_and_held_against_the_film_before()
    {
        Assert.Contains("no earlier film", _game.Call("compare", "moment:pop").Text);
        Assert.False(_game.Call("look", "moment:pop").Failed);
        var builds = Runs("builds.txt");
        Change(24);
        var old = _game.Call("look", "moment:pop", "build=false");
        Assert.Contains("NOT the game as it is now: src/pop.cs is newer", old.Text);
        Assert.Equal(builds, Runs("builds.txt"));
        Change(24);
        var answer = _game.Call("compare", "moment:pop");
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal(builds + 1, Runs("builds.txt"));
        Assert.Single(answer.Pictures);

        Change(60);
        answer = _game.Call("compare", "moment:pop");
        Assert.Contains("clearly stronger; the pictures differ in", answer.Text);
        Assert.Contains("without the effects in 0.00 %", answer.Text);

        _game.Write("wrong", "");
        Change(30);
        answer = _game.Call("look", "moment:pop");
        Assert.True(answer.Failed);
        Assert.Contains("does not build", answer.Text);
        Assert.Contains("error CS1002", answer.Text);
    }

    [WindowsFact]
    public void Check_holds_it_to_its_group_and_says_what_it_does_not_know()
    {
        Assert.Contains("moment:pop: nothing broken", _game.Call("check", "moment:pop").Text);
        Change(20);
        var text = _game.Call("check", "moment:pop").Text;
        Assert.Contains("too small from 10 m: size 0.25 x its owner, the least is 1.0 x its owner", text);
        Assert.Contains("shapes and colours of what the game's code draws, and that is all of it", text);
        Assert.Contains("how it is from 30 m, where its group is judged: the film has no such view", text);

        // Of the effects it plays, the files are judged too.
        _game.Write("assets/spark.vfx3d", "version 1\nemitter \"e\" { looping #false; startColor \"#123456\"; emission { burst { time 0; count 1 } } renderer { silhouette octagon } }\n");
        Film(50, """ "spark": { "plays": 2, "peak": 1, "first": 0, "last": 0.2 }, "lost": { "plays": 1, "peak": 1, "first": 0, "last": 0.2 } """);
        File.SetLastWriteTimeUtc(_game.Write("src/pop.cs", "// plays it"), DateTime.UtcNow.AddSeconds(9));
        text = _game.Call("check", "moment:pop").Text;
        Assert.Contains("plays spark (2 times), lost", text);
        Assert.Contains("spark: colours the palette doesn't have: e #123456", text);
        Assert.Contains("lost, which it plays: its file is not in the game's sources", text);
    }

    // The walker of ClipFaultsTests as the game would have played him: over the ground at a pace of its own.
    private void Take(string hips, bool motion = true)
    {
        _game.Write("assets/walker.mesh", MotionTests.Figure("    clip walk \"walker/walk.anim\"\n"));
        _game.Write("assets/walker/walk.anim", ClipFaultsTests.Walk());
        _game.Write("film/chase-walker.anim", ClipFaultsTests.Walk("loop=#false travels=#true", more: ("Hips", hips)));
        var path = Path.Combine(_game.Root, "film/facts.json");
        var facts = JsonNode.Parse(File.ReadAllText(path))!;
        var chase = facts["moments"]!["pop"]!.DeepClone();
        (chase["motion"], chase["takes"]) = (motion, new JsonArray(new JsonObject { ["mesh"] = "people/walker", ["file"] = "chase-walker.anim", ["from"] = 0, ["seconds"] = 1, ["note"] = "" }));
        facts["moments"]!["chase"] = chase;
        File.WriteAllText(path, facts.ToJsonString());
        foreach (var picture in Directory.GetFiles(Path.Combine(_game.Root, "film"), "pop-*.png")) File.Copy(picture, picture.Replace("pop-", "chase-", StringComparison.Ordinal), true);
        File.SetLastWriteTimeUtc(_game.Write("src/pop.cs", $"// {hips}"), DateTime.UtcNow.AddSeconds(5));
    }

    // His clip is sound; what the game does with it isn't.
    [WindowsFact]
    public void A_take_shows_the_slide_that_no_clip_has()
    {
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1");
        Assert.StartsWith("walker:walk: nothing broken", _game.Call("check", "walker:walk", "through=false").Text);
        var text = _game.Call("check", "walker:moment:chase", "through=false").Text;
        Assert.StartsWith("walker:moment:chase: nothing broken", text);
        Assert.Contains("not known: how high the ground is under him", text);
        Assert.Equal(1, Runs());
        Assert.Contains("--moments-of chase", File.ReadAllText(Path.Combine(_game.Root, "runs.txt")));

        // Faster than his feet go, though the clip is another's to plant.
        File.AppendAllText(Path.Combine(_game.Root, "art.cfg"), "\n[motion]\nfeet = game\n");
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1.3");
        var answer = _game.Call("check", "walker:moment:chase", "through=false");
        Assert.Equal(1, answer.Code);
        Assert.Contains("foot slides 1", answer.Text);
        Assert.Contains("filmed just now from the build of", answer.Text);
        Assert.Contains("foot slides", _game.Call("compare", "walker", "clip=moment:chase", "words=true").Text);
        Assert.Contains("a foot slides 1", _game.Call("look", "walker", "clip=moment:chase", "neighbour=walk").Text);
        Assert.Contains("1 clip", _game.Call("rig", "walker", "clip=moment:chase", "picture=false").Text);

        // So fast from halfway on that every foot flies past while the other is in the air: that is no step.
        Take("t 0 0 -0.06 0; t 15 0 -0.06 0.5; t 30 0 -0.06 1.5");
        Assert.Matches(@"foot slides \d\d", _game.Call("check", "walker:moment:chase", "through=false").Text);

        // Drawn at the server's ticks: none in one frame, two in the next.
        Take("t 0 0 -0.06 0; " + string.Join("; ", Enumerable.Range(1, 30).Select(f => FormattableString.Invariant($"t {f} 0 -0.06 {(f + 1) / 2 * 2 / 30f:0.###}"))));
        text = _game.Call("check", "walker:moment:chase", "through=false").Text;
        Assert.Contains("he goes over the ground in jerks, 0 to 7 cm a frame", text);
        // ... and so on one with other bones.
        _game.Write("assets/giant.mesh", MotionTests.Figure("", 1.4f));
        text = _game.Call("check", "giant:moment:chase", "through=false").Text;
        Assert.Contains("another skeleton", text);
        Assert.Contains("he goes over the ground in jerks", text);

        // In a leap: nothing slid, and nothing was measured.
        Take("t 0 0 0 0; t 30 0 1 1.3");
        Assert.Contains("not known: whether his feet slide from frame 0 to 30", _game.Call("check", "walker:moment:chase", "through=false").Text);

        // Up a step: where the ground is, his feet say.
        Take("t 0 0 -0.06 0; t 13 0 -0.06 0.433; t 17 0 0.24 0.567; t 30 0 0.24 1");
        text = _game.Call("check", "walker:moment:chase", "through=false").Text;
        Assert.Contains("it isn't level where he goes", text);
        Assert.DoesNotContain("foot stands", text);
    }

    // Takes in a folder without facts.json, as a round that was ended early leaves them: found by their names.
    [WindowsFact]
    public void Takes_that_lie_in_a_folder_alone_are_read_by_their_names()
    {
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1");
        var alone = Directory.CreateDirectory(Path.Combine(_game.Root, "alone")).FullName;
        foreach (var moment in new[] { "chase", "chase_on" }) File.Copy(Path.Combine(_game.Root, "film/chase-walker.anim"), Path.Combine(alone, $"{moment}-walker.anim"));
        Assert.StartsWith("walker:moment:chase@alone: nothing broken", _game.Call("check", "walker:moment:chase@alone", "through=false").Text);
        var both = _game.Call("check", "walker:moment:chase*@alone", "through=false").Text;
        Assert.Contains("chase_on", both + _game.Call("check", "walker:moment:chase*@alone", "through=false", "all=true").Text);
        Assert.Contains("<moment>-<mesh>.anim", _game.Call("check", "walker:moment:chase@assets", "through=false").Text);
    }

    // A game that is told whom to film: walker goes as fast as his feet do, runner slides. Whom it was started for is in runs.txt.
    private void Told()
    {
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1", motion: false);
        _game.Write("assets/runner.mesh", MotionTests.Figure(""));
        var (film, other) = (Path.Combine(_game.Root, "film"), Path.Combine(_game.Root, "film-runner"));
        Directory.CreateDirectory(other);
        foreach (var file in Directory.GetFiles(film)) File.Copy(file, Path.Combine(other, Path.GetFileName(file)), true);
        _game.Write("film-runner/chase-runner.anim", ClipFaultsTests.Walk("loop=#false travels=#true", more: ("Hips", "t 0 0 -0.06 0; t 30 0 -0.06 1.3")));
        _game.Write("film-runner/facts.json", File.ReadAllText(Path.Combine(other, "facts.json")).Replace("people/walker", "people/runner", StringComparison.Ordinal).Replace("chase-walker", "chase-runner", StringComparison.Ordinal));
        _game.Write("game.cmd", "@echo off\r\necho %* >> \"%~dp0runs.txt\"\r\nset from=film\r\nif exist \"%~dp0film-%~2\" set from=film-%~2\r\nxcopy /q /y \"%~dp0%from%\" \"%~4\" >nul\r\n");
        _game.Write("art.cfg", "[moments]\nrun = game.cmd --as {mesh}\nbuild = build.cmd\n");
    }

    private string Log => File.ReadAllText(Path.Combine(_game.Root, "runs.txt"));

    [WindowsFact]
    public void A_moment_is_filmed_with_the_mesh_its_take_is_asked_for()
    {
        Told();
        Assert.StartsWith("walker:moment:chase: nothing broken", _game.Call("check", "walker:moment:chase", "through=false").Text);
        Assert.Contains("--as walker --moments", Log);
        // The same moment of another one is another film, and each keeps its own.
        Assert.Contains("foot slides", _game.Call("check", "runner:moment:chase", "through=false").Text);
        Assert.Contains("--as runner --moments", Log);
        Assert.StartsWith("WALKER:moment:chase: nothing broken", _game.Call("check", "WALKER:moment:chase", "through=false").Text);
        var both = _game.Call("check", "walker:moment:chase,runner:moment:chase", "through=false").Text;
        Assert.Contains("nothing broken, ", both);
        Assert.Contains("runner:moment:chase", both);
        Assert.True(Runs() == 2, Log);
        // Two in one second, and an underscore on the way there: each film still lies in the game's folder.
        Assert.All(File.ReadAllLines(Path.Combine(_game.Root, "runs.txt")), line => Assert.Contains(Path.Combine(_game.Root, ".noz"), line));

        // Wherever a clip is named, also as another one moved in it.
        Assert.False(_game.Call("rig", "runner", "clip=moment:chase", "picture=false").Failed);
        Assert.False(_game.Call("rig", "runner", "view=weights", "bone=Hips", "clip=moment:chase", "frame=12", "picture=false").Failed);
        Assert.Contains("foot slides", _game.Call("check", "walker:runner:moment:chase", "through=false").Text);
        Assert.StartsWith("walker moment:chase against runner:moment:chase:", _game.Call("compare", "walker", "clip=moment:chase", "with=runner:moment:chase", "words=true").Text);
        Assert.StartsWith("walker moment:chase against runner's:", _game.Call("compare", "walker", "clip=moment:chase", "with=runner", "words=true").Text);
        Assert.Equal(2, Runs());
    }

    [WindowsFact]
    public void A_moment_told_whom_to_film_is_refused_without_a_mesh()
    {
        Told();
        foreach (var call in new[] { "look", "check", "compare" })
        {
            var answer = _game.Call(call, "moment:chase");
            Assert.True(answer.Failed);
            Assert.Contains(": of which mesh?", answer.Text);
            Assert.Contains("`check zebra:moment:chase`", answer.Text);
        }
        Assert.Contains("of which mesh?", _game.Call("look", "moment:chase@before").Text);
        Assert.Contains("no mesh", _game.Call("look", "nobody:moment:chase").Text);
        Assert.Equal(0, Runs());

        // And a line without {mesh} takes none.
        _game.Write("art.cfg", "[moments]\nrun = game.cmd --as walker\n");
        Assert.Contains("has no {mesh}", _game.Call("look", "walker:moment:chase").Text);
        Assert.False(_game.Call("look", "moment:chase").Failed);
        Assert.Equal(1, Runs());
    }

    [WindowsFact]
    public void The_pictures_of_a_moment_are_of_the_mesh_named_too()
    {
        Told();
        var answer = _game.Call("look", "walker:moment:pop");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("walker_pop", Assert.Single(answer.Pictures));
        answer = _game.Call("look", "walker:moment:pop,runner:moment:pop");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("walker:moment:pop, 10 m:", answer.Text);
        Assert.Contains("runner:moment:pop, 10 m:", answer.Text);
        Assert.Contains("walker:moment:chase, 10 m:", _game.Call("look", "walker:moment:*").Text);
        Assert.Equal(2, Runs());
    }

    // What is kept: runner's films of the build before are none of walker's.
    [WindowsFact]
    public void The_film_before_is_of_the_same_mesh()
    {
        Told();
        Assert.False(_game.Call("check", "runner:moment:chase", "through=false").Failed);
        File.SetLastWriteTimeUtc(_game.Write("src/pop.cs", "// anew"), DateTime.UtcNow.AddSeconds(9));
        Assert.False(_game.Call("check", "walker:moment:chase", "through=false").Failed);
        Assert.Contains("no earlier film of `chase` with `walker`", _game.Call("compare", "walker", "clip=moment:chase", "words=true").Text);
        Assert.Contains("no earlier film of `pop` with `walker`", _game.Call("compare", "walker:moment:pop", "words=true").Text);
        var answer = _game.Call("compare", "runner", "clip=moment:chase", "words=true");
        Assert.False(answer.Failed, answer.Text);

        // A film by its folder is whose it is.
        var film = Directory.GetDirectories(Path.Combine(_game.Root, ".noz/art/moments")).First(f => File.ReadAllText(Path.Combine(f, "film.json")).Contains("\"runner\"", StringComparison.Ordinal));
        Assert.Contains("is of `runner`, not of `walker`", _game.Call("check", $"walker:moment:chase@{film}", "through=false").Text);
        Assert.Contains("foot slides", _game.Call("check", $"runner:moment:chase@{film}", "through=false").Text);
    }

    // The game draws whom it likes: walker's take is nobody else's.
    [WindowsFact]
    public void A_game_that_films_another_one_than_it_was_told_is_said_so()
    {
        Told();
        _game.Write("assets/third.mesh", MotionTests.Figure(""));
        var answer = _game.Call("check", "third:moment:chase", "through=false");
        Assert.True(answer.Failed);
        Assert.Contains("the game was started for `third`", answer.Text);
        Assert.Contains("only of walker", answer.Text);
    }

    // So many of one mesh are kept: a round over others throws none of them away.
    [WindowsFact]
    public void Films_of_other_meshes_push_none_out()
    {
        Told();
        Assert.False(_game.Call("check", "runner:moment:chase", "through=false").Failed);
        var folder = Path.Combine(_game.Root, ".noz/art/moments");
        var first = Assert.Single(Directory.GetDirectories(folder));
        void Kept(string mesh, int n)
        {
            var to = Path.Combine(folder, $"{mesh}{n}");
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(first)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            (Reel.Read(first)! with { Folder = to, Key = $"{n}", Mesh = mesh, Filmed = DateTime.UtcNow.AddHours(-n - 1) }).Write();
        }
        for (var n = 0; n < 30; n++) Kept("walker", n);
        Assert.False(_game.Call("check", "walker:moment:chase", "through=false").Failed);
        Assert.True(Directory.Exists(first));
        Assert.Equal(1 + 24, Directory.GetDirectories(folder).Length);
    }

    [PictureFact]
    public void A_take_has_the_pictures_a_clip_has()
    {
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1.3");
        Assert.Single(_game.Call("rig", "walker", "clip=moment:chase").Pictures);
        Assert.Single(_game.Call("check", "walker:moment:chase", "through=false", "picture=true").Pictures);
    }

    [WindowsFact]
    public void A_moment_for_motion_says_which_call_shows_it()
    {
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1");
        Assert.Contains("`check walker:moment:chase`", _game.Call("look", "moment:chase").Text);
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1.1", motion: false);
        Assert.Contains("how he moved in it is a take", _game.Call("check", "moment:chase").Text);
        Assert.Contains("has no take", _game.Call("check", "walker:moment:pop").Text);
        Assert.Contains("one moment's take here", _game.Call("look", "walker", "clip=moment:*").Text);
    }

    // All the takes of a film in one call, by a pattern, also out of a folder; a moment without one is told.
    [PictureFact]
    public void Many_takes_are_checked_in_one_call()
    {
        Take("t 0 0 -0.06 0; t 30 0 -0.06 1.3");
        var facts = JsonNode.Parse(File.ReadAllText(Path.Combine(_game.Root, "film/facts.json")))!;
        facts["moments"]!["chase_on"] = facts["moments"]!["chase"]!.DeepClone();
        var idle = facts["moments"]!["chase"]!.DeepClone();
        idle.AsObject().Remove("takes");
        facts["moments"]!["chase_not"] = idle;
        File.WriteAllText(Path.Combine(_game.Root, "film/facts.json"), facts.ToJsonString());
        try
        {
            var answer = _game.Call("check", "walker:walk", "walker:moment:chase*@film", "through=false");
            Assert.Equal(1, answer.Code);
            foreach (var name in new[] { "walker:moment:chase@film: ", "walker:moment:chase_on@film: ", "walker:walk", "no take of walker in them: chase_not" }) Assert.Contains(name, answer.Text);
            Assert.Equal(Text(_game.Call("rig", "walker", "clip=moment:chase@film,moment:chase_on@film")), Text(_game.Call("rig", "walker:moment:chase*@film")));
            Assert.Contains("no moment `goal*`", _game.Call("check", "walker:moment:goal*@film").Text);
            using var sheet = _game.Picture("look", "walker", "shots=moment:chase@film:10 front close=Head; moment:chase_on:20@film left", "size=200");
            Assert.True(sheet.Width > 100);
        }
        finally { foreach (var name in new[] { "chase_on", "chase_not" }) facts["moments"]!.AsObject().Remove(name); File.WriteAllText(Path.Combine(_game.Root, "film/facts.json"), facts.ToJsonString()); }
        static string Text(Answer answer) => string.Join('\n', answer.Text.Split('\n').Where(l => !l.StartsWith("not looked at", StringComparison.Ordinal)));
    }

    [WindowsFact]
    public void What_the_game_said_is_told_when_it_made_no_film()
    {
        _game.Write("broken", "");
        var answer = _game.Call("look", "moment:pop");
        Assert.True(answer.Failed);
        Assert.Contains("the game made no film (exit code 1", answer.Text);
        Assert.Contains("no moment 'pop': jump, land", answer.Text);
        Assert.Contains("`tint` is for an effect's file", _game.Call("look", "moment:pop", "tint=#FF0000").Text);
        _game.Write("art.cfg", "[look]\n");
        Assert.Contains("art.cfg doesn't say how the game is started", _game.Call("look", "moment:pop").Text);
    }

    [PictureFact]
    public void A_moment_is_held_against_the_file_it_moves_to()
    {
        _game.Write("assets/gold.vfx3d", """
            version 1
            emitter "pop" { looping #false; duration 0.1; startLifetime 0.36; startSpeed 0; startSize 1.4; startColor "#FFC040"
              emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false } renderer { silhouette octagon } }
            """);
        var answer = _game.Call("compare", "moment:pop", "with=gold.vfx3d", "at=1.5,1,0");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("the file plays alone", answer.Text);
        Assert.Matches(@"10 m: \d+ % as large \(1.0 x its owner, the file \d", answer.Text);
        Assert.Single(answer.Pictures);
        // The other way round it is the file that is asked for.
        Assert.StartsWith("gold.vfx3d against moment:pop, filmed", _game.Call("compare", "gold.vfx3d", "with=moment:pop", "at=1.5,1,0", "words=1").Text);
    }
}

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute() { if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) Skip = "the made-up game is a .cmd"; }
}
