//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra each=face sheet=faces.png, or look zebra_calm zebra_glad sheet=faces.png: a character's faces, each under
//  the one drawn for it, and what is unlike: once what all of them have, then what is each one's own. Without a mesh,
//  look sheet=faces.png on=zebra_calm: the drawings in numbers, their heights from the calm head.
//

using System.Numerics;
using MeshConvert.Concept;

namespace NoZ.Art;

public static class SheetFaces
{
    private const int Own = 4, Common = 5;

    // names: as one says them, in the order the call has them. ordered: that order is the sheet's, art.cfg need not say it.
    public static Answer Run(Studio studio, Model[] models, string[] names, bool ordered, Args args)
    {
        foreach (var other in new[] { "clip", "neighbour", "view", "numbers", "what", "shots", "mark", "bend", "frame", "colours" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with the faces of a sheet; one face alone: `look <it> sheet=<its head's sheet>`");
        var sheet = SheetPicture.Load(SheetLook.FileOf(studio, args.Text("sheet")!, args.From));
        var called = Path.GetFileNameWithoutExtension(sheet.Path);
        var text = new List<string>();
        var (cells, at, order) = Laid(studio, sheet, args, text);

        // Which drawing is whose.
        var of = new int[models.Length];
        if (order.Length > 0)
        {
            for (var i = 0; i < of.Length; i++)
                if ((of[i] = Array.FindIndex(order, o => names[i] == o || names[i].EndsWith("_" + o, StringComparison.Ordinal))) < 0) throw new ArtException($"no drawing is `{names[i]}`: {Path.GetFileName(sheet.Path)} has {string.Join(", ", order)}");
        }
        else if (ordered && models.Length <= cells.Length) for (var i = 0; i < of.Length; i++) of[i] = i;
        else throw new ArtException($"which drawing is which face? {Path.GetFileName(sheet.Path)} has {cells.Length}, row by row from the left: `faces=calm,cross,...` in that order, the ends of the meshes' names, or write it into art.cfg [{SheetTrace.SectionOf(studio, sheet)}], or name the meshes in that order");

        var judged = new SheetLook.Judged[models.Length];
        for (var i = 0; i < models.Length; i++)
        {
            var cell = cells[of[i]];
            var its = at[of[i]];
            var one = new ConceptLayout { W = cell.Sheet.Wide, H = cell.Sheet.High, Section = SheetTrace.SectionOf(studio, sheet), Views = [new PlacedView("front", 0, cell.Sheet.Wide, its.Middle, its.Px, its.Floor)] };
            judged[i] = SheetLook.Judge(studio, models[i], args, names[i], cell.Sheet, one);
        }

        // What nearly all of them have is the head's.
        var least = Math.Max(3, models.Length - 1);
        var all = judged[0].Unlike.All.Where(u => judged.Count(j => j.Unlike.All.Exists(o => Same(u, o))) >= least).ToArray();
        text.Add($"{Path.GetFileName(sheet.Path)}: {string.Join(", ", names.Select((n, i) => $"{n} under drawing {of[i] + 1}"))}{(models.Length < cells.Length ? $"; {cells.Length - models.Length} drawn have no mesh here" : "")}");
        if (all.Length > 0)
        {
            text.Add($"all of them, the head's (change one and carry it over with `also=`):");
            Tell(judged[0], all, Common);
        }
        for (var i = 0; i < models.Length; i++)
        {
            var own = judged[i].Unlike.All.Where(u => !all.Any(a => Same(a, u))).ToArray();
            text.Add($"{names[i]}: {(judged[i].Unlike.Compared ? own.Length == 0 ? "nothing of its own is unlike" : "" : "nowhere near its drawing: is it this one?")}");
            Tell(judged[i], own, Own);
            if (judged[i].Unlike.Lost is { Length: > 0 } lost) text.Add($"  not found in its drawing, look yourself: {Look.Few([.. lost], 8)}");
            // The head's corners once, with the first; of the others those they have elsewhere.
            var mine = i == 0 ? judged[0].Corners : [.. judged[i].Corners.Where(c => !judged[0].Corners.Exists(f => f.Name == c.Name && Vector3.Distance(f.At, c.At) < 0.0005f))];
            if (judged[i].Unlike.Compared) text.AddRange(SheetNames.Said(mine, 0.002f).Select((l, n) => n == 0 && i > 0 ? $"its own, those of the head are with {names[0]}: {l}" : l));
        }
        text.Add("above the drawn ones, then the meshes, then both; blue: the mesh's outline, magenta: the drawing's. A drawing says nothing of how it looks from the side: `look <it> close=Head view=front34`");

        var answer = new Answer { Text = string.Join("\n", text) };
        var rows = SheetLook.Rows(studio, judged, names, models, args);
        answer.Pictures.Add(studio.Sheet(rows, called + "_faces", args));
        return answer;

        void Tell(SheetLook.Judged of, Unlike[] some, int most)
        {
            foreach (var (u, n) in some.Take(most).Select((u, n) => (u, n)))
            {
                text.Add($"  {u.Place}: {u.What}{(u.Both ? "; the other side the same" : "")}{(u.Note.Length > 0 ? "; " + u.Note : "")}");
                if (n < 2 && of.Unlike.Step(u) is { } step) text.Add("     " + step);
            }
            if (some.Length > most) text.Add($"  and {some.Length - most} smaller ones");
        }
    }

    // Drawings in rows, or told to be faces.
    public static bool Is(Studio studio, SheetPicture sheet, Args args) => args.Has("faces") || SheetTrace.LayoutOf(studio, sheet) is { } its && Order(studio, its, args).Length > 0 || sheet.Drawings.Count > sheet.Figures.Count;

    private static string[] Order(Studio studio, ConceptLayout? layout, Args args) => args.List("faces") is { Length: > 0 } said ? said : layout == null ? [] : studio.Game.Art.GetString(layout.Section, "faces", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Each drawing by itself and where it lies: the first as art.cfg says or by another sheet, the others are the same head beside it.
    private static ((SheetPicture Sheet, int X, int Y)[] Cells, SheetTrace.At[] At, string[] Order) Laid(Studio studio, SheetPicture sheet, Args args, List<string> text)
    {
        var (layout, called) = (SheetTrace.LayoutOf(studio, sheet), Path.GetFileNameWithoutExtension(sheet.Path));
        var order = Order(studio, layout, args);
        if (order.Length > 0 && order.Length != sheet.Drawings.Count) throw new ArtException($"faces: {order.Length} are named, {Path.GetFileName(sheet.Path)} has {sheet.Drawings.Count} drawings, row by row from the left");
        var cells = sheet.Drawings.Select(f => sheet.Alone(f, Math.Max(f.Height / 12, 8))).ToArray();
        var first = cells[0];
        SheetTrace.At at;
        if (args.Text("whole") is { Length: > 0 } whole)
        {
            at = SheetTrace.FrontWithin(studio, first.Sheet, SheetPicture.Load(SheetLook.FileOf(studio, whole, args.From)), text);
            text.Add(FormattableString.Invariant($"when the drawings lie right write into art.cfg (front and floor are the first one's):\n  [{SheetTrace.SectionOf(studio, sheet)}]\n  size = {sheet.Wide}x{sheet.High}\n  pixels = {at.Px:0.#}\n  floor = {at.Floor + first.Y:0.#}\n  front = {at.Middle + first.X:0.#}\n  faces = {(order.Length > 0 ? string.Join(", ", order) : "<their names, row by row from the left>")}"));
        }
        else if (layout?.Views.FirstOrDefault(v => v.Name == "front") is { } front && layout.Section != "sheet") at = new SheetTrace.At("front", 0, first.Sheet.Wide, front.Middle - first.X, front.Px, front.Floor - first.Y);
        else throw new ArtException($"how large are the faces of {Path.GetFileName(sheet.Path)}? Say the sheet of the head or of the whole figure, `whole=<picture>`; the answer gives the lines for art.cfg");
        SheetTrace.At[] all = [.. cells.Select((c, i) => i == 0 ? at : SheetTrace.Beside(c.Sheet, first.Sheet, at))];
        return (cells, all, order);
    }

    private const int Patches = 26;

    // The drawings alone, in numbers: the first with all it has, of each other what it has otherwise.
    public static Answer Numbers(Studio studio, SheetPicture sheet, Args args)
    {
        var text = new List<string>();
        var (cells, at, order) = Laid(studio, sheet, args, text);
        string Name(int i) => order.Length > 0 ? order[i] : $"drawing {i + 1}";
        var (axis, sign) = at[0].Across();
        var figure = cells[0].Sheet.Figures[0];
        var (low, high) = (at[0].Metres(new(0, figure.Y + figure.Height)).Y, at[0].Metres(new(0, figure.Y)).Y);
        Vector4? round = null;
        if (Choice.Spelt(args.Text("close") ?? "") is { Length: > 0 } close)
        {
            if (SheetTrace.Band(close) is { } band) (low, high) = band;
            else if (close.StartsWith("near:", StringComparison.Ordinal) && close[5..].Split(',') is { Length: 4 } four && four.Select(SheetTrace.Number).ToArray() is var n && n.All(v => v != null)) (round, low, high) = (new Vector4(n[0]!.Value, n[1]!.Value, n[2]!.Value, n[3]!.Value), n[1]!.Value - n[3]!.Value, n[1]!.Value + n[3]!.Value);
            else throw new ArtException("close: of a sheet's faces heights, `close=1.6..1.8`, or a place, `close=near:0.05,1.7,0.1,0.06`");
        }
        var rects = cells.Select((c, i) =>
        {
            if (round is { } r && (axis == 'x' ? r.X : r.Z) * sign is var middle) return new RectM(middle - r.W, middle + r.W, low, high);
            var f = c.Sheet.Figures[0];
            return new RectM(at[i].Metres(new(f.X, 0)).X - 0.01f, at[i].Metres(new(f.X + f.Width, 0)).X + 0.01f, low, high);
        }).ToArray();

        // How far forward the head that is made is there.
        Func<Vector2, string> deep = _ => "";
        if (args.Text("on") is { Length: > 0 } on)
        {
            var standing = new Standing(studio.Model(on, args.From));
            var flat = new Flat(standing, "front", 1500f, [.. standing.Surfaces.Select(_ => new Flat.Palette(null))]);
            deep = p => flat.Near(flat.ToPixel(p), 8) is >= 0 and var pixel && standing.InFile(flat.PlaceOf(pixel)) is var place ? FormattableString.Invariant($",{MathF.Round(axis == 'x' ? place.Z : place.X, 3) + 0f:0.###}") : ",?";
            text.Add($"each number has its height on {on} after it: {(axis == 'x' ? "x,y,z" : "z,y,x")}; `?`: {on} has nothing there");
        }

        var palette = SheetTrace.PaletteOf(studio, args.Text("palette"), args.From, out var used, text);
        var strict = !args.Has("palette");
        var across = Math.Min(cells.Length, 3);
        var lines = (cells.Length + across - 1) / across;
        const int Edge = 26;
        var px = MathF.Min((Sheet.Side - (8f + Edge * 2) * across) / across / rects.Max(r => r.X1 - r.X0), (Sheet.Side - (40f + Edge) * lines) / lines / (high - low));
        if (args.Number("size") is { } size) px = MathF.Min(px, size / (high - low));
        var step = new[] { 0.002f, 0.005f, 0.01f, 0.02f, 0.05f, 0.1f, 0.2f, 0.5f }.FirstOrDefault(s => s * px >= 32f, 1f);
        text.Add(FormattableString.Invariant($"a line every {step * 100:0.##} cm, metres as the .mesh has them; each drawing lies as the first, half of its outline nearer than a pixel or two. {Path.GetFileName(sheet.Path)} from the front: patches of one colour, their corners {axis},y"));

        var rows = new List<List<Cell>>();
        var least = MathF.Max((high - low) * 0.003f, 0.6f / at[0].Px);
        List<(Vector3 Lab, Vector2[] Points, float Area)> calm = [];
        for (var i = 0; i < cells.Length; i++)
        {
            if (i % across == 0) rows.Add([]);
            rows[^1].Add(new Cell(Name(i), SheetTrace.Drawn(cells[i].Sheet, at[i], rects[i], px, step, axis, sign, Edge)));
            var its = SheetTrace.Patched(cells[i].Sheet, at[i], SheetTrace.Part(cells[i].Sheet, at[i], rects[i]), false, 0.00001f);
            var own = its.Where(p => !calm.Any(c => Alike(c, p))).ToArray();
            var gone = calm.Where(c => !its.Any(p => Alike(c, p))).ToArray();
            text.Add(i == 0 ? $"{Name(i)}:" : own.Length == 0 && gone.Length == 0 ? $"{Name(i)}: as {Name(0)}" : $"{Name(i)}, only what {Name(0)} has not so{(gone.Length > 0 ? $" ({Name(0)}'s at {Look.Few([.. gone.Select(g => SheetTrace.Said(Middle(g.Points), sign))], 8)} {(gone.Length > 1 ? "are" : "is")} gone or other)" : "")}:");
            foreach (var (lab, points, area) in own.Take(Patches))
            {
                var fine = least;
                var corners = SheetTrace.Corners(points, fine);
                while (corners.Length > 12) corners = SheetTrace.Corners(points, fine *= 1.3f);
                if (corners.Length > 3 && Vector2.Distance(corners[0], corners[^1]) < fine * 3f) corners = corners[..^1];
                text.Add(FormattableString.Invariant($"  {(palette == null ? "" : SheetTones.Said(palette, lab, used, strict && used.Count > 0) + ", ")}{area * 10000:0.##} cm2: {string.Join("  ", corners.Select(p => SheetTrace.Said(p, sign) + deep(p)))}"));
            }
            if (own.Length > Patches) text.Add($"  and {own.Length - Patches} smaller ones; `close=1.6..1.8` for a part of it");
            if (i == 0) calm = its;
        }
        var answer = new Answer { Text = string.Join("\n", text) };
        answer.Pictures.Add(studio.Sheet(rows, Path.GetFileNameWithoutExtension(sheet.Path) + "_grid", args));
        return answer;

        static Vector2 Middle(Vector2[] points) => points.Aggregate(Vector2.Zero, (a, b) => a + b) / points.Length;
        static bool Alike((Vector3 Lab, Vector2[] Points, float Area) a, (Vector3 Lab, Vector2[] Points, float Area) b) =>
            Vector3.Distance(a.Lab, b.Lab) < 8f && Vector2.Distance(Middle(a.Points), Middle(b.Points)) < 0.0025f && MathF.Abs(a.Area - b.Area) < MathF.Max(a.Area, b.Area) * 0.12f;
    }

    private static bool Same(Unlike a, Unlike b) => a.Kind == b.Kind && Vector2.Distance(a.Spot, b.Spot) < 0.015f && Vector3.Distance(a.By, b.By) < 0.004f && MathF.Abs(a.Size - b.Size) < 0.006f;
}
