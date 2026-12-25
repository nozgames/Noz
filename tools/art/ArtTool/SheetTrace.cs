//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look sheet=concept.png with no mesh: the sheet by itself under a grid in metres, to begin a mesh from: its outline as
//  corners in the mesh's own x, y and z, and each patch of one colour with its corners and the palette's nearest.
//

using System.Numerics;
using MeshConvert.Concept;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class SheetTrace
{
    public static readonly Param[] Params =
    [
        new("tall", ParamKind.Text, "with `sheet` and no mesh, where art.cfg has no [sheet]: how high the figure on it is to be, metres, `1.85`; of a sheet of a part from where to where, `1.45..1.85`"),
        new("whole", ParamKind.Text, "with `sheet` and no mesh, for a sheet of a head: the sheet of the whole figure in the same views; the head is laid where its outline lies there, which gives its size, floor and middles"),
        new("palette", ParamKind.Text, "with `sheet` and no mesh: where its colours are looked up: a palette, or an approved mesh, whose own gradients then come first (default the game's palette, of it only the gradients its approved meshes have)"),
        new("faces", ParamKind.List, "with `sheet`, where it has a character's faces in rows: how they are called, row by row from the left, `faces=calm,cross,glad`; art.cfg [sheet] may say it. Each drawing is read by itself, as numbers in the head's metres"),
        new("on", ParamKind.Text, "with a sheet of faces and no mesh: the calm head that is made already; each number then has its height on that face, x,y,z"),
    ];

    private const int Outlined = 44, Patches = 16;
    private static readonly Rgba32 Thin = new(0, 150, 160), Zero = new(255, 0, 255), Ink = new(0, 60, 200), Paper = new(235, 235, 240);

    public readonly record struct At(string Name, float X0, float X1, float Middle, float Px, float Floor)
    {
        public Vector2 Metres(Vector2 pixel) => new((pixel.X - Middle) / Px, (Floor - pixel.Y) / Px);
        public Vector2 Pixel(Vector2 metres) => new(Middle + metres.X * Px, Floor - metres.Y * Px);

        // What runs across this view in the .mesh: x or z, and whether to the right it grows.
        public (char Axis, float Sign) Across()
        {
            var right = Vector3.Transform(ConceptFigure.Camera(Name).Right, Matrix4x4.CreateRotationY(Model.Front * (MathF.PI / 180f)));
            return MathF.Abs(right.X) > MathF.Abs(right.Z) ? ('x', MathF.Sign(right.X)) : ('z', MathF.Sign(right.Z));
        }
    }

    public static Answer Run(Studio studio, Args args)
    {
        foreach (var other in new[] { "clip", "neighbour", "view", "numbers", "what", "shots", "mark", "bend", "frame", "colours", "least" }) if (args.Has(other)) throw new ArtException($"`{other}` needs a mesh: without one `sheet` shows the sheet by itself");
        var sheet = SheetPicture.Load(SheetLook.FileOf(studio, args.Text("sheet")!, args.From));
        if (sheet.Figures.Count == 0) throw new ArtException("sheet: nothing but paper in it");
        if (SheetFaces.Is(studio, sheet, args)) return SheetFaces.Numbers(studio, sheet, args);
        if (args.Has("on")) throw new ArtException("`on` is for a sheet of faces, `faces=calm,cross,...`");
        var text = new List<string>();
        var views = args.Text("whole") is { Length: > 0 } whole ? Within(studio, sheet, SheetPicture.Load(SheetLook.FileOf(studio, whole, args.From)), out var words, (big, said) => Views(studio, big, args.Text("tall"), said)) : Views(studio, sheet, args.Text("tall"), words = []);
        text.AddRange(words);
        // One that has its own section was laid already.
        var own = LayoutOf(studio, sheet) is { } its_ && its_.Section != "sheet" && !its_.Section.Contains('*');

        // What is shown: all of it, a band of heights, or round a place.
        var rects = new RectM[views.Length];
        var (low, high) = (float.MaxValue, float.MinValue);
        foreach (var v in views) if (FigureOf(sheet, v.Middle) is var f) (low, high) = (MathF.Min(low, v.Metres(new(0, f.Y + f.Height)).Y), MathF.Max(high, v.Metres(new(0, f.Y)).Y));
        if (MathF.Abs(low) > high * 0.06f && !args.Has("tall") && !args.Has("whole") && !own) text.Add(FormattableString.Invariant($"ITS FIGURES END {MathF.Abs(low):0.00} m {(low > 0f ? "above" : "below")} THE FLOOR: is it a sheet of a part, and the [sheet] in art.cfg that of whole figures? Then say `whole=<the sheet of the whole figure>` or `tall=1.45..1.85`"));
        // A head by itself, at the start: where it sits.
        if (low > 0.3f && !args.Has("close") && views.FirstOrDefault(v => v.Name is "left" or "right") is { Name: not null } side)
        {
            var figure = FigureOf(sheet, side.Middle);
            var sign = side.Name == "left" ? -1f : 1f;
            if (SheetSeat.Said(studio, sheet, figure, side.Metres, sign, by => FormattableString.Invariant($"`{side.Name} = {side.Middle - sign * by * side.Px:0.#}`"), low, high, args.From) is { Length: > 0 } seat) text.Add(seat);
        }
        var (close, round) = (Choice.Spelt(args.Text("close") ?? ""), (Vector4?)null);
        if (close.Length > 0)
        {
            if (Band(close) is { } band) (low, high) = band;
            else if (close.StartsWith("near:", StringComparison.Ordinal) && close[5..].Split(',') is { Length: 4 } four && four.Select(Number).ToArray() is var n && n.All(v => v != null)) (round, low, high) = (new Vector4(n[0]!.Value, n[1]!.Value, n[2]!.Value, n[3]!.Value), n[1]!.Value - n[3]!.Value, n[1]!.Value + n[3]!.Value);
            else throw new ArtException("close: a sheet without a mesh has no parts yet; say heights, `close=1.45..1.85`, or a place, `close=near:0.05,1.7,0.1,0.06`");
        }
        for (var i = 0; i < views.Length; i++)
        {
            var (v, (axis, sign)) = (views[i], views[i].Across());
            if (round is { } at) { var middle = (axis == 'x' ? at.X : at.Z) * sign; rects[i] = new RectM(middle - at.W, middle + at.W, low, high); continue; }
            var (x0, x1) = (float.MaxValue, float.MinValue);
            var (top, bottom) = ((int)v.Pixel(new(0, high)).Y, (int)v.Pixel(new(0, low)).Y);
            for (var y = Math.Max(top, 0); y < Math.Min(bottom, sheet.High); y++)
                for (var x = (int)v.X0; x < Math.Min((int)v.X1, sheet.Wide); x++)
                    if (sheet.Figure[y * sheet.Wide + x]) { var m = v.Metres(new(x + 0.5f, 0)).X; (x0, x1) = (MathF.Min(x0, m), MathF.Max(x1, m)); }
            if (x0 > x1) throw new ArtException(FormattableString.Invariant($"close: the {v.Name} view shows nothing from {low:0.##} to {high:0.##} m; the sheet's figure is where `look sheet=` alone shows it"));
            rects[i] = new RectM(x0, x1, low, high).Grown((high - low) * 0.05f) with { Y0 = low, Y1 = high };
        }

        const int Edge = 26;                            // round the picture, for the numbers
        var px = MathF.Min((Sheet.Side - (8f + Edge) * views.Length) / rects.Sum(r => r.X1 - r.X0), (Sheet.Side - 40f - Edge) / (high - low));
        if (args.Number("size") is { } size) px = MathF.Min(px, size / (high - low));
        var step = new[] { 0.002f, 0.005f, 0.01f, 0.02f, 0.05f, 0.1f, 0.2f, 0.5f }.FirstOrDefault(s => s * px >= 32f, 1f);
        text.Add(FormattableString.Invariant($"a line every {step * 100:0.##} cm, numbered as the .mesh has it, metres; the middle in magenta. It is drawn: read forms off it, not millimetres"));

        var palette = PaletteOf(studio, args.Text("palette"), args.From, out var used, text);
        var row = new List<Cell>();
        for (var i = 0; i < views.Length; i++)
        {
            var (v, rect, (axis, sign)) = (views[i], rects[i], views[i].Across());
            row.Add(new Cell($"{v.Name}: {axis} across, y up", Drawn(sheet, v, rect, px, step, axis, sign, Edge)));
            Describe(sheet, v, rect, axis, sign, palette, used, !args.Has("palette") && used.Count > 0, close.Length > 0 || high - low < 1f, i > 0 && v.Name == "back", text);
        }
        var answer = new Answer { Text = string.Join("\n", text) };
        answer.Pictures.Add(studio.Sheet([row], Path.GetFileNameWithoutExtension(sheet.Path) + "_grid", args));
        return answer;
    }

    public static (float Low, float High)? Band(string text) => text.Split("..") is [var a, var b] && Number(a) is { } low && Number(b) is { } high && high > low ? (low, high) : null;
    public static float? Number(string text) => float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    public static ConceptLayout? LayoutOf(Studio studio, SheetPicture sheet)
    {
        try { return ConceptLayout.Read(studio.Game.Art, Path.ChangeExtension(sheet.Path, null), sheet.Wide, sheet.High); }
        catch (ArgumentException e) { throw new ArtException(e.Message); }
    }

    // The section of art.cfg that is this picture's alone: with its folder, for each character may have a faces.png.
    public static string SectionOf(Studio studio, SheetPicture sheet)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(sheet.Path))!;
        var name = Path.GetFileNameWithoutExtension(sheet.Path);
        return folder.Equals(studio.Game.Root, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(folder).Length == 0 ? $"sheet {name}" : $"sheet {Path.GetFileName(folder)}/{name}";
    }

    // The middle by what is the same on both sides, a face above all: a cap that sits askew or a bun to one side moves the
    // middle of an outline, not this one. Null: no place is clearly better than where it is.
    private static float? Even(SheetPicture sheet, RectInt figure, float middle, float reach)
    {
        const float Most = 20f;
        var stride = Math.Max(figure.Height / 260, 1);
        float Cost(float at)
        {
            var (sum, count) = (0f, 0);
            for (var y = figure.Y; y < figure.Y + figure.Height; y += stride)
                for (var d = 1f; d < figure.Width * 0.5f; d += stride)
                {
                    var (a, b) = (at - d, at + d);
                    bool In(float x) => x >= 0f && x < sheet.Wide - 1 && sheet.Figure[y * sheet.Wide + (int)x];
                    var (one, other) = (In(a), In(b));
                    if (!one && !other) continue;
                    count++;
                    sum += one && other ? MathF.Min(((sheet.LabAt(new Vector2(a, y + 0.5f)) - sheet.LabAt(new Vector2(b, y + 0.5f))) * new Vector3(0.5f, 1f, 1f)).Length(), Most) : Most;
                }
            return count == 0 ? Most : sum / count;
        }
        var step = MathF.Max(reach / 24f, 0.5f);
        var tries = new (float At, float Cost)[49];
        Parallel.For(0, tries.Length, Skin.Quarter, i => tries[i] = (middle + (i - 24) * step, Cost(middle + (i - 24) * step)));
        var best = tries.MinBy(t => t.Cost);
        foreach (var fine in new[] { step * 0.5f, step * 0.25f, step * 0.125f })
            foreach (var at in new[] { best.At - fine, best.At + fine })
                if (Cost(at) is var c && c < best.Cost) best = (at, c);
        return best.Cost < Cost(middle) * 0.97f && MathF.Abs(best.At - middle) < reach * 0.95f ? best.At : null;
    }

    // Front and back on the middle of what is even on them.
    private static void Middles(SheetPicture sheet, At[] views, List<string> text)
    {
        for (var i = 0; i < views.Length; i++)
        {
            var v = views[i];
            if (v.Name is not ("front" or "back")) continue;
            if (Even(sheet, FigureOf(sheet, v.Middle), v.Middle, 0.02f * v.Px) is not { } at || MathF.Abs(at - v.Middle) < 0.0008f * v.Px) continue;
            text.Add(FormattableString.Invariant($"the {v.Name}'s middle is where its two sides are alike, the face's: {MathF.Abs(at - v.Middle) / v.Px * 1000:0.0} mm beside the outline's"));
            views[i] = v with { Middle = at };
        }
    }

    private static At[] Views(Studio studio, SheetPicture sheet, string? tall, List<string> text)
    {
        var layout = LayoutOf(studio, sheet);
        if (layout != null && tall == null)
        {
            text.Add($"the views of {Path.GetFileName(sheet.Path)} lie as art.cfg [{layout.Section}] says");
            foreach (var v in layout.Views)
                if (v.Name is "left" or "right" && FigureOf(sheet, v.Middle) is var side && (v.Floor - side.Y - side.Height) / v.Px < 0.1f && LooksRight(sheet, side) != (v.Name == "right"))
                    text.Add($"ITS SIDE VIEW LOOKS TO THE PICTURE'S {(v.Name == "left" ? "RIGHT" : "LEFT")}: by its toes it is his {(v.Name == "left" ? "right" : "left")} side, art.cfg [{layout.Section}] says {v.Name}. For this sheet a section of its own with `{(v.Name == "left" ? "right" : "left")} = ...`");
            return [.. layout.Views.Select(v => Of(sheet, v.Name, v.Middle, v.Px, v.Floor))];
        }
        if (tall == null) throw new ArtException($"sheet: how large is {Path.GetFileName(sheet.Path)}? Say how high the figure is to be, `tall=1.85` metres; for a sheet of a head the sheet of the whole figure and that one's height in one go, `whole=<picture> tall=1.85`, or from where to where it goes, `tall=1.45..1.85`. The answer gives the lines for art.cfg [sheet], after which it is known");
        var (low, high) = Band(tall) ?? (Number(tall) is { } h and > 0f ? (0f, h) : throw new ArtException("tall: metres, `1.85`, or from where to where, `1.45..1.85`"));
        // One size for all: that of the figure in the middle by height. The columns are half of each, but in a side view nobody knows where the mesh's 0 is.
        var figures = sheet.Figures.Take(3).ToArray();
        var tallest = figures.Select(f => f.Height).Order().ToArray()[figures.Length / 2];
        var px = tallest / (high - low);
        var found = figures.Select((f, i) => Of(sheet, i == 1 && low == 0f && LooksRight(sheet, f) ? "right" : ConceptLayout.Names[i], f.X + f.Width * 0.5f, px, f.Y + f.Height + low * px)).ToArray();
        var even = new List<string>();
        Middles(sheet, found, even);
        text.Add(FormattableString.Invariant($"where the views of {Path.GetFileName(sheet.Path)} lie is A GUESS, each {high - low:0.##} m from its lowest to its crown. Look at the picture:{Lines(sheet, found, "[sheet]")}"));
        text.AddRange(even);
        Left(sheet, text);
        if (figures.Any(f => MathF.Abs(f.Height / (float)tallest - 1f) > 0.02f)) text.Add("the figures are not equally high on the sheet: " + string.Join(", ", figures.Select((f, i) => FormattableString.Invariant($"{found[i].Name} {f.Height / px:0.00} m"))) + ". Drawn at unlike sizes, or cut off?");
        return found;
    }

    private static RectInt FigureOf(SheetPicture sheet, float middle) => sheet.Figures.MinBy(f => MathF.Abs(f.X + f.Width * 0.5f - middle));
    private static At Of(SheetPicture sheet, string name, float middle, float px, float floor) => FigureOf(sheet, middle) is var f ? new At(name, MathF.Max(f.X - 3, 0), MathF.Min(f.X + f.Width + 3, sheet.Wide), middle, px, floor) : default;

    private static void Left(SheetPicture sheet, List<string> text)
    {
        if (sheet.Figures.Count > 3) text.Add($"{sheet.Figures.Count - 3} more figure{(sheet.Figures.Count > 4 ? "s" : "")} to the right, half turned or in other colours: left out");
    }

    // The lines for art.cfg.
    private static string Lines(SheetPicture sheet, At[] views, string section)
    {
        var (px, floor) = (views[0].Px, views[0].Floor);
        var each = views.Select(f => FormattableString.Invariant($"  {f.Name} = {f.Middle:0.#}") + (MathF.Abs(f.Floor - floor) > 0.003f * px || MathF.Abs(f.Px / px - 1f) > 0.004f ? FormattableString.Invariant($", {f.Px:0.#}, {f.Floor:0.#}") : ""));
        return FormattableString.Invariant($" when the grid lies right write it into art.cfg, else correct it there (the side view's middle is where the mesh's z is to be 0, by the ankles and the neck; one that looks to the picture's right is `right`, not `left`):\n  {section}\n  size = {sheet.Wide}x{sheet.High}\n  pixels = {px:0.#}\n  floor = {floor:0.#}\n{string.Join("\n", each)}");
    }

    // ---- a head by the whole figure ----

    // Each view's outline laid on the same view's of the whole figure, crown to crown first: what is cut off below, or drawn
    // otherwise there (another mouth), has little to say.
    private static At[] Within(Studio studio, SheetPicture sheet, SheetPicture whole, out List<string> text, Func<SheetPicture, List<string>, At[]> placed)
    {
        text = [];
        var bigs = placed(whole, text);
        var figures = sheet.Figures.Take(bigs.Length).ToArray();
        bigs = bigs[..figures.Length];
        var found = bigs.Select((b, i) => Laid(sheet, whole, figures[i], b, null)).ToArray();
        // One sheet is drawn at one size: a view that found another is tried at that of the others.
        var size = found.Select(f => f.Size).Order().ToArray()[found.Length / 2];
        for (var i = 0; i < found.Length; i++)
            if (MathF.Abs(found[i].Size / size - 1f) > 0.01f && Laid(sheet, whole, figures[i], bigs[i], size) is var again && (again.Off < found[i].Off * 1.2f || found.Count(f => MathF.Abs(f.Size / size - 1f) < 0.015f) > 1)) found[i] = again;
        var views = found.Select((f, i) => Of(sheet, bigs[i].Name, (bigs[i].Middle - f.Shift.X) / f.Size, bigs[i].Px / f.Size, (bigs[i].Floor - f.Shift.Y) / f.Size)).ToArray();
        // One size for all of a sheet, unless a view says clearly otherwise.
        var common = views.Select(v => v.Px).Order().ToArray()[views.Length / 2];
        for (var i = 0; i < views.Length; i++)
        {
            if (MathF.Abs(views[i].Px / common - 1f) > 0.03f) { text.Add(FormattableString.Invariant($"the {views[i].Name} view is drawn {MathF.Abs(views[i].Px / common - 1f) * 100:0} % {(views[i].Px > common ? "larger" : "smaller")} than the others")); continue; }
            // Held at that size its middle and its crown stay.
            var (v, f) = (views[i], figures[i]);
            var at = v.Metres(new Vector2(f.X + f.Width * 0.5f, f.Y + f.Height * 0.4f));
            views[i] = v with { Px = common, Middle = f.X + f.Width * 0.5f - at.X * common, Floor = f.Y + f.Height * 0.4f + at.Y * common };
        }
        // And one floor: a sheet's views stand in a row, crown beside crown.
        var ground = views.Select(v => v.Floor).Order().ToArray()[views.Length / 2];
        for (var i = 0; i < views.Length; i++) if (views[i].Px == common && MathF.Abs(views[i].Floor - ground) < 0.02f * common) views[i] = views[i] with { Floor = ground };
        var even = new List<string>();
        Middles(sheet, views, even);
        var worst = found.Max(f => f.Off);
        text.Add($"{Path.GetFileName(sheet.Path)} laid on {Path.GetFileName(whole.Path)} by its outlines, half of each nearer than {string.Join(", ", found.Select((f, i) => FormattableString.Invariant($"{views[i].Name} {f.Off * 1000:0.0} mm")))}{(worst > 0.008f ? ": NOT WELL, is it the same head in the same views? Else say `tall=1.45..1.85`" : "")};{Lines(sheet, views, $"[{SectionOf(studio, sheet)}]")}");
        text.AddRange(even);
        Left(sheet, text);
        return views;
    }

    // One drawing of a head from the front, by the front of another sheet that is placed.
    public static At FrontWithin(Studio studio, SheetPicture one, SheetPicture whole, List<string> text)
    {
        var front = Views(studio, whole, null, text).FirstOrDefault(v => v.Name == "front");
        if (front.Name == null) throw new ArtException($"{Path.GetFileName(whole.Path)} has no front");
        var its = Laid(one, whole, one.Figures[0], front, null);
        text.Add(FormattableString.Invariant($"laid on the front of {Path.GetFileName(whole.Path)} by its outline, half of it nearer than {its.Off * 1000:0.0} mm{(its.Off > 0.008f ? ": NOT WELL, is it the same head from the front?" : "")}"));
        At[] at = [new At("front", 0, one.Wide, (front.Middle - its.Shift.X) / its.Size, front.Px / its.Size, (front.Floor - its.Shift.Y) / its.Size)];
        Middles(one, at, text);
        return at[0];
    }

    // The same head drawn once more at the same size: where it lies by the first.
    public static At Beside(SheetPicture other, SheetPicture first, At at)
    {
        var its = Laid(other, first, other.Figures[0], at, 1f);
        return at with { X1 = other.Wide, Middle = at.Middle - its.Shift.X, Floor = at.Floor - its.Shift.Y };
    }

    // How one view's outline lies on the same view's of the whole figure: a pixel of it times Size, and Shift. Off: half of it lies
    // nearer than that, metres. about: only near this size.
    private static (float Size, Vector2 Shift, float Off) Laid(SheetPicture sheet, SheetPicture whole, RectInt small, At view, float? about)
    {
        var big = FigureOf(whole, view.Middle);
        var near = new SheetFit.Near(whole.Outlines(big), 8f);
        var all = sheet.Outlines(small).SelectMany(l => l.P.Zip(l.N)).Where(p => p.First.Y < small.Y + small.Height * 0.93f).ToArray();
        all = [.. all.Where((_, k) => k % Math.Max(all.Length / 260, 1) == 0)];
        var crown = new Vector2(small.X + small.Width * 0.5f, small.Y);
        var most = big.Height * 0.03f;
        float[] Far(float size, Vector2 shift) => [.. all.Select(p => near.Of(p.First * size + shift, p.Second, most) is { } its ? Vector2.Distance(p.First * size + shift, its.P) : most).Order()];
        var tries = new List<(float Size, Vector2 Shift)>();
        // Of a whole figure a head is a small part; of another sheet of a head about all.
        var bust = (view.Floor - big.Y - big.Height) / view.Px > 0.3f;
        for (var part = bust ? 0.5f : 0.12f; part < (bust ? 1.6f : 0.75f); part *= 1.03f)
        {
            var size = about ?? big.Height * part / small.Height;
            for (var aside = -0.5f; aside <= 0.501f; aside += about != null ? 0.01f : 0.04f) tries.Add((size, new Vector2(big.X + big.Width * (0.5f + aside), big.Y) - crown * size));
            if (about != null) break;
        }
        // The best few are laid finely: the nearest at first sight may be a neighbour of the right one.
        // Not as a parallel query: with an order its parts, one a core, all wait for each other, and stand where fewer threads are free.
        var off = new float[tries.Count];
        Parallel.For(0, off.Length, Skin.Quarter, i => off[i] = Far(tries[i].Size, tries[i].Shift).Average());
        var firsts = tries.Zip(off, (t, o) => (t.Size, t.Shift, Off: o)).OrderBy(t => t.Off).Take(8).ToArray();
        return firsts.Select(f => Finely(f.Size, f.Shift)).Select(f => (f.Size, f.Shift, Far(f.Size, f.Shift) is var far ? far[far.Length / 2] / view.Px : 0f)).MinBy(f => f.Item3);

        (float Size, Vector2 Shift) Finely(float size, Vector2 shift)
        {
            var m = new float[12];
            for (var pass = 0; pass < 40; pass++)
            {
                // The size and shift that lay each point on its neighbour, across the line; what is far off counts little.
                var trust = MathF.Max(most * MathF.Pow(0.85f, pass), 1f);
                Array.Clear(m);
                foreach (var (p, n) in all)
                {
                    var at = p * size + shift;
                    if (near.Of(at, n, most) is not { } its) continue;
                    var off = Vector2.Dot(its.P - at, its.N);
                    var weight = 1f / (1f + off * off / (trust * trust));
                    ReadOnlySpan<float> row = [Vector2.Dot(p - crown, its.N), its.N.X, its.N.Y, off];
                    for (var a = 0; a < 3; a++) for (var b = 0; b < 4; b++) m[a * 4 + b] += weight * row[a] * row[b];
                }
                if (about != null) m[0] += 1e12f;               // held at its size
                if (!Solve(m, out var by)) break;
                size += by.X;
                shift += new Vector2(by.Y, by.Z) - crown * by.X;
                if (MathF.Abs(by.X) * small.Height < 0.01f && MathF.Abs(by.Y) + MathF.Abs(by.Z) < 0.01f) break;
            }
            return (size, shift);
        }
    }

    // Toes reach further from the ankle than a heel does: whether the figure of a side view looks to the picture's right.
    private static bool LooksRight(SheetPicture sheet, RectInt f)
    {
        (int First, int Last) Row(float from, float to)
        {
            var (first, last) = (int.MaxValue, int.MinValue);
            for (var y = f.Y + (int)(f.Height * from); y < f.Y + (int)(f.Height * to); y++)
                for (var x = f.X; x < f.X + f.Width; x++)
                    if (sheet.Figure[y * sheet.Wide + x]) (first, last) = (Math.Min(first, x), Math.Max(last, x));
            return (first, last);
        }
        var (foot, ankle) = (Row(0.96f, 1f), Row(0.86f, 0.89f));
        return foot.Last - ankle.Last > ankle.First - foot.First + f.Height * 0.02f;
    }

    // Three equations, a row each with its right side.
    private static bool Solve(Span<float> m, out Vector3 x)
    {
        x = default;
        var a = new Matrix4x4(m[0], m[4], m[8], 0, m[1], m[5], m[9], 0, m[2], m[6], m[10], 0, 0, 0, 0, 1);
        if (!Matrix4x4.Invert(a, out var inverse)) return false;
        x = Vector3.Transform(new Vector3(m[3], m[7], m[11]), inverse);
        return float.IsFinite(x.X + x.Y + x.Z);
    }

    public static MeshPalette? PaletteOf(Studio studio, string? named, string from, out HashSet<string> used, List<string> text)
    {
        used = [];
        if (named != null)
        {
            if (studio.Game.Palette(named) is { } its) return its;
            var model = studio.Model(named, from);
            used = model.Whole.Mesh.Faces.Select(f => f.Gradient).ToHashSet(StringComparer.Ordinal);
            return studio.Game.Palette(model.Source.Palette);
        }
        var all = studio.Game.PaletteNames();
        if (all.Length == 1)
        {
            used = SheetTones.Accepted(studio, from);
            text.Add(used.Count == 0 ? "colours by the whole palette; `palette=<an approved mesh>` looks among its gradients first" : $"colours only from the {used.Count} gradients the approved meshes have; `palette={all[0]}` for all of it");
            return studio.Game.Palette(all[0]);
        }
        if (all.Length > 1) text.Add($"colours are not looked up: `palette=` one of {string.Join(", ", all.Take(12))}");
        return null;
    }

    public static Shot Drawn(SheetPicture sheet, At view, RectM rect, float px, float step, char axis, float sign, int edge)
    {
        var (w, h) = (Math.Max((int)((rect.X1 - rect.X0) * px), 32), Math.Max((int)((rect.Y1 - rect.Y0) * px), 32));
        var image = new Image<Rgba32>(w + edge * 2, h + edge, Paper);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var at = view.Pixel(new Vector2(rect.X0 + (x + 0.5f) / px, rect.Y1 - (y + 0.5f) / px));
                if (at.X < view.X0 || at.Y < 0 || at.X >= view.X1 || at.Y >= sheet.High) continue;
                var c = sheet.Rgb(at);
                image[x + edge * 2, y] = new Rgba32((byte)c.X, (byte)c.Y, (byte)c.Z);
            }
        void Dim(int x, int y, Rgba32 ink)
        {
            var c = image[x, y];
            if (ink == Thin && c.R + c.G + c.B < 420) ink = new Rgba32(190, 240, 245);
            image[x, y] = new Rgba32((byte)((c.R + ink.R) / 2), (byte)((c.G + ink.G) / 2), (byte)((c.B + ink.B) / 2));
        }
        for (var n = (int)MathF.Ceiling(rect.X0 / step); n * step <= rect.X1; n++)
        {
            var x = edge * 2 + (int)((n * step - rect.X0) * px);
            if (x >= image.Width) continue;
            for (var y = 0; y < h; y++) Dim(x, y, n == 0 ? Zero : Thin);
            var said = Said(n * step * sign, step);
            var at = x - Letters.Width(said, 1) / 2;
            if (at >= 0 && at + Letters.Width(said, 1) <= image.Width) Letters.Draw(image, at, h + 6, said, 1, Ink);
        }
        for (var n = (int)MathF.Ceiling(rect.Y0 / step); n * step <= rect.Y1; n++)
        {
            var y = (int)((rect.Y1 - n * step) * px);
            if (y >= h) continue;
            for (var x = edge * 2; x < image.Width; x++) Dim(x, y, Thin);
            Letters.Draw(image, 4, Math.Clamp(y - Letters.High / 2, Sheet.Band + 4, h - Letters.High), Said(n * step, step), 1, Ink);
        }
        return new Shot { Surfaces = [], Width = image.Width, Height = image.Height, Image = image };
    }

    private static string Said(float v, float step) => (MathF.Round(v, 4) + 0f).ToString(step < 0.01f ? "0.000" : "0.00", System.Globalization.CultureInfo.InvariantCulture);
    public static string Said(Vector2 p, float sign) => FormattableString.Invariant($"{MathF.Round(p.X * sign, 3) + 0f:0.###},{MathF.Round(p.Y, 3) + 0f:0.###}");

    // ---- in numbers ----

    private static void Describe(SheetPicture sheet, At view, RectM rect, char axis, float sign, MeshPalette? palette, HashSet<string> used, bool strict, bool close, bool back, List<string> text)
    {
        var part = Part(sheet, view, rect);
        var tall = rect.Y1 - rect.Y0;
        // From the front one half: a character's other is its mirror. What is behind has the front's outline.
        var half = view.Name == "front" && rect.X0 < 0f && rect.X1 > 0f;
        if (!back)
        {
            var said = new List<string>();
            foreach (var loop in sheet.Outlines(part).OrderByDescending(l => l.P.Length).Take(3))
            {
                var all = loop.P.Select(view.Metres).ToArray();
                var most = all.MaxBy(p => p.Y - MathF.Abs(p.X) * 0.01f);
                var from = Array.IndexOf(all, most);
                var points = all.Skip(from).Concat(all.Take(from)).Where(p => p.Y >= rect.Y0 && p.Y <= rect.Y1 && p.X >= rect.X0 && p.X <= rect.X1 && (!half || p.X >= -0.0005f)).ToArray();
                if (points.Length < 12) continue;
                var fine = tall * 0.004f;
                var corners = Corners(points, fine);
                while (corners.Length > Outlined) corners = Corners(points, fine *= 1.3f);
                said.Add(string.Join("  ", corners.Select(p => Said(p, sign))));
            }
            text.Add($"{view.Name}, the outline{(half ? $" of the half to the picture's right ({(sign > 0f ? "+" : "-")}{axis})" : "")}, corners {axis},y from the top round: {string.Join("\n  and ", said)}");
        }

        if (!close && palette == null) return;
        var patches = Patched(sheet, view, part, half, close ? 0.00003f : 0.0004f);
        foreach (var (lab, points, area) in patches.Take(close ? Patches : Patches / 2))
        {
            var near = palette == null ? "" : SheetTones.Said(palette, lab, used, strict) + ", ";
            var fine = MathF.Max(tall * 0.003f, 0.6f / view.Px);
            var corners = Corners(points, fine);
            while (corners.Length > 12) corners = Corners(points, fine *= 1.3f);
            if (corners.Length > 3 && Vector2.Distance(corners[0], corners[^1]) < fine * 3f) corners = corners[..^1];
            text.Add(FormattableString.Invariant($"  {view.Name} patch, {near}{area * 10000:0.#} cm2: {string.Join("  ", corners.Select(p => Said(p, sign)))}"));
        }
        if (patches.Count > (close ? Patches : Patches / 2)) text.Add($"  and {patches.Count - (close ? Patches : Patches / 2)} smaller ones{(close ? "" : "; `close=1.45..1.85` for a part of it")}");
    }

    public static RectInt Part(SheetPicture sheet, At view, RectM rect)
    {
        var (a, b) = (view.Pixel(new(rect.X0, rect.Y1)), view.Pixel(new(rect.X1, rect.Y0)));
        int x0 = Math.Clamp((int)MathF.Max(a.X, view.X0), 0, sheet.Wide - 1), y0 = Math.Clamp((int)a.Y, 0, sheet.High - 1);
        return new RectInt(x0, y0, Math.Clamp((int)MathF.Min(b.X, view.X1), x0 + 1, sheet.Wide) - x0, Math.Clamp((int)b.Y, y0 + 1, sheet.High) - y0);
    }

    // What is left of a line when what lies nearer to it than that is taken out; its first and last stay.
    public static Vector2[] Corners(Vector2[] line, float fine)
    {
        var keep = new bool[line.Length];
        (keep[0], keep[^1]) = (true, true);
        var open = new Stack<(int A, int B)>();
        open.Push((0, line.Length - 1));
        while (open.TryPop(out var its))
        {
            var (a, b) = (line[its.A], line[its.B]);
            var along = b - a;
            var (far, at) = (0f, -1);
            for (var i = its.A + 1; i < its.B; i++)
            {
                var t = along.LengthSquared() > 1e-10f ? Math.Clamp(Vector2.Dot(line[i] - a, along) / along.LengthSquared(), 0f, 1f) : 0f;
                if (Vector2.Distance(line[i], a + along * t) is var d && d > far) (far, at) = (d, i);
            }
            if (at < 0 || far <= fine) continue;
            keep[at] = true;
            open.Push((its.A, at));
            open.Push((at, its.B));
        }
        return [.. line.Where((_, i) => keep[i])];
    }

    // The patches of one colour, light and shadow on it left in one as far as the colour itself says so; the largest first.
    public static List<(Vector3 Lab, Vector2[] Points, float Area)> Patched(SheetPicture sheet, At view, RectInt part, bool half, float least)
    {
        var (w, h) = (part.Width, part.Height);
        var of = new int[w * h];
        var found = new List<(Vector3, Vector2[], float)>();
        var queue = new Queue<int>();
        var pixel = 1f / (view.Px * view.Px);
        Vector3 Lab(int i) => sheet.Lab[(part.Y + i / w) * sheet.Wide + part.X + i % w];
        bool In(int i) => sheet.Figure[(part.Y + i / w) * sheet.Wide + part.X + i % w];
        // From flat places first: a border's pixels are of neither side.
        float Rough(int i) => i % w is > 0 and var x && x < w - 1 && i / w is > 0 and var y && y < h - 1 ? Vector3.Distance(Lab(i - 1), Lab(i + 1)) + Vector3.Distance(Lab(i - w), Lab(i + w)) : 100f;
        var next = 0;
        foreach (var start in Enumerable.Range(0, w * h).Where(In).Select(i => (I: i, Rough: Rough(i))).Where(s => s.Rough < 12f).OrderBy(s => (int)s.Rough).ThenBy(s => s.I))
        {
            if (of[start.I] != 0) continue;
            var its = ++next;
            var (sum, count) = (Vector3.Zero, 0);
            of[start.I] = its;
            queue.Enqueue(start.I);
            while (queue.TryDequeue(out var i))
            {
                sum += Lab(i);
                count++;
                var mean = sum / count;
                var (x, y) = (i % w, i / w);
                foreach (var (nx, ny) in ((int, int)[])[(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)])
                {
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h || of[ny * w + nx] != 0 || !In(ny * w + nx)) continue;
                    var d = Lab(ny * w + nx) - mean;
                    if ((d * new Vector3(0.55f, 1f, 1f)).Length() > 9f) continue;
                    of[ny * w + nx] = its;
                    queue.Enqueue(ny * w + nx);
                }
            }
            if (count * pixel < least || count < 12) continue;
            var mask = new bool[w * h];
            for (var i = 0; i < mask.Length; i++) mask[i] = of[i] == its;
            if (Loop.Of(mask, w, h, 1, 1, 8).MaxBy(l => l.P.Length) is not { } loop) continue;
            var points = loop.P.Select((p, k) => view.Metres(p + loop.N[k] * 0.8f + new Vector2(part.X, part.Y))).ToArray();    // the border's own pixel is half its
            if (half && points.Average(p => p.X) < -0.002f) continue;
            found.Add((sum / count, points, count * pixel));
        }
        return [.. found.OrderByDescending(f => f.Item3)];
    }
}
