//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.IO.Compression;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace NoZ.Drive.Tests;

public class NoteExportTests : IDisposable
{
    const string Id = "20261216-132943-game";
    const string Raw = "my original note";
    readonly string root = TestRoots.Make();
    readonly JsonObject view = new()
    {
        ["id"] = Id, ["camera"] = "freecam 11 12 13 14 15 16", ["detailCamera"] = new JsonArray(1, 2, 3, 4, 5, 6),
        ["text"] = Raw, ["title"] = Raw, ["summary"] = "New rim", ["after"] = Id + ".png"
    };

    public void Dispose() => Directory.Delete(root, true);

    string Source(string kind = "after") =>
        Path.Combine(root, "review", kind == "after" ? "" : kind, Id + ".png");

    void AddImage(string key, byte red)
    {
        var path = Source(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var png = new Image<Rgba32>(72, 48, new Rgba32(red, 48, 12));
        png.SaveAsPng(path);
        view[key] = key == "after" ? Id + ".png" : $"{key}/{Id}.png";
    }

    async Task<ToolResult> Export(bool marks = false, string destination = "site", bool audio = false)
    {
        var manifest = new JsonObject { ["level"] = "ch1_bridge", ["views"] = new JsonArray(view.DeepClone()) };
        File.WriteAllText(Path.Combine(root, "review", "review.json"), manifest.ToJsonString());
        var args = new JsonObject { ["root"] = root, ["review"] = "review", ["out"] = destination };
        if (marks) args["marks"] = true;
        if (audio) args["audio"] = true;
        return await Driver.CallAsync("note_export", args, CancellationToken.None);
    }

    [Fact]
    public async Task SoundClipsAreOptInAndCannotCarryArbitraryChunks()
    {
        AddImage("after", 128);
        var clip = $"audio/{Id}.wav";
        var path = Path.Combine(root, "review", clip);
        view["audio"] = clip;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write("RIFF"u8); w.Write(40); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)2);
            w.Write(44100); w.Write(176400); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8); w.Write(4); w.Write(0);
        }
        Assert.False((await Export()).IsError);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "site", "views"), "*.wav"));
        Assert.False((await Export(destination: "sound", audio: true)).IsError);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(Path.Combine(root, "sound", "views", "01-mix.wav")));
        var page = File.ReadAllText(Path.Combine(root, "sound", "index.html"));
        Assert.Contains("views/01-mix.wav", page);
        Assert.Contains("media-src 'self' file:;", page);
        File.AppendAllText(path, "metadata");
        Assert.True((await Export(destination: "invalid", audio: true)).IsError);
        Assert.False(Directory.Exists(Path.Combine(root, "invalid")));
    }

    [Fact]
    public async Task ExportOnlyIncludesTheSelectedImagesAndCaptionsByDefault()
    {
        AddImage("after", 128);
        AddImage("marked", 255);
        File.WriteAllText(Path.Combine(root, "review", "index.html"), "unrelated page");
        var result = await Export();
        Assert.False(result.IsError, result.Texts[0]);
        var dir = Path.Combine(root, "site");
        var html = File.ReadAllText(Path.Combine(dir, "index.html"));
        Assert.Contains("Chapter 1", html);
        Assert.DoesNotContain("{{LEVEL}}", html);
        Assert.Contains("Note 01", html);
        Assert.Contains("New rim", html);
        foreach (var field in new[] { Raw, Id, "freecam", "detailCamera", "unrelated page", "{{REPORT}}", "01-before", "01-marked" })
            Assert.DoesNotContain(field, html);
        Assert.Equal(3, Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length);
        using var after = Image.Load<Rgba32>(Path.Combine(dir, "views", "01-after.webp"));
        Assert.Equal(new Size(72, 48), after.Size);
        Assert.Equal(new Rgba32(128, 48, 12), after[5, 5]);
        using var thumb = Image.Load<Rgba32>(Path.Combine(dir, "views", "01-thumb.webp"));
        Assert.Equal(new Size(128, 80), thumb.Size);
        var again = await Export(marks: true);
        Assert.True(again.IsError);
        Assert.Equal(html, File.ReadAllText(Path.Combine(dir, "index.html")));
    }

    [Fact]
    public async Task JoinedReviewsRenumberGalleryFramesWithoutPublishingSourcePaths()
    {
        AddImage("after", 75);
        AddImage("detail", 128);
        var json = Path.Combine(root, "review", "review.json");
        File.WriteAllText(json, new JsonObject
        {
            ["level"] = "ch1_bridge", ["views"] = new JsonArray(view.DeepClone())
        }.ToJsonString());
        var hub = Path.Combine(root, "station");
        Directory.CreateDirectory(Path.Combine(hub, "detail"));
        File.Copy(Source(), Path.Combine(hub, Id + ".png"));
        File.Copy(Source("detail"), Path.Combine(hub, "detail", Id + ".png"));
        File.Copy(Source(), Path.Combine(hub, "detail", Id + "-02.png"));
        var extra = new JsonObject { ["label"] = "Ward", ["image"] = $"detail/{Id}-02.png" };
        view["gallery"] = new JsonArray(new JsonObject { ["label"] = "Sentry", ["image"] = view["detail"]!.DeepClone() }, extra);
        var second = new JsonObject { ["level"] = "hub", ["views"] = new JsonArray(view) };
        var manifest = Path.Combine(hub, "review.json");
        File.WriteAllText(manifest, second.ToJsonString());
        var args = new JsonObject
        {
            ["root"] = root, ["review"] = "review", ["out"] = "site", ["also"] = new JsonArray("station")
        };
        var result = await Driver.CallAsync("note_export", args, CancellationToken.None);
        Assert.False(result.IsError, result.Texts[0]);
        var html = File.ReadAllText(Path.Combine(root, "site", "index.html"));
        Assert.Contains("\"level\":\"hub\"", html);
        Assert.Contains("views/02-detail-02.webp", html);
        Assert.Contains("Ward", html);
        Assert.DoesNotContain(Id, html);
        Assert.DoesNotContain(Raw, html);
        using var detail = Image.Load<Rgba32>(Path.Combine(root, "site", "views", "02-detail-02.webp"));
        Assert.Equal((byte)75, detail[2, 2].R);
        extra["image"] = "../review/" + Id + ".png";
        File.WriteAllText(manifest, second.ToJsonString());
        args["out"] = "invalid";
        Assert.True((await Driver.CallAsync("note_export", args, CancellationToken.None)).IsError);
        Assert.False(Directory.Exists(Path.Combine(root, "invalid")));
    }

    [Fact]
    public async Task MarksOptInPreservesAnnotationsAndEscapesCaptions()
    {
        AddImage("after", 200);
        AddImage("before", 50);
        AddImage("detail", 100);
        AddImage("marked", 250);
        view["title"] = "Portal </script><script>quit()</script>";
        var result = await Export(marks: true);
        Assert.False(result.IsError, result.Texts[0]);
        var dir = Path.Combine(root, "site");
        var html = File.ReadAllText(Path.Combine(dir, "index.html"));
        Assert.Contains(Raw, html);
        Assert.Contains("Portal", html);
        Assert.DoesNotContain("<script>quit()", html);
        Assert.DoesNotContain(Id, html);
        Assert.DoesNotContain("freecam", html);
        foreach (var key in new[] { "before", "after", "detail", "marked", "thumb" })
        {
            var file = $"views/01-{key}.webp";
            Assert.Contains(file, html);
            Assert.True(File.Exists(Path.Combine(dir, file)));
        }
        Assert.True(File.Exists(Source("marked")));
    }

    [Theory]
    [InlineData(false, "site.zip")]
    [InlineData(true, "nested/review.ZIP")]
    public async Task ArchiveContainsOnlyTheRequestedSiteAndNeverOverwritesIt(bool marks, string path)
    {
        AddImage("after", 200);
        AddImage("before", 50);
        AddImage("detail", 100);
        AddImage("marked", 250);
        File.WriteAllText(Path.Combine(root, "review", "private.txt"), Raw);
        var result = await Export(marks, path);
        Assert.False(result.IsError, result.Texts[0]);
        var zip = Path.Combine(root, path);
        Assert.True(File.Exists(zip), result.Texts[0]);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(zip)!, "*.tmp-*"));
        var bytes = File.ReadAllBytes(zip);
        Assert.True((await Export(!marks, path)).IsError);
        Assert.Equal(bytes, File.ReadAllBytes(zip));

        using var archive = ZipFile.OpenRead(zip);
        var expected = new List<string> { "index.html", "views/01-after.webp", "views/01-before.webp",
            "views/01-detail.webp", "views/01-thumb.webp" };
        if (marks) expected.Add("views/01-marked.webp");
        Assert.Equal(expected.Order(), archive.Entries.Select(e => e.FullName).Order());
        using var reader = new StreamReader(archive.GetEntry("index.html")!.Open());
        var html = await reader.ReadToEndAsync();
        Assert.Equal(marks, html.Contains(Raw));
        Assert.DoesNotContain(Id, html);
        Assert.DoesNotContain("freecam", html);
        foreach (var name in expected.Skip(1))
        {
            Assert.Contains(name, html);
            using var stream = archive.GetEntry(name)!.Open();
            using var image = Image.Load<Rgba32>(stream);
            if (name.EndsWith("-after.webp")) Assert.Equal(new Rgba32(200, 48, 12), image[5, 5]);
        }
    }

    [Theory]
    [InlineData("after", "../outside.png")]
    [InlineData("id", "../outside")]
    [InlineData("detail", "detail/20261216-132943-game.png")]
    [InlineData("before", "another-note.png")]
    public async Task UnexpectedOrMissingInputsNeverProduceAPartialExport(string field, string value)
    {
        AddImage("after", 10);
        view[field] = value;
        Assert.True((await Export()).IsError);
        Assert.Empty(Directory.GetDirectories(root, "site*"));
    }

    [Theory]
    [InlineData("site")]
    [InlineData("site.zip")]
    public async Task FailedDecodeLeavesNoStagingFilesOrOutput(string destination)
    {
        AddImage("after", 10);
        AddImage("detail", 11);
        File.WriteAllText(Source("detail"), "bad image");
        Assert.True((await Export(destination: destination)).IsError);
        Assert.Empty(Directory.GetFileSystemEntries(root, "site*"));
        Assert.True(File.Exists(Source()));
    }
}
