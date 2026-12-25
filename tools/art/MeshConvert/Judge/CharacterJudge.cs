//
//  What a fresh judge needs to say whether a character is good, and nothing more (README "The
//  character judge"): the versions at 5, 10 and 20 m beside the concept,
//  front, left and back, each clip as a strip a row a version, all shuffled under letters, and the
//  project's own words for what is bad. The key (which letter is which) is written outside the judge's
//  folder; the judge itself is started by the agent that ran this.
//

using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using MeshConvert.Concept;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert.Judge;

public sealed record JudgeVersion(string Name, string Mesh);
public sealed record JudgeClipRow(string Name, string Mesh, string Clip);
public sealed record JudgeClip(string Name, string View, List<JudgeClipRow> Rows);

public sealed class JudgeOptions
{
    public List<JudgeVersion> Versions = [];
    public List<JudgeClip> Clips = [];
    public string? Concept;
    public float Scale = 1;
    public float[] Distances = [5, 10, 20];
    public int Frames = 6;
    public int Seed;
    public string Words = "";
    public float Fov = 74, Eye = 1.5625f;
    public int Screen = 1440;
}

public sealed class JudgeResult
{
    public List<(string Letter, JudgeVersion Version)> Versions = [];
    public List<(JudgeClip Clip, List<(string Letter, JudgeClipRow Row)> Rows)> Clips = [];
    public List<string> Files = [];
}

public static class CharacterJudge
{
    public const string MeshLetters = "ABCDEFGH", RowLetters = "XYZWVUTS";
    public static readonly Rgb24 Ground = new(154, 136, 126);

    public static JudgeResult Make(string folder, JudgeOptions o)
    {
        Directory.CreateDirectory(folder);
        var random = new Random(o.Seed);
        var result = new JudgeResult();
        var versions = o.Versions.OrderBy(_ => random.Next()).ToList();
        for (var i = 0; i < versions.Count; i++) result.Versions.Add((MeshLetters[i].ToString(), versions[i]));
        foreach (var clip in o.Clips)
        {
            var rows = clip.Rows.OrderBy(_ => random.Next()).ToList();
            result.Clips.Add((clip, rows.Select((r, i) => (RowLetters[i].ToString(), r)).ToList()));
        }

        var layout = ConceptLayout.Of(o.Concept, o.Scale);
        var figures = result.Versions.Select(v => (v.Letter, Figure: ConceptFigure.Load(v.Version.Mesh))).ToList();
        var concept = o.Concept == null ? null : Picture.Load(o.Concept, layout.W, layout.H, nearest: false);

        // At 5, 10, 20 m: each figure (the concept first) at the size a player sees it.
        if (figures.Count > 0)
        {
            var cells = new List<(string Caption, Picture Picture, Mask Mask)>();
            var front = layout.Views.First(v => v.Name == "front");
            var (x0, x1) = ((int)MathF.Round(front.X0), (int)MathF.Round(front.X1));
            if (concept != null)
            {
                var crop = Crop(concept, x0, x1);
                cells.Add(("concept", crop, ConceptChecks.Figure(crop, 0, crop.W)));
            }
            foreach (var (letter, figure) in figures)
            {
                var (c, part) = figure.Draw(front with { Middle = front.Middle - x0 }, x1 - x0, layout.H, layout.Scale);
                cells.Add((letter, Picture.Of(c, x1 - x0, layout.H), MaskOf(part, x1 - x0, layout.H)));
            }
            var path = Path.Combine(folder, "look.png");
            Ranges(cells, front, layout.H, o).Save(path, 1600);
            result.Files.Add(path);
        }

        // Front, his left and the back: the concept's sheet, then each version's.
        if (figures.Count > 0)
        {
            var rows = new List<(string, Picture)>();
            if (concept != null) rows.Add(("the concept", concept));
            foreach (var (letter, figure) in figures)
            {
                var (c, _) = layout.Draw(figure);
                rows.Add((letter, Picture.Of(c, layout.W, layout.H)));
            }
            var path = Path.Combine(folder, "views.png");
            Picture.Stack(rows).Save(path, 1600);
            result.Files.Add(path);
        }

        // Each clip: a strip a row, the rows shuffled.
        var rigs = new Dictionary<string, Rigged>(StringComparer.OrdinalIgnoreCase);
        foreach (var (clip, rows) in result.Clips)
        {
            var strips = new List<(string, Picture)>();
            foreach (var (letter, row) in rows)
            {
                if (!rigs.TryGetValue(row.Mesh, out var rig)) rigs[row.Mesh] = rig = Rigged.Load(row.Mesh);
                var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(row.Mesh, row.Clip));
                var canvas = Strip(play, o.Frames, clip.View, $"{clip.Name.ToUpperInvariant()}  row {letter}");
                strips.Add(("", FromCanvas(canvas)));
            }
            var path = Path.Combine(folder, $"clip_{Safe(clip.Name)}.png");
            Picture.Stack(strips).Save(path, 1600);
            result.Files.Add(path);
        }

