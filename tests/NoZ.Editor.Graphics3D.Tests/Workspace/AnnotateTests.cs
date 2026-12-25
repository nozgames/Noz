//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Annotation mode's parts that need no window (docs/Annotate.md): the note on disk (whole
//  or not there, the person's words first, both pictures, the state), marks kept in the
//  screenshot's pixels whatever size it is shown at, and where a mark is looked under.
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class AnnotateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "noz-annotate-" + Guid.NewGuid().ToString("N")[..8]);

    public AnnotateTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private static AnnotateStroke Stroke(params (float X, float Y)[] points)
    {
        var stroke = new AnnotateStroke();
        foreach (var (x, y) in points) stroke.Add(new Vector2(x, y));
        return stroke;
    }

    private static AnnotateStroke Circle(Vector2 center, float radius)
    {
        var stroke = new AnnotateStroke();
        for (var i = 0; i <= 40; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 40f);
            stroke.Add(center + new Vector2(cos, sin) * radius);
        }
        return stroke;
    }

    private static AnnotateHit Hit(string name, bool thing = false) => new(name, "", new JsonObject { ["n"] = name }, thing);

    private static AnnotateNote Note(string text, params AnnotateMark[] marks)
    {
        var rgba = new byte[320 * 180 * 4];
        for (var i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (10, 20, 30, 255);
        return new AnnotateNote
        {
            App = "editor",
            Time = new DateTime(2026, 12, 15, 21, 5, 9),
            Text = text,
            State = new AnnotateState
            {
                Place = "Mesh editor, giant.mesh, Animate, clip idle, frame 12/48",
                Lines = ["File: assets/character/giant.mesh"],
                GoBack = [("editor_exec \"open giant\"", "the same view")],
                State = new JsonObject { ["mode"] = "animate", ["target"] = new JsonArray(1, 2, 3) },
            },
            Marks = [.. marks],
            Width = 320,
            Height = 180,
            Rgba = rgba,
        };
    }

    [Fact]
    public void ANoteIsAFolderWithTheWordsFirstBothPicturesAndTheState()
    {
        var mark = new AnnotateMark { Stroke = Circle(new Vector2(100, 90), 40) };
        mark.Picks.Add((new Vector2(100, 90), [Hit("giant.mesh, bone LeftHand"), Hit("floor")]));
        var folder = Note("weights are bad\non the wrist", mark).Write(_root);

        Assert.Equal(Path.Combine(_root, "artifacts", "notes", "20261215-210509-editor"), folder);
        Assert.Equal(["marked.png", "note.md", "shot.png", "state.json"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());

        var md = File.ReadAllText(Path.Combine(folder, "note.md"));
        Assert.StartsWith("weights are bad\non the wrist\n\n## Where\n\nMesh editor, giant.mesh, Animate, clip idle, frame 12/48\n\n- File: ", md);
        Assert.Contains("1. 60,50 80x80: giant.mesh, bone LeftHand\n", md);
        Assert.Contains("`editor_exec \"open giant\"`", md);
        Assert.DoesNotContain("\n\n\n", md);

        var state = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "state.json")))!;
        Assert.Equal("weights are bad\non the wrist", (string)state["text"]!);
        Assert.Equal("2026-12-15 21:05:09", (string)state["time"]!);
        Assert.Equal("animate", (string)state["state"]!["mode"]!);
        Assert.Equal([60, 50, 80, 80], state["marks"]![0]!["box"]!.AsArray().Select(n => (int)n!));
        Assert.Equal("giant.mesh, bone LeftHand", (string)state["marks"]![0]!["under"]![0]!["what"]!);
        Assert.Equal("floor", (string)state["marks"]![0]!["under"]![0]!["samples"]![0]!["behind"]![0]!);
        Assert.Equal(mark.Stroke.Points.Count, state["marks"]![0]!["points"]!.AsArray().Count);

        using var shot = Image.Load<Rgba32>(Path.Combine(folder, "shot.png"));
        using var marked = Image.Load<Rgba32>(Path.Combine(folder, "marked.png"));
        Assert.Equal((320, 180), (shot.Width, shot.Height));
        Assert.Equal(new Rgba32(10, 20, 30), shot[140, 90]);
        Assert.Equal(new Rgba32(AnnotateNote.MarkColor.R, AnnotateNote.MarkColor.G, AnnotateNote.MarkColor.B), marked[140, 90]);
        Assert.Equal(new Rgba32(10, 20, 30), marked[100, 90]);
    }

    [Fact]
    public void TwoNotesInASecondAreTwoFoldersAndADoneOnesNameIsNotUsedAgain()
    {
        var first = Note("one").Write(_root);
        var second = Note("two").Write(_root);
        Assert.Equal(first + "-2", second);
        var done = Path.Combine(_root, "artifacts", "notes", "done");
        Directory.CreateDirectory(done);
        Directory.Move(first, Path.Combine(done, Path.GetFileName(first)));
        Assert.Equal(first + "-3", Note("three").Write(_root));
    }

    [Fact]
    public void ANoteGoesToTheFolderAskedForAndNotToTheProjects()
    {
        var project = Path.Combine(_root, "project");
        var own = Path.Combine(_root, "own");
        Assert.Equal(Path.Combine(project, "artifacts", "notes"), AnnotateNote.NotesOf(project));
        Environment.SetEnvironmentVariable("NOZ_NOTES_DIR", own);
        try { Assert.Equal(own, AnnotateNote.NotesOf(project)); }
        finally { Environment.SetEnvironmentVariable("NOZ_NOTES_DIR", null); }

        Assert.Equal(own, Path.GetDirectoryName(Note("a test's").Write(project, own)));
        Assert.False(Directory.Exists(project));
    }

    [Fact]
    public void ANoteThatCannotBeWrittenLeavesNothingBehind()
    {
        var note = Note("broken");
        note.Rgba = new byte[7];        // not the picture's size: the PNG cannot be made
        Assert.ThrowsAny<Exception>(() => note.Write(_root));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "artifacts", "notes")));
    }

    [Fact]
    public void ANoteWithOnlyMarksOrOnlyWordsReads()
    {
        Assert.StartsWith("(no text: see the marks)\n", Note("  ", new AnnotateMark { Stroke = Stroke((10, 10), (90, 60)) }).Markdown());
        var words = Note("too dark");
        words.State.Lines.Clear();
        words.State.GoBack.Clear();
        var md = words.Markdown();
        Assert.DoesNotContain("## Marks", md);
        Assert.DoesNotContain("\n\n\n", md);
    }

    // A 2560x1440 picture over a bar in a 1920x1080 interface: scaled, its middle on the frame's,
    // and a point comes back to the pixel it was drawn on.
    [Theory]
    [InlineData(2560, 1440, 1920f, 1020f)]
    [InlineData(1600, 900, 1920f, 1020f)]
    [InlineData(1000, 1600, 1920f, 1020f)]
    public void MarksAreInTheScreenshotsPixelsAtAnyScale(int width, int height, float frameWidth, float frameHeight)
    {
        var fit = new AnnotateFit(new Rect(8f, 8f, frameWidth - 16f, frameHeight - 16f), width, height);
        Assert.True(fit.View.X >= 7.99f && fit.View.Y >= 7.99f && fit.View.Right <= frameWidth - 7.99f && fit.View.Bottom <= frameHeight - 7.99f);
        Assert.Equal(width / (float)height, fit.View.Width / fit.View.Height, 3);
        Assert.Equal(frameWidth * 0.5f, fit.View.X + fit.View.Width * 0.5f, 2);
        foreach (var p in new[] { Vector2.Zero, new Vector2(width * 0.25f, height * 0.8f), new Vector2(width - 1, height - 1) })
        {
            var back = fit.ToPicture(fit.ToView(p));
            Assert.Equal(p.X, back.X, 1);
            Assert.Equal(p.Y, back.Y, 1);
        }
        // A mark drawn off the picture ends at its edge.
        Assert.Equal(new Vector2(0, height), fit.ToPicture(new Vector2(-50f, 5000f)));
        Assert.False(fit.Contains(new Vector2(fit.View.X - 1f, 100f)));
    }

    [Fact]
    public void ACircleIsLookedUnderInsideItAnArrowAtItsEndsATapWhereItIs()
    {
        var round = Circle(new Vector2(400, 300), 80);
        Assert.True(round.IsClosed);
        var points = round.PickPoints();
        Assert.Equal(400, points[0].X, 0.5f);
        Assert.Equal(300, points[0].Y, 0.5f);
        Assert.All(points, p => Assert.True(Vector2.Distance(p, new Vector2(400, 300)) < 80f));

        var arrow = Stroke((100, 100), (150, 130), (300, 220), (400, 260));
        Assert.False(arrow.IsClosed);
        Assert.Equal([new Vector2(400, 260), new Vector2(100, 100)], arrow.PickPoints().Take(2));

        Assert.Equal([new Vector2(50, 60)], Stroke((50, 60)).PickPoints());
        Assert.Single(Stroke((50, 60), (50.5f, 60.5f)).Points);      // a hand that didn't move
    }

    // The middle's is told first, then things before what is behind them, then by how often.
    [Fact]
    public void WhatIsUnderAMarkIsOrderedByWhatItMostLikelyMeans()
    {
        var mark = new AnnotateMark { Stroke = Circle(new Vector2(50, 50), 40) };
        mark.Picks.Add((new Vector2(50, 50), [Hit("wall")]));
        for (var i = 0; i < 4; i++) mark.Picks.Add((new Vector2(60 + i, 50), [Hit("floor")]));
        mark.Picks.Add((new Vector2(40, 50), [Hit("guard 12", thing: true), Hit("floor")]));
        mark.Picks.Add((new Vector2(41, 50), []));
        var under = mark.Under();
        Assert.Equal(["wall", "guard 12", "floor"], under.Select(f => f.Name));
        Assert.Equal([1, 1, 4], under.Select(f => f.Points));
        Assert.True(under[0].First);
        Assert.Equal("floor", (string)under[1].Samples[0]["behind"]![0]!);
    }
}
