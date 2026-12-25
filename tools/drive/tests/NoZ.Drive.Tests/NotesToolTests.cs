//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace NoZ.Drive.Tests;

// `notes`: the notes F11 leaves in artifacts/notes (src/noz/docs/Annotate.md), listed, shown with
// their pictures and put away.
[Collection("state")]
public class NotesToolTests : IDisposable
{
    readonly string _root = TestRoots.Make();

    public NotesToolTests() =>
        Instances.StateDir = Path.Combine(Path.GetTempPath(), "drive-test-state-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
        try { Directory.Delete(Instances.StateDir, true); } catch { }
    }

    static string Make(string root, string name, string text, params int[][] boxes)
    {
        var dir = Path.Combine(root, "artifacts", "notes", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "note.md"), $"{text}\n\n## Where\n\nHere\n");
        var state = new JsonObject
        {
            ["text"] = text,
            ["place"] = "Mesh editor, orc.mesh, Animate",
            ["commit"] = "abc",
            ["marks"] = new JsonArray(boxes.Select(b => (JsonNode)new JsonObject { ["box"] = new JsonArray(b.Select(v => (JsonNode)v).ToArray()) }).ToArray()),
            ["state"] = new JsonObject { ["mode"] = "animate", ["vfx"] = null, ["modified"] = new JsonArray(), ["long"] = new string('x', 5000) },
        };
        File.WriteAllText(Path.Combine(dir, "state.json"), state.ToJsonString());
        using var image = new Image<Rgba32>(1600, 900, new Rgba32(10, 20, 30));
        image.SaveAsPng(Path.Combine(dir, "marked.png"));
        image.SaveAsPng(Path.Combine(dir, "shot.png"));
        return dir;
    }

    async Task<ToolResult> Notes(string? note = null, bool done = false)
    {
        var args = new JsonObject { ["root"] = _root };
        if (note != null) args["note"] = note;
        if (done) args["done"] = true;
        return await Driver.CallAsync("notes", args, CancellationToken.None);
    }

    [Fact]
    public async Task ListsTheOpenNotesNewestFirstWithTheirWordsAndPlace()
    {
        Assert.Contains("No open notes", (await Notes()).Texts[0]);
        Make(_root, "20261215-100000-game", "too dark");
        Make(_root, "20261215-110000-editor", "weights are bad\nhere", [10, 10, 50, 50]);
        Make(_root, ".20261215-120000-editor", "half written");
        Make(_root, Path.Combine("done", "20261214-100000-game"), "fixed long ago");
        var result = await Notes();
        var text = result.Texts[0];
        Assert.False(result.IsError);
        Assert.StartsWith("2 open notes", text);
        Assert.True(text.IndexOf("20261215-110000-editor, 1 mark", StringComparison.Ordinal) < text.IndexOf("20261215-100000-game, 0 marks", StringComparison.Ordinal));
        Assert.Contains("weights are bad\n  here\n  at: Mesh editor, orc.mesh, Animate", text);
        Assert.DoesNotContain("half written", text);
        Assert.DoesNotContain("fixed long ago", text);
    }

    [Fact]
    public async Task ShowsANoteWithItsStateInShortAndItsPictures()
    {
        Make(_root, "20261215-110000-editor", "weights are bad", [100, 100, 80, 60], [1500, 850, 90, 40]);
        Make(_root, "20261215-090000-editor", "older");
        foreach (var name in new[] { "20261215-110000-editor", "1100", "latest" })
        {
            var result = await Notes(name);
            Assert.False(result.IsError, result.Texts[0]);
            var text = result.Texts[0];
            Assert.Contains("weights are bad\n\n## Where", text);
            Assert.Contains("mode: \"animate\"", text);
            Assert.DoesNotContain("vfx:", text);
            Assert.DoesNotContain("modified:", text);
            Assert.True(text.Length < 3000);
            Assert.Equal(2, result.Images.Count);
            Assert.All(result.Images, i =>
            {
                var info = Image.Identify(i.Bytes);
                Assert.True(Math.Max(info.Width, info.Height) <= Pictures.DefaultMax);
            });
        }
        Assert.True((await Notes("2026")).IsError);             // two notes
        Assert.True((await Notes("nothing")).IsError);
    }

    [Fact]
    public async Task DoneMovesTheNoteAwayAndItCanStillBeRead()
    {
        var dir = Make(_root, "20261215-110000-editor", "weights are bad");
        Make(_root, "20261215-090000-game", "older");
        Assert.True((await Notes(done: true)).IsError);          // which one?
        Assert.False((await Notes("done 110000")).IsError);
        Assert.False(Directory.Exists(dir));
        Assert.True(File.Exists(Path.Combine(_root, "artifacts", "notes", "done", "20261215-110000-editor", "note.md")));
        Assert.Contains("(done)", (await Notes("110000")).Texts[0]);
        Assert.True((await Notes("110000", done: true)).IsError);       // not open any more
        Assert.False((await Notes("latest", done: true)).IsError);
        Assert.Contains("No open notes", (await Notes()).Texts[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchDoneMovesOnlyTheReviewedNames(bool fromShell)
    {
        const string a = "20261215-090001-game", b = "20261215-090002-editor", c = "20261215-090003-game";
        var first = Make(_root, a, "first");
        var second = Make(_root, b, "second");
        var latest = Make(_root, c, "left later");
        var result = fromShell ? await Notes($"done {b} {a}") : await Driver.CallAsync("notes",
            new JsonObject { ["root"] = _root, ["done"] = true, ["names"] = new JsonArray(b, a) }, CancellationToken.None);
        Assert.False(result.IsError, result.Texts[0]);
        Assert.Contains("2 reviewed notes. 1 open", result.Texts[0]);
        Assert.False(Directory.Exists(first));
        Assert.False(Directory.Exists(second));
        Assert.True(Directory.Exists(latest));
        Assert.Contains("(done)", (await Notes(a)).Texts[0]);
        Assert.Contains("(done)", (await Notes(b)).Texts[0]);
    }

    [Fact]
    public async Task BatchDoneValidatesEveryNameBeforeMovingAnything()
    {
        const string a = "20261215-090001-game", b = "20261215-090002-game";
        var first = Make(_root, a, "first");
        var second = Make(_root, b, "second");
        foreach (var bad in new[] { a, "latest", "090002", "missing" })
        {
            var result = await Notes($"done {a} {bad}");
            Assert.True(result.IsError);
            Assert.Contains("Nothing moved", result.Texts[0]);
        }
        var ambiguous = await Driver.CallAsync("notes",
            new JsonObject { ["root"] = _root, ["names"] = new JsonArray(a, b) }, CancellationToken.None);
        Assert.True(ambiguous.IsError);
        Assert.True(Directory.Exists(first));
        Assert.True(Directory.Exists(second));
    }

    // The user plays in the main checkout; the agent asks from a worktree of it.
    [Fact]
    public async Task AWorktreeListsItsMainCheckoutsNotesToo()
    {
        var main = TestRoots.Make();
        try
        {
            Directory.CreateDirectory(Path.Combine(main, ".git", "worktrees", "fix"));
            File.WriteAllText(Path.Combine(_root, ".git"), $"gitdir: {Path.Combine(main, ".git", "worktrees", "fix").Replace('\\', '/')}\n");
            Make(main, "20261215-110000-game", "in the main one");
            Make(_root, "20261215-100000-game", "in the worktree");
            var text = (await Notes()).Texts[0];
            Assert.Contains($"20261215-110000-game (in {main})", text);
            Assert.Contains("20261215-100000-game, 0 marks", text);
            Assert.Equal(2, (await Notes("110000", done: true)).Texts[0].Split("artifacts").Length);
            Assert.True(Directory.Exists(Path.Combine(main, "artifacts", "notes", "done", "20261215-110000-game")));
        }
        finally { Directory.Delete(main, true); }
    }

    [Fact]
    public void AMarksCloseUpHasRoomAroundItAndStaysInThePicture()
    {
        var small = Driver.MarkArea(new Rectangle(800, 450, 10, 10), 1600, 900);
        Assert.True(small.Width >= 160 && small.Contains(new Rectangle(800, 450, 10, 10)));
        var corner = Driver.MarkArea(new Rectangle(1590, 890, 10, 10), 1600, 900);
        Assert.True(corner.Right <= 1600 && corner.Bottom <= 900 && corner.Contains(new Rectangle(1590, 890, 10, 10)));
        Assert.Equal(new Rectangle(0, 0, 1600, 900), Driver.MarkArea(new Rectangle(0, 0, 1600, 900), 1600, 900));
    }

    [Fact]
    public void TheShellTakesWords()
    {
        Assert.Equal("done 110000", Cli.ParseArgs(Driver.Find("notes")!, ["done", "110000"])["note"]!.GetValue<string>());
        Assert.Null(Cli.ParseArgs(Driver.Find("notes")!, [])["note"]);
    }
}