        var prompt = Path.Combine(folder, "prompt.md");
        File.WriteAllText(prompt, Prompt(result, o));
        result.Files.Add(prompt);
        return result;
    }

    private static Mask MaskOf(int[] part, int w, int h)
    {
        var m = new Mask(w, h);
        for (var i = 0; i < part.Length; i++) m.On[i] = part[i] >= 0;
        return m;
    }

    private static string Safe(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'));

    private static Picture Crop(Picture p, int x0, int x1)
    {
        var w = x1 - x0;
        var px = new Rgb24[w * p.H];
        for (var y = 0; y < p.H; y++)
            for (var x = 0; x < w; x++) px[y * w + x] = p[x0 + x, y];
        return Picture.Of(px, w, p.H);
    }

    // A clip's frames spread from first to last, as ClipCheck.Strip draws them but with nothing that
    // tells one row from another: no markers (only the game's own clips have them) and no frame
    // numbers (clips of other lengths), only how far through the clip each frame is.
    public static Canvas Strip(ClipPlayback play, int count, string viewName, string title, int tileWidth = 240, int tileHeight = 290)
    {
        var rig = play.Rig;
        var frames = play.Frames;
        count = Math.Clamp(count, 1, frames);
        var picks = Enumerable.Range(0, count).Select(k => count == 1 ? 0 : (int)Math.Round(k * (frames - 1) / (double)(count - 1))).Distinct().ToList();
        var back = viewName switch
        {
            "front" => System.Numerics.Vector3.UnitZ, "left" => System.Numerics.Vector3.UnitX, "right" => -System.Numerics.Vector3.UnitX, "back" => -System.Numerics.Vector3.UnitZ,
            "threequarter" => System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(0.6f, 0.18f, 0.8f)),
            _ => throw new ArgumentException($"--clips view {viewName}: front, left, right, back or threequarter"),
        };
        var root = rig.Bones.FindIndex(b => b.ParentIndex < 0);
        var h = rig.Mesh.H;
        var ground = rig.Mesh.Min.Y;
        var radius = 0.6f * h;
        var tiles = new List<Canvas>();
        foreach (var f in picks)
        {
            var posed = play.Skin(f);
            var view = new View { Name = viewName, Back = back, Centre = new System.Numerics.Vector3(play.Heads[f][root].X, ground + 0.5f * h, play.Heads[f][root].Z), Radius = radius };
            var canvas = RigRender.Shot(rig, view, new ShotOptions { Width = tileWidth, Height = tileHeight, Positions = posed.P, Heads = posed.Heads, Tails = posed.Tails, Labels = "none", Bones = false });
            var floorY = tileHeight * 0.5f + 0.5f * h * (MathF.Min(tileWidth, tileHeight) * 0.5f / radius) * System.Numerics.Vector3.Cross(back, System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitY, back))).Y;
            canvas.Line(0, floorY, tileWidth, floorY, 1, new Rgba32(70, 74, 84));
            canvas.Text(6, 6, $"{(frames <= 1 ? 0 : 100.0 * f / (frames - 1)):0}%", new Rgba32(255, 255, 255), 1, new Rgba32(0, 0, 0));
            tiles.Add(canvas);
        }
        return RigRender.Sheet(title, tiles, picks.Count);
    }

    public static Picture FromCanvas(Canvas c) => Picture.Of(c.Pixels.Select(p => new Rgb24(p.R, p.G, p.B)).ToArray(), c.W, c.H);

    // A row a distance: each figure on the ground colour (only its own pixels kept), cut to the
    // widest figure's columns, at focal / distance pixels a metre: what a 1440 px tall screen with a
    // 74 degree field of view shows of it (the sheet is drawn flat; at 5 m and more the difference
    // from a perspective camera is a few pixels).
    private static Picture Ranges(List<(string Caption, Picture Picture, Mask Mask)> cells, PlacedView front, int high, JudgeOptions o)
    {
        var focal = 0.5f * o.Screen / MathF.Tan(o.Fov * MathF.PI / 360);
        int x0 = int.MaxValue, x1 = -1, y0 = int.MaxValue;
        foreach (var (_, p, m) in cells)
            if (m.Box() is { } b) { x0 = Math.Min(x0, b.X0); x1 = Math.Max(x1, b.X1); y0 = Math.Min(y0, b.Y0); }
        var floorRow = (int)MathF.Round(front.Floor);
        x0 = Math.Max(0, x0 - 12); y0 = Math.Max(0, y0 - 12);
        var y1 = Math.Min(high, floorRow + 8);
        const int gap = 10, line = 30, left = 70;
        var rows = new List<(string Label, List<(string, Image<Rgb24>)> Cells)>();
        foreach (var d in o.Distances)
        {
            var k = focal / d / front.Px;
            var list = new List<(string, Image<Rgb24>)>();
            foreach (var (caption, p, m) in cells)
            {
                int w = Math.Min(p.W, x1 + 13) - x0, h = y1 - y0;
                var image = new Image<Rgb24>(w, h);
                for (var y = 0; y < h; y++)
                    for (var x = 0; x < w; x++)
                        image[x, y] = m[x0 + x, y0 + y] ? p[x0 + x, y0 + y] : Ground;
                image.Mutate(c => c.Resize(Math.Max(1, (int)MathF.Round(w * k)), Math.Max(1, (int)MathF.Round(h * k)), KnownResamplers.Lanczos3));
                list.Add((caption, image));
            }
            rows.Add(($"{d:0.#} m", list));
        }
        var width = rows.Max(r => left + r.Cells.Sum(c => c.Item2.Width + gap));
        var height = rows.Sum(r => line + r.Cells.Max(c => c.Item2.Height) + gap);
        var canvas = new Canvas(width, height, new Rgba32(24, 24, 28));
        var at = 0;
        foreach (var (label, list) in rows)
        {
            canvas.Text(8, at + line + 6, label, new Rgba32(235, 235, 235), 2);
            var x = left;
            foreach (var (caption, image) in list)
            {
                canvas.Text(x, at + 8, caption.ToUpperInvariant(), new Rgba32(255, 210, 120), Canvas.TextWidth(caption, 2) <= image.Width ? 2 : 1);
                for (var y = 0; y < image.Height; y++)
                    for (var i = 0; i < image.Width; i++)
                    {
                        var c = image[i, y];
                        canvas.Pixels[(at + line + y) * width + x + i] = new Rgba32(c.R, c.G, c.B);
                    }
                x += image.Width + gap;
                image.Dispose();
            }
            at += line + list.Max(c => c.Item2.Height) + gap;
        }
        return FromCanvas(canvas);
    }

    // The reasons in the record that `art ready` keeps beside a mesh (ArtTool/ReadyRecord.cs): `accept <place> .. why="..." ..`.
    private static IEnumerable<string> Accepted(string mesh)
    {
        var record = Path.ChangeExtension(mesh, ".ready");
        if (!File.Exists(record)) yield break;
        foreach (var line in File.ReadLines(record))
            if (Regex.Match(line, @"^accept (\S+) .*?\bwhy=""([^""]*)""") is { Success: true } its) yield return $"{its.Groups[1].Value}: {its.Groups[2].Value}";
    }

    public static string Prompt(JudgeResult r, JudgeOptions o)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("# Judge a game character\n\n");
        // What kind of game, and how it is drawn, in the game's own words (art.cfg's [judge] game).
        var game = Project.Current.Text("judge", "game");
        sb.Append($"You are judging a character for a game{(game.Length > 0 ? ": " + game.TrimEnd('.') : "")}. ");
        sb.Append("You made none of it and know nothing of how it was made: the pictures in this folder are all you have. ");
        sb.Append("Change no files. Don't guess which version is which or how they were made: the letters are in a random order.\n\n");
        sb.Append("## What this project calls bad, in its own words\n\n");
        foreach (var line in o.Words.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) sb.Append(line.StartsWith('-') ? line : "- " + line).Append('\n');
        sb.Append("\n## The pictures\n\n");
        var letters = string.Join(", ", r.Versions.Select(v => v.Letter));
        if (r.Versions.Count > 0)
        {
            sb.Append($"- `look.png`: the character as a player sees him at {string.Join(", ", o.Distances.Select(d => $"{d:0.#}"))} m ({o.Screen} px tall screen, {o.Fov:0} degree field of view), ");
            sb.Append(o.Concept != null ? "the concept painting first, then " : "").Append($"version{(r.Versions.Count > 1 ? "s" : "")} {letters}.\n");
            sb.Append($"- `views.png`: {(o.Concept != null ? "the concept and " : "")}each version from the front, his left side and the back, large.\n");
        }
        foreach (var (clip, rows) in r.Clips)
            sb.Append($"- `clip_{Safe(clip.Name)}.png`: {clip.Name}, {rows.Count} row{(rows.Count > 1 ? "s" : "")} ({string.Join(", ", rows.Select(x => x.Letter))}), each the same movement made another way, {o.Frames} frames spread over it from first to last.\n");
        var left = r.Versions.SelectMany(v => Accepted(v.Version.Mesh).Select(a => $"- {v.Letter}, {a}\n")).ToArray();
        if (left.Length > 0) sb.Append("\n## Faults that were left as they are, and why\n\n").AppendJoin("", left);
        sb.Append("\n## What to answer\n\n");
        var n = 1;
        if (r.Versions.Count > 0)
        {
            sb.Append($"{n++}. For each version ({letters}): is it good enough to go into the game, **yes** or **not yet**. Then what is wrong, worst first: where (the part, the view or distance) and what you see, in plain words; the user's words where they apply.\n");
            if (left.Length > 0) sb.Append($"{n++}. Of the faults that were left: which reasons do the pictures not bear out? A reason that says only that it is small, or that others have it, is none.\n");
            if (o.Concept != null) sb.Append($"{n++}. What the concept has that the best version lacks.\n");
            if (r.Versions.Count > 1) sb.Append($"{n++}. Rank the versions, best first, one line each.\n");
        }
        foreach (var (clip, rows) in r.Clips)
            sb.Append($"{n++}. {clip.Name}: rank the rows ({string.Join(", ", rows.Select(x => x.Letter))}), best first, a line each on why; then what is still wrong in the best (frame and body part).\n");
        sb.Append($"{n}. Say which pictures you could not judge from, and why.\n");
        return sb.ToString();
    }
}
