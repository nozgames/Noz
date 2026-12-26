//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra sheet=concept.png: the mesh over the sheet's own views at one scale, both outlines on it, and what is
//  unlike, the largest first, each with the step that would put it right.
//

using System.Numerics;
using MeshConvert.Concept;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class SheetLook
{
    public static readonly Param[] Params =
    [
        new("sheet", ParamKind.Text, "a concept sheet's picture (front, side, back; or a head): the mesh over it, both outlines, and what is unlike in cm, the largest first; `close=Head` for one part, larger. Without a mesh the sheet alone under a grid in metres, its corners and colours as numbers, to begin from; `close=1.45..1.85` a band of heights. Where its views lie: art.cfg [sheet]"),
        new("least", ParamKind.Number, "with `sheet`: differences from so many millimetres on are told (default 4, close 2)"),
        SheetPart.Param, SheetTones.Param, .. SheetTrace.Params,
    ];

    private const int Told = 12, Numbered = 9;
    private static readonly Rgba32 Ours = new(0, 225, 255), Theirs = new(255, 0, 200), Dark = new(20, 20, 24), Light = new(255, 255, 255), Moves = new(255, 235, 0);

    // All but the picture: what a test asks for.
    public sealed record Judged(SheetPicture Sheet, SheetFit Fit, Standing Standing, SheetUnlike Unlike, List<NamedCorner> Corners, Func<int, bool>? Part, string Text);

    // layout: where the views lie, when it is not for art.cfg to say.
    public static Judged Judge(Studio studio, Model model, Args args, string name, SheetPicture? sheet = null, ConceptLayout? layout = null)
    {
        sheet ??= SheetPicture.Load(FileOf(studio, args.Text("sheet")!, args.From));
        var standing = new Standing(model);
        var palettes = standing.Surfaces.Select(s => s.Texture).Distinct().ToDictionary(t => t, t => new Flat.Palette(t.Length == 0 ? null : studio.Game.Palette(Path.GetFileNameWithoutExtension(t))));
        Flat.Palette[] each = [.. standing.Surfaces.Select(s => palettes[s.Texture])];
        var closed = args.Text("close") ?? "";
        var meant = args.Text("part")?.Trim() ?? "";
        var headed = meant.Equals("head", StringComparison.OrdinalIgnoreCase);
        if (meant.Length > 0 && !headed && !meant.Equals("all", StringComparison.OrdinalIgnoreCase))
            closed = closed.Length == 0 ? meant : throw new ArtException("`part` and `close` both name faces: one of them");
        // A head that is a mesh of its own has no bone of that name: it is all head.
        if (closed.Equals("Head", StringComparison.OrdinalIgnoreCase) && !model.Rigged) closed = "";
        var band = SheetTrace.Band(closed);
        var close = closed.Length > 0 && band == null ? new Choice(model.Whole, closed) : null;
        Func<int, bool>? part = close == null ? null : f => f < close.Faces.Length && close.Faces[f];
        float Up(int f) => standing.Faces[f].Vertices.Average(v => standing.FromFile(model.Whole.Mesh.Vertices[v]).Y);
        if (band is { } heights)
        {
            var its = Enumerable.Range(0, standing.Faces.Length).Select(f => Up(f) is var y && y >= heights.Low && y <= heights.High).ToArray();
            if (!its.Contains(true)) throw new ArtException($"close: {model.Name} has no face from {closed} m");
            part = f => its[f];
        }
        var fit = new SheetFit(sheet, studio.Game.Art, standing, each, part, layout);
        // A sheet of a head means the head, whatever body it stands on.
        var head = headed || fit.Bust && meant.Length == 0 && close == null ? SheetPart.Head(model) : null;
        if (head != null)
        {
            var named_ = part;
            part = f => head[f] && (named_ == null || named_(f));
            if (!headed) fit.Words.Add("a sheet of a head: the head alone is compared, with the neck of its skin; `part=all` the collar and the chest as well");
        }
        if (fit.Bust) part ??= _ => true;
        if (fit.Cut > float.MinValue)
        {
            var above = standing.Faces.Select(f => f.Vertices.All(v => standing.FromFile(model.Whole.Mesh.Vertices[v]).Y > fit.Cut)).ToArray();
            var named_ = part;
            part = f => above[f] && (named_ == null || named_(f));
        }
        var least = args.Number("least") is { } mm ? MathF.Max(mm, 0.5f) / 1000f : part == null ? 0.004f : 0.002f;
        var rects = part == null ? null : fit.Views.Select(v => RectOf(standing, v, part!)).ToArray();
        var unlike = new SheetUnlike(sheet, fit, standing, each, least, part, rects, band, strict: head != null);

        var text = new List<string> { Look.Describe(model, name, false) };
        text.AddRange(fit.Words);
        text.AddRange(unlike.Words);
        if (fit.Lost) text.Add("nothing is told of what is unlike before the views lie right: in another pose, or as a sheet of a part (`close=Head`), nobody can guess that; measure pixels, floor and the middles on the sheet and write them down");
        else if (!unlike.Compared) text.Add("no view could be compared, nor a part of one (`close=` lays it no other way): put right what is said of each view first, the large widths before the small ones; the sheet's own corners in the mesh's metres: `look sheet=<it>` without a mesh");
        else if (unlike.All.Count == 0) text.Add(FormattableString.Invariant($"nothing is off by {least * 1000:0.#} mm or more"));
        for (var i = 0; i < Math.Min(unlike.All.Count, Told); i++)
        {
            var u = unlike.All[i];
            text.Add($"{i + 1}. {u.Place}: {u.What}{(u.Both ? "; the other side the same" : "")} ({string.Join(", ", u.Seen)}){(u.Note.Length > 0 ? "; " + u.Note : "")}");
            if (i < 3 && unlike.Step(u) is { } step) text.Add("   " + step);
        }
        if (unlike.All.Count > Told) text.Add($"and {unlike.All.Count - Told} smaller ones");
        var corners = fit.Lost || !unlike.Compared ? [] : SheetNames.Of(standing, fit, unlike, part, head);
        text.AddRange(SheetNames.Said(corners, MathF.Min(least, 0.002f)));
        if (args.Flag("colours") && !fit.Lost) text.AddRange(SheetTones.Of(studio, sheet, fit, standing, part));
        text.Add("not compared: folds, light and shadow, borders between two tones that are nearly one, what a view hides (an arm before the side), " + (fit.Views.All(v => v.Name is "front" or "back") ? "how deep anything is (no side view), " : "") + (args.Flag("colours") ? "" : "and the colours themselves (`colours=true`)"));
        return new Judged(sheet, fit, standing, unlike, corners, part, string.Join("\n", text));
    }

    public static string FileOf(Studio studio, string which, string from)
    {
        foreach (var folder in new[] { from, studio.Game.Root })
            if (Path.GetFullPath(Path.Combine(folder, which)) is var path && File.Exists(path)) return path;
        throw new ArtException($"sheet: no picture `{which}`");
    }

    // What a view shows of a part, or of all of it, in its metres.
    private static RectM RectOf(Standing standing, SheetView view, Func<int, bool>? part)
    {
        var (x0, x1, y0, y1) = (float.MaxValue, float.MinValue, float.MaxValue, float.MinValue);
        foreach (var (face, a, b, c) in Surface.Triangles(standing.Surfaces))
        {
            if (part != null && !part(face)) continue;
            foreach (var p in new[] { a.Position, b.Position, c.Position })
            {
                var x = Vector3.Dot(p, view.Flat.Right);
                (x0, x1, y0, y1) = (MathF.Min(x0, x), MathF.Max(x1, x), MathF.Min(y0, p.Y), MathF.Max(y1, p.Y));
            }
        }
        if (x0 > x1) throw new ArtException("what is named is not drawn here");
        return new RectM(x0, x1, y0, y1);
    }

    public static Answer Run(Studio studio, Model[] models, string[] names, Args args)
    {
        foreach (var other in new[] { "clip", "neighbour", "view", "numbers", "what", "shots", "mark", "bend", "frame" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `sheet`");
        var judged = Judge(studio, models[0], args, names[0]);
        var (sheet, fit, standing) = (judged.Sheet, judged.Fit, judged.Standing);

        // One scale for all views.
        var part = judged.Part;
        var rects = fit.Views.Select(v =>
        {
            var rect = RectOf(standing, v, part);
            if (part == null && v.ToMetres(new Vector2(v.Figure.X, v.Figure.Y)) is var a && v.ToMetres(new Vector2(v.Figure.X + v.Figure.Width, v.Figure.Y + v.Figure.Height)) is var b)
                rect = new RectM(MathF.Min(rect.X0, a.X), MathF.Max(rect.X1, b.X), MathF.Min(rect.Y0, b.Y), MathF.Max(rect.Y1, a.Y));
            return rect.Grown(part == null ? 0.03f : MathF.Max(rect.X1 - rect.X0, rect.Y1 - rect.Y0) * 0.12f);
        }).ToArray();
        var (top, bottom) = (rects.Max(r => r.Y1), rects.Min(r => r.Y0));
        rects = [.. rects.Select(r => r with { Y0 = bottom, Y1 = top })];
        // Close, the two are seen by themselves as well; of a whole figure on a picture of its own.
        var rows = part == null ? 1 : 3;
        var px = MathF.Min((Sheet.Side - 8f * rects.Length) / rects.Sum(r => r.X1 - r.X0), (Sheet.Side - 40f) / rows / (top - bottom));
        if (args.Number("size") is { } size) px = MathF.Min(px, size / (top - bottom));

        var shots = fit.Views.Select((v, i) => ShotOf(models[0], v, rects[i], px)).ToArray();
        studio.Take(shots, args.Text("light") ?? Places.Studio);
        var over = new List<Cell>();
        var (theirs, ours) = (new List<Cell>(), new List<Cell>());
        for (var i = 0; i < shots.Length; i++)
        {
            var (view, rect) = (fit.Views[i], rects[i]);
            var under = Cut(sheet, view, rect, px, shots[i].Width, shots[i].Height);
            ours.Add(new Cell($"{view.Name}: the mesh", shots[i]));
            theirs.Add(new Cell($"{view.Name}: the sheet", Of(under)));
            over.Add(new Cell(view.Name, Of(Both(judged, view, rect, px, shots[i].Image!, under), shots[i])));
        }
        var answer = new Answer { Text = judged.Text + "\nblue: the mesh's outline, magenta: the sheet's; the numbers are the list's" + (judged.Corners.Any(c => c.Known) ? "; yellow: from a named corner to where the sheet has it" : "") };
        List<List<Cell>> all = part == null ? [over] : [over, theirs, ours];
        answer.Pictures.Add(studio.Sheet(all, models[0].Name + "_sheet" + (part != null ? "_close" : ""), args));
        if (part == null && !args.Has("out"))
        {
            px = MathF.Min((Sheet.Side - 16f * rects.Length) / rects.Sum(r => r.X1 - r.X0) * 0.5f, (Sheet.Side - 40f) / (top - bottom));
            shots = [.. fit.Views.Select((v, i) => ShotOf(models[0], v, rects[i], px))];
            studio.Take(shots, args.Text("light") ?? Places.Studio);
            answer.Pictures.Add(studio.Sheet([[.. shots.SelectMany((s, i) => new[] { new Cell($"{fit.Views[i].Name}: the sheet", Of(Cut(sheet, fit.Views[i], rects[i], px, s.Width, s.Height))), new Cell("the mesh", s) })]], models[0].Name + "_beside", args));
        }
        return answer;
    }

    // like: what stands in it, seen as there.
    private static Shot Of(Image<Rgba32> image, Shot? like = null) => new() { Surfaces = like?.Surfaces ?? [], From = like?.From ?? default, Zoom = like?.Zoom ?? 1f, Width = image.Width, Height = image.Height, Image = image };

    // The two over each other with both outlines, the numbers of the list and the way of each named corner.
    private static Image<Rgba32> Both(Judged judged, SheetView view, RectM rect, float px, Image<Rgba32> mesh, Image<Rgba32> under, bool words = true)
    {
        var both = Mixed(mesh, under);
        Vector2 At(Vector2 metres) => new((metres.X - rect.X0) * px, (rect.Y1 - metres.Y) * px);
        foreach (var loop in view.TheirsInMetres()) Line(both, loop, At, Theirs);
        foreach (var loop in view.Ours) Line(both, loop, At, Ours);
        foreach (var c in judged.Corners.SelectMany(c => c.Seen).Where(c => c.View == view))
            if (c.By is { } by && by.Length() > 0.001f && (At(c.At), At(c.At + by)) is var (from, to)) Timeline.Stroke(both, from.X, from.Y, to.X, to.Y, Moves, 2);
        if (!words) return both;
        if (judged.Part != null) Names(both, view, judged.Corners, At);
        var its = judged.Unlike.All.Take(Numbered).Select((u, n) => (Unlike: u, Number: n + 1)).Where(u => u.Unlike.View == view.Name).ToArray();
        var tags = new Tags(both, 2, [.. its.Select(u => At(u.Unlike.Spot))]);
        foreach (var (u, number) in its) tags.Put($"{number}", At(u.Spot), Dark, Light, 8);
        return both;
    }

    // Faces, each with the one drawing of it: drawn, made and both, at one scale, six in a line.
    public static List<List<Cell>> Rows(Studio studio, Judged[] judged, string[] names, Model[] models, Args args)
    {
        var rects = judged.Select(j => RectOf(j.Standing, j.Fit.Views[0], j.Part)).Select(r => r.Grown(MathF.Max(r.X1 - r.X0, r.Y1 - r.Y0) * 0.08f)).ToArray();
        var all = new RectM(rects.Min(r => r.X0), rects.Max(r => r.X1), rects.Min(r => r.Y0), rects.Max(r => r.Y1));
        var across = Math.Min(judged.Length, 6);
        var lines = (judged.Length + across - 1) / across;
        var px = MathF.Min((Sheet.Side - 8f * across) / across / (all.X1 - all.X0), (Sheet.Side - 40f * lines) / (3 * lines) / (all.Y1 - all.Y0));
        if (args.Number("size") is { } size) px = MathF.Min(px, size / (all.Y1 - all.Y0));
        var shots = judged.Select((j, i) => ShotOf(models[i], j.Fit.Views[0], all, px)).ToArray();
        studio.Take(shots, args.Text("light") ?? Places.Studio);
        var rows = new List<List<Cell>>();
        for (var from = 0; from < judged.Length; from += across)
        {
            var (theirs, ours, over) = (new List<Cell>(), new List<Cell>(), new List<Cell>());
            for (var i = from; i < Math.Min(from + across, judged.Length); i++)
            {
                var view = judged[i].Fit.Views[0];
                var under = Cut(judged[i].Sheet, view, all, px, shots[i].Width, shots[i].Height);
                theirs.Add(new Cell($"{names[i]}, drawn", Of(under)));
                ours.Add(new Cell("", shots[i]));
                over.Add(new Cell("", Of(Both(judged[i], view, all, px, shots[i].Image!, under, words: false))));
            }
            rows.AddRange([theirs, ours, over]);
        }
        return rows;
    }

    // Those furthest off: all of a head's would hide it.
    private static void Names(Image<Rgba32> image, SheetView view, List<NamedCorner> corners, Func<Vector2, Vector2> at)
    {
        var its = corners.SelectMany(c => c.Seen.Where(s => s.View == view && s.By is { } by && by.Length() > 0.002f).Select(s => (c.Name, At: at(s.At), Off: s.By!.Value.Length()))).Where(c => c.At.X >= 0 && c.At.Y >= 0 && c.At.X < image.Width && c.At.Y < image.Height).OrderByDescending(c => c.Off).Take(12).ToArray();
        var tags = new Tags(image, 1, [.. its.Select(c => c.At)]);
        foreach (var (_, p, _) in its) Letters.Fill(image, (int)p.X - 1, (int)p.Y - 1, 3, 3, Moves);
        foreach (var (name, p, _) in its) tags.Put(name, p, Dark, Light, 6);
    }

    // From so far off that nothing is nearer than another: flat, as a sheet is drawn.
    private static Shot ShotOf(Model model, SheetView view, RectM rect, float px)
    {
        const float Away = 200f;
        var yaw = view.Name switch { "left" => 90f, "back" => 180f, "right" => -90f, _ => 0f } + model.Yaw;
        var (w, h) = (Math.Clamp((int)((rect.X1 - rect.X0) * px), 32, 2048), Math.Clamp((int)((rect.Y1 - rect.Y0) * px), 32, 2048));
        var eye = new Viewpoint(default, yaw, 0f, Away);
        eye.Axes(out var right, out _);
        var target = right * ((rect.X0 + rect.X1) * 0.5f) + Vector3.UnitY * ((rect.Y0 + rect.Y1) * 0.5f);
        var surfaces = model.Pose();
        return new Shot { Surfaces = surfaces, From = eye with { Target = target }, Width = w, Height = h, Front = model.Yaw, Zoom = px * Away * MathF.Tan(Viewpoint.FieldOfView * 0.5f) * 2f / h };
    }

    private static Image<Rgba32> Cut(SheetPicture sheet, SheetView view, RectM rect, float px, int w, int h)
    {
        var pixels = new Rgba32[w * h];
        Parallel.For(0, h, Skin.Quarter, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var c = sheet.Rgb(view.ToPixel(new Vector2(rect.X0 + (x + 0.5f) / px, rect.Y1 - (y + 0.5f) / px)));
                pixels[y * w + x] = new Rgba32((byte)c.X, (byte)c.Y, (byte)c.Z);
            }
        });
        return Image.LoadPixelData<Rgba32>(pixels, w, h);
    }

    private static Image<Rgba32> Mixed(Image<Rgba32> mesh, Image<Rgba32> sheet)
    {
        var image = new Image<Rgba32>(mesh.Width, mesh.Height);
        image.ProcessPixelRows(mesh, sheet, (to, a, b) =>
        {
            for (var y = 0; y < to.Height; y++)
            {
                var row = to.GetRowSpan(y);
                var one = a.GetRowSpan(y);
                var other = b.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++) row[x] = new Rgba32((byte)((one[x].R + other[x].R) / 2), (byte)((one[x].G + other[x].G) / 2), (byte)((one[x].B + other[x].B) / 2));
            }
        });
        return image;
    }

    private static void Line(Image<Rgba32> image, Loop loop, Func<Vector2, Vector2> at, Rgba32 ink)
    {
        for (var i = 0; i < loop.P.Length; i++)
        {
            var (a, b) = (at(loop.P[i]), at(loop.P[(i + 1) % loop.P.Length]));
            if (Vector2.Distance(loop.P[i], loop.P[(i + 1) % loop.P.Length]) > 0.02f || MathF.Max(a.X, b.X) < 0 || MathF.Max(a.Y, b.Y) < 0 || MathF.Min(a.X, b.X) > image.Width || MathF.Min(a.Y, b.Y) > image.Height) continue;
            Timeline.Stroke(image, a.X, a.Y, b.X, b.Y, ink, 1);
        }
    }
}
